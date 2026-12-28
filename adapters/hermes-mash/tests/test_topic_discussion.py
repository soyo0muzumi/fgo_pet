from datetime import datetime, timedelta, timezone
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import AsyncMock, patch

from hermes_mash.adapter import Adapter
from hermes_mash.personal import PersonalAdapter, PersonalState
from hermes_mash.proactive import Policy
from hermes_mash.state import Fault, State


ROLE = "official.mash"
NOW = datetime(2026, 12, 25, 23, 50, tzinfo=timezone(timedelta(hours=9)))
CONFIG = {"min_cooldown_minutes": 0}


async def immediate(fn, *args):
    return fn(*args)


class TopicDiscussionTests(TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.state = State(self.root / "mash-data")
        self.policy = Policy(self.state, CONFIG)

    def run_local(self, coroutine):
        # The synthetic transports complete inline and use real, isolated state files.
        with patch("asyncio.to_thread", immediate), self.assertRaises(StopIteration):
            coroutine.send(None)

    def discussed(self):
        with self.state.transaction(ROLE, "proactive.json") as data:
            return data.get("discussed", [])

    def test_spoken_then_shelved_suppresses_only_today_across_restart(self):
        self.assertTrue(self.policy.reserve(ROLE, "one", "clip", NOW))
        for outcome in ("queued_cue", "spoken", "spoken", "ignored", "ignored", "spoken"):
            self.policy.ack(ROLE, "one", outcome, NOW)
        self.assertEqual([], self.discussed())
        with self.state.transaction(ROLE, "proactive.json") as data:
            self.assertEqual(1, data["ignored"])
        restarted = Policy(State(self.state.root), CONFIG)
        self.assertFalse(restarted.reserve(ROLE, "two", "clip", NOW))
        self.assertTrue(restarted.reserve(ROLE, "two", None, NOW))
        self.assertFalse(restarted.attach_topic(ROLE, "two", "clip"))
        self.assertTrue(restarted.attach_topic(ROLE, "two", "other"))
        restarted.ack(ROLE, "two", "expired", NOW)
        self.assertTrue(restarted.reserve(ROLE, "three", "clip", NOW + timedelta(minutes=11)))

    def test_expiry_or_ignore_without_spoken_does_not_consume_topic(self):
        for index, outcome in enumerate(("expired", "ignored")):
            proposal = f"p{index}"
            self.assertTrue(self.policy.reserve(ROLE, proposal, "clip", NOW))
            self.policy.ack(ROLE, proposal, outcome, NOW)
        self.assertTrue(self.policy.reserve(ROLE, "again", "clip", NOW))
        self.assertEqual([], self.discussed())

    def test_delivery_uses_ack_day_and_respects_existing_cooldown(self):
        policy = Policy(self.state, {"min_cooldown_minutes": 30})
        self.assertTrue(policy.reserve(ROLE, "one", "clip", NOW))
        after_midnight = NOW + timedelta(minutes=11)
        policy.ack(ROLE, "one", "spoken", after_midnight)
        self.assertFalse(policy.reserve(ROLE, "two", "other", after_midnight))
        later = after_midnight + timedelta(hours=1)
        self.assertFalse(policy.reserve(ROLE, "two", "clip", later))
        self.assertTrue(policy.reserve(ROLE, "two", "other", later))
        self.assertEqual([], self.discussed())

    def adapter(self, cls=Adapter):
        state_type = PersonalState if cls is PersonalAdapter else State
        self.state = state_type(self.state.root)
        self.state.bootstrap(ROLE, "channel", "letter")
        if not self.state.entries(ROLE):
            for key in ("older", "clip", "diary", "foreign"):
                self.state.write_entry(ROLE, {"id": key, "roleId": "other" if key == "foreign" else ROLE,
                                              "chapter": "diary" if key == "diary" else "topics",
                                              "title": "化石保护技术", "bodyMarkdown": "fixture"})
        adapter = cls(None, self.root, self.state, None, {"proactive": CONFIG}, None)
        adapter.role = ROLE
        adapter.persona = {"roleId": ROLE}
        adapter.client = SimpleNamespace(command=AsyncMock())
        return adapter

    def exchange(self, adapter, topic, *, message="msg", text="question", outcome="run.completed", reply="reply"):
        async def events(**kwargs):
            yield outcome, {"output": reply, "session_id": kwargs["body"]["session_id"]}

        adapter.gateway = SimpleNamespace(run=events)
        payload = {"roleId": ROLE, "mainChannelId": "channel", "letterId": "letter",
                   "clientMessageId": message, "text": text}
        if topic is not None:
            payload["topicRefId"] = topic
        run = {"id": "run", "role": ROLE, "letter": "letter"}
        adapter.client.command.reset_mock()
        self.run_local(adapter.turn(run, payload, self.state.active(ROLE, "channel", "letter")))
        return [call.args[0] for call in adapter.client.command.await_args_list]

    def test_explicit_exchange_is_durable_idempotent_and_role_local(self):
        with self.state.transaction(ROLE, "proactive.json", write=True) as data:
            data["discussed"] = ["legacy"]
        adapter = self.adapter()
        for message in ("first", "followup"):
            self.assertEqual("turn.completed", self.exchange(adapter, "clip", message=message)[-1])
        self.assertEqual(["legacy", "clip"], self.discussed())
        restarted = Policy(State(self.state.root), CONFIG)
        later = NOW + timedelta(days=2)
        for topic in ("legacy", "clip"):
            self.assertFalse(restarted.reserve(ROLE, "next", topic, later))
        self.assertTrue(restarted.reserve("other", "next", "clip", later))
        self.assertTrue(restarted.reserve(ROLE, "next", None, later))
        self.assertFalse(restarted.attach_topic(ROLE, "next", "clip"))

    def test_personal_invitation_or_feedback_alone_is_not_a_discussion(self):
        adapter = self.adapter(PersonalAdapter)
        self.run_local(adapter.dispatch("journal.topic.feedback", {"entryId": "clip", "choice": "more"}, "r"))
        self.assertEqual("turn.completed", self.exchange(adapter, None, text="化石保护技术")[-1])
        self.assertEqual([], self.discussed())
        self.assertEqual("turn.completed", self.exchange(adapter, "clip", message="second")[-1])
        self.assertEqual(["clip"], self.discussed())

    def test_missing_unrelated_empty_or_duplicate_turn_cannot_claim_a_topic(self):
        adapter = self.adapter()
        for i, topic in enumerate((None, "missing", "diary", "foreign")):
            self.assertEqual("turn.completed", self.exchange(adapter, topic, message=f"m{i}")[-1])
        self.assertEqual("turn.completed", self.exchange(adapter, "clip", text="  ")[-1])
        self.assertEqual("turn.completed", self.exchange(adapter, "clip", message="m0")[-1])
        self.assertEqual([], self.discussed())

    def test_unsuccessful_exchanges_do_not_count(self):
        adapter = self.adapter()
        for outcome in ("run.failed", "run.interrupted", "run.cancelled", "run.completed"):
            self.assertEqual("turn.failed", self.exchange(adapter, "clip", outcome=outcome, reply="")[-1])
        adapter.client.command.side_effect = [None, None, Fault("UNAVAILABLE"), None]
        self.assertEqual("turn.failed", self.exchange(adapter, "clip")[-1])
        self.assertEqual([], self.discussed())

    def test_metadata_error_does_not_send_a_second_terminal_event(self):
        adapter = self.adapter()
        with patch.object(adapter.policy, "mark_discussed", side_effect=OSError):
            self.assertEqual(["turn.started", "turn.delta", "turn.completed"], self.exchange(adapter, "clip"))
        self.assertEqual([], self.discussed())

    def pulse(self, adapter, now):
        adapter.generator = SimpleNamespace(generate=AsyncMock(return_value="可以歇一会儿。"))
        adapter.client.request = AsyncMock(return_value={"outcome": "spoken"})
        letters = [{"role": "user", "excerpt": "化石保护技术"}]
        with patch("hermes_mash.adapter.datetime") as clock, \
                patch("hermes_mash.adapter.activity", AsyncMock(return_value={})), \
                patch("hermes_mash.adapter.grounded_context", return_value={}), \
                patch.object(self.state, "proactive_turns", return_value=letters):
            clock.now.return_value.astimezone.return_value = now
            self.run_local(adapter.pulse(ROLE, {"trigger": "idle_resumed"}))
        adapter.client.request.assert_awaited_once()
        return adapter.client.request.await_args.args[-1]

    def test_pulse_skips_delivered_clippings_but_keeps_care_text(self):
        adapter = self.adapter()
        for expected in ("clip", "older", None):
            body = self.pulse(adapter, NOW)
            self.assertEqual(expected, body.get("topicRefId"))
            self.assertEqual(expected is not None, "手记" in body["text"])
            self.assertEqual([], self.discussed())

    def test_same_clipping_returns_until_an_explicit_reply_succeeds(self):
        adapter = self.adapter()
        first = self.pulse(adapter, NOW)
        self.assertEqual("clip", first["topicRefId"])
        with patch("hermes_mash.adapter.datetime") as clock:
            clock.now.return_value.astimezone.return_value = NOW
            self.run_local(adapter.dispatch("ambient.proactive_ack",
                                           {"proactiveId": first["proactiveId"], "outcome": "ignored"}, "ack"))
        self.assertEqual([], self.discussed())
        # Use a fresh adapter over the same archive on each subsequent day.
        restarted = self.adapter()
        second = self.pulse(restarted, NOW + timedelta(days=1))
        self.assertEqual(first["topicRefId"], second["topicRefId"])
        self.assertEqual("turn.completed", self.exchange(restarted, second["topicRefId"])[-1])
        self.assertEqual(["clip"], self.discussed())
        self.assertEqual("older", self.pulse(self.adapter(), NOW + timedelta(days=2))["topicRefId"])

    def test_brief_requires_session_verification_and_preserves_native_input(self):
        adapter = self.adapter()
        self.state.write_entry(ROLE, {"id": "brief", "chapter": "topics", "title": "Brief"})
        calls = []

        async def events(**kwargs):
            calls.append(kwargs["body"])
            yield "run.completed", {"output": "reply", "session_id": "original"}

        adapter.brief_route = SimpleNamespace(role=ROLE, topic="brief", session="original",
                                              verify=AsyncMock(side_effect=[Fault("UNAVAILABLE"), None]),
                                              gateway=SimpleNamespace(run=events))
        self.assertEqual("turn.failed", self.exchange(adapter, "brief")[-1])
        self.assertEqual([], self.discussed())
        self.assertEqual("turn.completed", self.exchange(adapter, "brief", message="second")[-1])
        self.assertEqual([{"input": "question", "session_id": "original"}], calls)
        self.assertEqual(["brief"], self.discussed())
