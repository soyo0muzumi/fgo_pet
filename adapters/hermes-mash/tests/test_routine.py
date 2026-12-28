from datetime import datetime, timedelta, timezone
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest import TestCase
from unittest.mock import AsyncMock, patch
from hermes_mash.personal import PersonalAdapter
import json

from hermes_mash.proactive import Policy
from hermes_mash.routine import Options, claim, finish, opportunity, summary, pick, read_options
from hermes_mash.topic_research import clipping, candidates, SEARCHES
from hermes_mash.state import State

ROLE = "official.mash"
SUN = datetime(2026, 12, 13, 9, 30, tzinfo=timezone(timedelta(hours=9)))
ALL = Options(search=True)


class RoutineTests(TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.state = State(self.root / "mash-data")

    def take(self, now, options=ALL, role=ROLE):
        return claim(self.state, role, now, options)

    def test_all_slots_restart_repeated_poll_and_clock_rollback(self):
        morning = self.take(SUN)
        self.assertEqual(morning.kind, "morning")
        self.assertIsNone(claim(State(self.state.root), ROLE, SUN, ALL))
        self.assertEqual(self.take(SUN.replace(hour=15)).kind, "followup")
        self.assertEqual(self.take(SUN.replace(hour=20)).kind, "interest")
        self.assertIsNone(self.take(SUN.replace(hour=15)))
        self.assertEqual(self.take(SUN, role="other").kind, "morning")

    def test_only_latest_and_no_late_replay(self):
        self.assertEqual(self.take(SUN.replace(hour=16)).kind, "followup")
        self.assertIsNone(self.take(SUN))
        self.assertIsNone(self.take(SUN.replace(hour=16)))
        self.assertIsNone(self.take(SUN.replace(hour=23)))
        self.assertIsNone(self.take(SUN.replace(hour=7)))

    def test_closed_jobs_not_backfilled_and_pause(self):
        self.assertIsNone(self.take(SUN, Options()))
        self.assertIsNone(self.take(SUN, ALL))
        self.assertIsNone(self.take(SUN.replace(hour=16), Options(search=True, paused=True)))
        self.assertIsNone(self.take(SUN.replace(hour=16), ALL))
        self.assertEqual(self.take(SUN.replace(hour=20), ALL).kind, "interest")

    def test_weekly_daily_and_previous_day(self):
        self.take(SUN.replace(hour=20))
        self.assertEqual(self.take(SUN.replace(hour=21)).kind, "week")
        self.assertEqual(self.take(SUN.replace(hour=22)).kind, "diary")
        self.assertIsNone(self.take(SUN.replace(hour=22)))
        self.assertIsNone(self.take(SUN + timedelta(days=1), Options()))
        self.state.bootstrap("second", "main", "l")
        with self.state.transaction("second", "letters.json", write=True) as data:
            data["letters"]["l"]["turns"] = [{"role": "user", "createdAtUtc": SUN.isoformat(), "text": "private"}]
        task = self.take(SUN + timedelta(days=1), Options(), "second")
        self.assertEqual((task.kind, task.day), ("diary", SUN.date()))
        self.assertIsNone(self.take(SUN + timedelta(days=2), Options(), "second"))

    def test_retry_is_bounded(self):
        task = self.take(SUN)
        finish(self.state, ROLE, task, SUN, "failed")
        self.assertIsNone(self.take(SUN + timedelta(minutes=1)))
        retry = self.take(SUN + timedelta(minutes=6))
        self.assertEqual(retry.kind, "morning")
        finish(self.state, ROLE, retry, SUN + timedelta(minutes=6), "failed")
        self.assertIsNone(self.take(SUN + timedelta(minutes=20)))

    def test_permission_defaults_and_bad_json(self):
        self.assertFalse(read_options(self.root).search)
        path = self.root / "stage-r4-preferences.json"
        for raw in ["{", "[]", '{"topicSearch":"true"}', '{"topicSearch":true,"routinePaused":1}']:
            path.write_text(raw)
            self.assertFalse(read_options(self.root).search)
        path.write_text('{"topicSearch":true,"invitationLimit":2}')
        self.assertTrue(read_options(self.root).search)
        self.assertEqual(read_options(self.root).limit, 2)

    def test_public_query_only_and_feedback(self):
        text = "Blender private-secret unpublished test"
        with self.state.transaction(ROLE, "letters.json", write=True) as data:
            data["letters"] = {"l": {"turns": [{"role": "user", "createdAtUtc": SUN.isoformat(), "text": text}]}}
        query = pick(self.state, ROLE, "followup", SUN)
        self.assertIn("Blender", query)
        self.assertNotIn("private", query)
        self.assertIn(query, SEARCHES)
        with self.state.transaction(ROLE, "topic-feedback.json", write=True) as data:
            data["items"] = {"a": {"title": "Blender", "weight": -1}}
        self.assertNotIn("Blender", pick(self.state, ROLE, "followup", SUN))

    def test_interest_followup_selects_a_related_public_question_then_respects_less(self):
        adapter = self.adapter()
        self.state.write_entry(ROLE, {"id": "interest_1", "chapter": "topics", "title": "资料对读 · 星座与神话",
                                      "createdAtUtc": SUN.isoformat()})
        for choice in ("more", "less"):
            self.complete(adapter.dispatch("journal.topic.feedback",
                {"roleId": ROLE, "entryId": "interest_1", "choice": choice}, choice))
            query = pick(self.state, ROLE, "interest", SUN)
            self.assertIn(query, SEARCHES)
            self.assertNotEqual(SEARCHES[query][0], "星座与神话")
            self.assertEqual("星座" in SEARCHES[query][0], choice == "more")

    def test_sources_are_bounded_and_labelled(self):
        items = [{"url": url, "title": "Example research"} for url in
                 ["http://localhost/admin", "https://127.0.0.1/", "https://example.com/a",
                  "https://www.example.com/b", "https://example.org/c", "https://example.net/d"]]
        hits = candidates(items)
        self.assertEqual(len(hits), 3)
        query = next(iter(SEARCHES))
        clue = clipping(query, hits, [])
        self.assertIn("未核实", clue["title"])
        sources = [{"url": url, "content": "A synthetic public science text for testing. " * 5} for url in hits]
        entry = clipping(query, hits, sources)
        self.assertNotIn("未核实", entry["title"])
        self.assertIn("example.org", entry["bodyMarkdown"])
        self.assertNotIn("127.0.0.1", json.dumps(entry))

    def test_deferred_invitation_only_advances_followup_and_shared_view_on_display(self):
        policy = Policy(self.state, {"daily_budget": 4, "min_cooldown_minutes": 30, "ignore_limit": 3})
        self.assertTrue(policy.reserve(ROLE, "p", "topic", SUN, once=True, view="fixed"))
        policy.ack(ROLE, "p", "queued_cue", SUN)
        self.assertFalse(policy.can_invite(ROLE, SUN + timedelta(seconds=1)))
        self.assertNotIn("topic", policy.excluded_topics(ROLE, SUN))
        policy.ack(ROLE, "p", "expired", SUN + timedelta(seconds=30))
        policy.ack(ROLE, "p", "spoken", SUN + timedelta(seconds=31))
        with self.state.transaction(ROLE, "proactive.json") as data:
            self.assertEqual("expired", data["proposals"]["p"]["status"])
            self.assertNotIn("sharedOn", data["proposals"]["p"])
            self.assertEqual(0, data["ignored"])
            self.assertEqual(1, data["count"])
        later = SUN + timedelta(minutes=31)
        self.assertTrue(policy.reserve(ROLE, "q", "topic", later, once=True, view="fixed"))
        for status in ("queued_cue", "spoken", "queued_cue", "spoken"):
            policy.ack(ROLE, "q", status, later)
        with State(self.state.root).transaction(ROLE, "proactive.json") as data:
            self.assertEqual("spoken", data["proposals"]["q"]["status"])
            day = later.date().isoformat()
            self.assertEqual(day, data["proposals"]["q"]["sharedOn"])
            self.assertEqual(day, data["askedOnce"]["topic"])
            self.assertEqual(day, data["delivered"]["topic"])
            self.assertNotIn("topic", data.get("discussed", []))
            self.assertEqual(2, data["count"])

    def test_ignore_after_spoken_limits_and_midnight(self):
        policy = Policy(self.state, {"daily_budget": 4, "min_cooldown_minutes": 60, "ignore_limit": 3})
        for i, hour in enumerate([9, 11, 14]):
            now = SUN.replace(hour=hour)
            self.assertTrue(policy.reserve(ROLE, str(i), None, now))
            policy.ack(ROLE, str(i), "spoken", now)
            policy.ack(ROLE, str(i), "ignored", now)
            policy.ack(ROLE, str(i), "ignored", now)
            self.assertFalse(policy.reserve(ROLE, "early", None, now + timedelta(minutes=119 if i == 0 else 179)))
        self.assertFalse(policy.reserve(ROLE, "four", None, SUN.replace(hour=20)))
        self.assertTrue(policy.reserve(ROLE, "next", None, SUN + timedelta(days=1)))

    def adapter(self):
        adapter = PersonalAdapter(None, self.root, self.state, None, {"proactive": {"ignore_limit": 3}}, None)
        adapter.role = ROLE
        adapter.client = AsyncMock()
        return adapter

    def complete(self, coroutine):
        # The synthetic transport has no pending I/O.
        with self.assertRaises(StopIteration):
            coroutine.send(None)

    def test_automatic_search_needs_opt_in_and_future_slot(self):
        adapter = self.adapter()
        with patch("hermes_mash.personal.research") as search:
            self.complete(adapter.run_due(ROLE, SUN))
            settings = {"topicSearch": True, "searchSince": int(SUN.replace(hour=16).timestamp())}
            (self.root / "stage-r4-preferences.json").write_text(json.dumps(settings))
            self.complete(adapter.run_due(ROLE, SUN.replace(hour=17)))
            search.assert_not_called()
            self.assertEqual(self.take(SUN.replace(hour=21, minute=0), read_options(self.root)).kind, "interest")

    def test_diary_and_week_sync_with_shared_writer_without_duplicate(self):
        adapter = self.adapter()
        adapter.diary_generator = AsyncMock()
        adapter.diary_generator.generate.return_value = "今天给草稿留了二十五分钟。"
        with patch("hermes_mash.personal.activity", return_value={"todayMinutes": 25, "completedToday": []}):
            monday = SUN - timedelta(days=6)
            self.complete(adapter.run_due(ROLE, monday.replace(hour=22)))
            self.complete(adapter.run_due(ROLE, monday.replace(hour=22)))
            self.complete(adapter.run_due(ROLE, SUN.replace(hour=21)))
        entries = self.state.entries(ROLE)
        self.assertEqual([r["id"] for r in entries], ["diary_2026-12-07", "week_2026-12-13"])
        self.assertEqual(entries[0]["bodyMarkdown"], "今天给草稿留了二十五分钟。")
        adapter.diary_generator.generate.assert_awaited_once()
        self.assertEqual(adapter.client.request.await_count, 2)

    def test_write_motion_requires_successful_sync_and_real_activity(self):
        for index, (minutes, failure, expected) in enumerate([(0, False, []), (25, True, ["sync-snapshot"]),
                                                            (25, False, ["sync-snapshot", "perform"])]):
            adapter = self.adapter()
            adapter.diary_generator = AsyncMock()
            adapter.diary_generator.generate.return_value = "写下了一小段。"
            adapter.persona = {"actions": ["write_journal"]}
            if failure:
                adapter.client.request.side_effect = OSError
            with patch("hermes_mash.personal.activity", return_value={"todayMinutes": minutes, "completedToday": []}):
                self.complete(adapter.run_due(ROLE, (SUN + timedelta(days=index + 1)).replace(hour=22)))
            self.assertEqual([call.args[1].split("/")[-1] for call in adapter.client.request.await_args_list], expected)

    def test_no_invitation_during_dnd_busy_or_zero_budget(self):
        adapter = self.adapter()
        pulse = {"trigger": "day_started", "dnd": {"active": True}}
        self.complete(adapter.pulse(ROLE, pulse))
        pulse["dnd"]["active"] = False
        adapter.runs["run"] = {}
        self.complete(adapter.pulse(ROLE, pulse))
        adapter.runs.clear()
        (self.root / "stage-r4-preferences.json").write_text('{"invitationLimit":0}')
        self.complete(adapter.pulse(ROLE, pulse))
        adapter.client.request.assert_not_called()

    def test_window_expiry_and_weekly_summary(self):
        self.assertIsNone(opportunity("lunch", SUN))
        self.assertIsNone(opportunity("evening", SUN.replace(hour=19)))
        self.assertTrue(opportunity("lunch", SUN.replace(hour=12)))
        self.assertIsNone(summary(self.state, ROLE, SUN))
        self.state.write_entry(ROLE, {"id": "diary_2026-12-12", "chapter": "diary", "createdAtUtc": SUN.isoformat()})
        self.assertIn("1", summary(self.state, ROLE, SUN))
