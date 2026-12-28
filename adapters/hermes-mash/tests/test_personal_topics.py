import asyncio
from contextlib import nullcontext
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import AsyncMock, patch

from hermes_mash import personal
from hermes_mash.personal import PersonalAdapter, PersonalState
from hermes_mash.routine import Task
from hermes_mash.topic_research import SEARCHES, clipping


ROLE = "official.mash.paladin"
NOW = datetime(2026, 12, 25, 16, 40, tzinfo=timezone(timedelta(hours=9)))


class PersonalTopicFixture:
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.state = PersonalState(self.root / "mash-data")
        self.state.bootstrap(ROLE, "main", "letter")
        self.adapter = PersonalAdapter(None, self.root, self.state, None, {
            "proactive": {"min_cooldown_minutes": 60, "ignore_limit": 3}
        }, None)
        self.adapter.client = SimpleNamespace(request=AsyncMock(return_value={"outcome": "spoken"}))
        self.adapter.role = ROLE
        self.adapter.persona = {"roleId": ROLE}
        self.clock = self.enterContext(patch("hermes_mash.personal.datetime"))
        self.at(NOW)

    def at(self, now):
        self.clock.now.return_value.astimezone.return_value = now

    def run_local(self, coroutine):
        # Synthetic Stage and generation transports resolve inline.
        with self.assertRaises(StopIteration):
            coroutine.send(None)

    def clip(self, kind="morning", label="Blender 动画", age=0, verified=True):
        date = NOW - timedelta(days=age, hours=2)
        query = next(key for key, (name, _) in SEARCHES.items() if name == label)
        urls = [f"https://example.{suffix}/{kind}/{age}" for suffix in ("com", "org")]
        pages = [{"url": url, "content": "fixture " * 15} for url in urls]
        stamp = date.isoformat()
        with patch("hermes_mash.topic_research.utcnow", return_value=stamp), \
                patch("hermes_mash.personal.utcnow", return_value=stamp):
            draft = clipping(query, dict.fromkeys(urls, "synthetic-page-title"), pages if verified else [])
            task = Task(kind, date.date())
            self.assertTrue(self.adapter.add_note(ROLE, task, draft))
        return f"{kind}_{date.date()}"

    def say(self, user, reply="fixture-reply"):
        with patch("hermes_mash.state.utcnow", return_value=NOW.isoformat()):
            self.state.record_turn({"roleId": ROLE, "letterId": "letter"}, "msg", user, reply, [])

    def vote(self, topic, choice):
        self.run_local(self.adapter.dispatch("journal.topic.feedback", {"entryId": topic, "choice": choice}, "r"))

    def pulse(self, trigger="idle_resumed", window=None, dnd=False):
        client = self.adapter.client
        client.request.reset_mock()
        context = {"opportunity": window} if window else {}
        self.run_local(self.adapter.pulse(ROLE, {"trigger": trigger, "context": context, "dnd": {"active": dnd}}))
        if client.request.await_count:
            client.request.assert_awaited_once()
            args = client.request.await_args.args
            self.assertEqual(("POST", "/v1/stage/propose-proactive"), args[:2])
            return args[2]

    def ledger(self):
        with self.state.transaction(ROLE, "proactive.json") as data:
            return data

    def conversations(self, *, minutes=0, done=(), answer="1 nod happy"):
        self.adapter.topic_generator = AsyncMock()
        self.adapter.topic_generator.generate.return_value = answer
        return self.enterContext(patch.object(personal, "activity", AsyncMock(return_value={
            "todayMinutes": minutes, "completedToday": list(done)})))


class PersonalTopicTests(PersonalTopicFixture, TestCase):
    def test_recent_conversation_without_clips_keeps_text_local_and_once_per_topic(self):
        self.conversations(answer="1 thinking serious")
        self.say("最近我在练吉他，synthetic-private，换和弦有点慢。")
        body = self.pulse()
        self.assertEqual(("thinking", "serious"), (body["actionId"], body["emotion"]))
        self.assertIn("吉他", body["text"])
        self.assertNotIn("资料", body["text"])
        self.assertNotIn("synthetic", body["text"])
        self.assertTrue(body["topicRefId"].startswith("chat_"))
        self.assertFalse(self.state.entries(ROLE))
        self.adapter.topic_generator.generate.assert_awaited_once()
        data = self.adapter.topic_generator.generate.await_args.args[1]
        self.assertEqual({"number", "topic", "mentioned", "followed", "ageDays"}, set(data["candidates"][0]))
        self.assertNotIn("synthetic", json.dumps(data))
        self.assertNotIn("换和弦", json.dumps(data, ensure_ascii=False))
        self.assertNotIn("吉他", json.dumps(self.ledger(), ensure_ascii=False))
        with patch("hermes_mash.state.utcnow", return_value=(NOW + timedelta(hours=1)).isoformat()):
            self.state.record_turn({"roleId": ROLE, "letterId": "letter"}, "second",
                                   "今天练习吉他，换和弦顺多了。", "好的", [])
        self.at(NOW + timedelta(hours=2))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_awaited_once()

    def test_verified_interest_and_less_feedback_work_without_current_clips(self):
        self.conversations()
        self.adapter.profile = {"confirmedPreferences": [{"text":"喜欢天文和星座，synthetic"}]}
        body = self.pulse()
        self.assertIn("星", body["text"])
        self.assertNotIn("synthetic", str(self.adapter.topic_generator.generate.await_args))
        self.at(NOW + timedelta(days=1))
        with self.state.transaction(ROLE, "topic-feedback.json", write=True) as data:
            data["items"] = {"prior":{"weight":-1,"title":"资料对读 · 星座与神话"}}
        self.assertIsNone(self.pulse())

    def test_completed_activity_is_an_option_without_todo_content(self):
        self.conversations(minutes=42, done=["synthetic-private-task"])
        body = self.pulse()
        self.assertTrue(any(key in body["text"] for key in ("专注", "待办", "完成")))
        data = self.adapter.topic_generator.generate.await_args.args[1]
        self.assertEqual(2, len(data["candidates"]))
        for value in ("42", "synthetic-private-task"):
            self.assertNotIn(value, str(data))
            self.assertNotIn(value, body["text"])

    def test_activity_is_rechecked_and_selection_is_single_flight(self):
        facts = self.conversations()
        async def after_choice(*args):
            await self.adapter.pulse(ROLE, {"trigger":"idle_resumed", "dnd":{"active":False}})
            return {"todayMinutes":0, "completedToday":[]}

        async def first(*args):
            facts.side_effect = after_choice
            return {"todayMinutes":0, "completedToday":["fixture"]}

        facts.side_effect = first
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.assertEqual(2, facts.await_count)
        self.assertFalse(self.ledger())

    def test_model_question_is_used_only_if_grounded_and_safe(self):
        self.conversations(answer="1 hold happy\n前辈，今天想用吉他弹哪首歌？")
        self.say("最近想学吉他")
        body = self.pulse()
        self.assertEqual("前辈，今天想用吉他弹哪首歌？", body["text"])
        self.assertNotIn("actionId", body)
        self.at(NOW + timedelta(days=1))
        self.adapter.topic_generator.generate.return_value = "1 nod happy\n前辈，你说过要送我一把吉他？"
        self.assertNotIn("送我", self.pulse()["text"])

    def test_declined_confirmed_interest_and_shelved_question_are_not_recalled(self):
        self.conversations()
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢摄影"}]}
        self.say("我现在不想聊摄影")
        self.assertIsNone(self.pulse())
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢钢琴"}]}
        body = self.pulse()
        request = dict(roleId=ROLE, letterId="letter", topicRefId=body["topicRefId"])
        self.assertIsNone(self.adapter.turn_topic({**request, "letterId":"other"}))
        self.adapter.policy.ack(ROLE, body["proactiveId"], "ignored", NOW)
        self.assertIsNone(self.adapter.turn_topic(request))
        self.assertFalse(self.ledger().get("discussed"))

    def test_latest_quiet_request_suppresses_conversation_and_interest(self):
        self.conversations(minutes=20)
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢摄影"}]}
        self.say("今天想安静一会儿")
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_no_signal_from_assistant_negation_correction_or_expired_conversation(self):
        self.conversations()
        self.say("我不喜欢摄影，也别再问我跑步的事了。", "吉他和星座")
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢咖啡"}],
                                "memoryCorrections":[{"action":"delete","wrongClaim":"喜欢咖啡"}]}
        self.assertIsNone(self.pulse())
        self.adapter.profile = {}
        self.say("喜欢吉他")
        self.at(NOW + timedelta(days=8))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())

    def test_negative_or_invalid_decision_keeps_quiet_and_does_not_consume_slot(self):
        facts = self.conversations(answer="SKIP")
        self.say("想学摄影")
        self.assertIsNone(self.pulse(dnd=True))
        facts.assert_not_awaited()
        for decision in ("SKIP", "1 drag surprised", None):
            self.adapter.topic_generator.generate.return_value = decision
            self.assertIsNone(self.pulse())
        self.assertEqual(3, self.adapter.topic_generator.generate.await_count)
        self.assertFalse(self.ledger())

    def test_short_answer_references_only_the_invitation_and_records_actual_exchange(self):
        self.conversations()
        self.say("我这周开始练习吉他了")
        body = self.pulse()
        self.assertFalse(self.ledger().get("discussed"))
        self.adapter.client.command = AsyncMock()
        sent = []

        async def respond(**kwargs):
            sent.append(kwargs["body"])
            yield "run.completed", {"output":"fixture reply", "session_id":kwargs["body"]["session_id"]}

        async def immediate(fn, *args):
            return fn(*args)

        self.adapter.gateway = SimpleNamespace(run=respond)
        payload = {"clientMessageId":"follow", "roleId":ROLE, "letterId":"letter", "mainChannelId":"main",
                   "text":"好呀", "topicRefId":body["topicRefId"], "acceptDeliveries":True}
        run = {"id":"run_" + "c"*32, "role":ROLE, "letter":"letter"}
        with patch("asyncio.to_thread", immediate):
            self.run_local(self.adapter.turn(run, payload, self.state.active(ROLE, "main", "letter")))
            self.assertEqual("好呀", sent[0]["input"])
            self.assertIn(body["text"], sent[0]["instructions"])
            self.assertEqual([body["topicRefId"]], self.ledger()["discussed"])
            self.run_local(self.adapter.turn(run, {**payload, "clientMessageId":"again"},
                                              self.state.active(ROLE, "main", "letter")))
            self.assertNotIn(body["text"], sent[1]["instructions"])

    def test_local_pick_uses_user_interest_and_connects_to_existing_receipts(self):
        topic = self.clip(age=1)
        self.clip("followup", "模型检索评测")
        self.say("Blender", "模型检索评测")
        body = self.pulse()
        self.assertEqual(topic, body["topicRefId"])
        self.assertIn("Blender 动画", body["text"])
        self.assertNotIn("synthetic-page-title", body["text"])
        self.assertNotIn("https", body["text"])
        self.assertEqual(topic, self.ledger()["proposals"][body["proactiveId"]]["topic"])
        self.assertFalse(self.ledger().get("discussed"))
        self.at(NOW + timedelta(hours=2))
        self.assertIsNone(self.pulse())
        self.at(NOW + timedelta(days=1))
        self.assertEqual(topic, self.pulse()["topicRefId"])
        self.adapter.policy.mark_discussed(ROLE, topic)
        self.at(NOW + timedelta(days=2))
        self.assertIsNone(self.pulse())

    def test_less_blocks_related_clipping_and_more_can_resume_it(self):
        original = self.clip("interest", "星座与神话", age=3)
        related = self.clip("interest", "四季星座的变化", age=1)
        self.adapter.policy.mark_discussed(ROLE, original)
        self.vote(original, "less")
        self.assertIsNone(self.pulse())
        self.vote(original, "more")
        self.assertEqual(related, self.pulse()["topicRefId"])

    def test_no_proposal_or_generation_for_unverified_stale_foreign_or_unrelated_topics(self):
        self.clip(verified=False)
        self.clip("interest", "星座与神话", age=7)
        foreign = self.clip("followup", "Blender 反向运动学")
        self.clip("interest", "茶汤里的科学", age=2)
        with self.state.transaction(ROLE, "journal.json", write=True) as data:
            data["entries"][foreign]["roleId"] = "other"
        self.say("Blender 星座", "茶汤")
        self.adapter.generator = AsyncMock()
        self.assertIsNone(self.pulse())
        self.adapter.generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())

    def test_quiet_busy_and_brief_sessions_do_not_request_topics(self):
        self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()
        self.assertIsNone(self.pulse(dnd=True))
        self.adapter.runs[ROLE] = {}
        self.assertIsNone(self.pulse())
        self.adapter.runs.clear()
        self.adapter.pending["question"] = {}
        self.assertIsNone(self.pulse())
        self.adapter.pending.clear()
        self.adapter.profile = {"proactivePreferences": {"mode": "off"}}
        self.assertIsNone(self.pulse())
        self.adapter.profile = {}
        with self.state.transaction(ROLE, "letters.json", write=True) as data:
            data["letters"]["letter"]["briefTopicId"] = "native"
        self.assertIsNone(self.pulse())
        self.adapter.generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())

    def test_care_windows_do_not_become_topic_reminders(self):
        self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()
        for hour, trigger, window in [(9, "day_started", None), (12, "idle_resumed", "lunch"),
                                      (15, "focus_done", None)]:
            self.at(NOW.replace(hour=hour))
            self.assertNotIn("topicRefId", self.pulse(trigger, window))
        self.adapter.generator.generate.assert_not_awaited()

    def test_generator_selects_only_numbered_options_and_never_receives_source_text(self):
        blender = self.clip(age=1)
        stars = self.clip("interest", "星座与神话")
        self.vote(stars, "more")
        self.say("Blender synthetic-letter", "synthetic-reply")
        self.adapter.generator = AsyncMock()
        self.adapter.generator.generate.return_value = "2"
        body = self.pulse()
        self.adapter.generator.generate.assert_awaited_once()
        payload = self.adapter.generator.generate.await_args.args[1]
        self.assertEqual({"occasion", "period", "candidates"}, set(payload))
        rows = payload["candidates"]
        self.assertEqual(2, len(rows))
        self.assertEqual([1, 2], [row["number"] for row in rows])
        for row in rows:
            self.assertEqual({"number", "topic", "mentioned", "followed", "ageDays"}, set(row))
        for raw in ("synthetic", "https", ROLE, stars, blender):
            self.assertNotIn(raw, json.dumps(payload))
        ids = {"星座与神话": stars, "Blender 动画": blender}
        self.assertEqual(ids[rows[1]["topic"]], body["topicRefId"])
        self.assertIn(rows[1]["topic"], body["text"])

    def test_skip_invalid_output_or_timeout_never_consumes_budget_or_posts_a_fallback(self):
        topic = self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()
        for response in ("SKIP", None, "2", "0", "1. Discuss!", topic):
            self.adapter.generator.generate.return_value = response
            self.assertIsNone(self.pulse())
            self.assertFalse(self.ledger())
        self.assertEqual(6, self.adapter.generator.generate.await_count)

    def test_topic_choice_and_expression_share_one_isolated_generation(self):
        topic = self.clip()
        self.say("Blender synthetic-letter")
        self.adapter.topic_generator = AsyncMock()
        self.adapter.topic_generator.generate.return_value = "1 thinking serious"
        self.adapter.generator = AsyncMock()
        body = self.pulse()
        self.adapter.generator.generate.assert_not_awaited()
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.assertEqual((topic, "thinking", "serious"),
                         (body["topicRefId"], body["actionId"], body["emotion"]))
        self.assertNotIn("synthetic", json.dumps(self.adapter.topic_generator.generate.await_args.args[1]))
        self.assertNotIn("thinking", body["text"])
        self.assertFalse(self.ledger().get("discussed"))
        self.assertIsNone(self.pulse())
        self.assertEqual(1, self.adapter.topic_generator.generate.await_count)

    def test_only_complete_allowlisted_topic_decisions_are_accepted(self):
        self.clip()
        self.say("Blender")
        self.adapter.topic_generator = AsyncMock()
        for reply in ("1 drag happy", "1 nod evil", "1 nod happy\n2", "0 nod shy", "2 nod shy",
                      "1  nod happy", "1 greet_proactive happy extra", "SKIP", None):
            self.adapter.topic_generator.generate.return_value = reply
            self.assertIsNone(self.pulse())
            self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.return_value = "1 hold surprised"
        body = self.pulse()
        self.assertNotIn("actionId", body)
        self.assertEqual("surprised", body["emotion"])

    def test_only_a_model_chosen_unopened_invitation_can_request_the_arrival_voice(self):
        self.clip()
        self.say("Blender")
        self.adapter.topic_generator = AsyncMock()
        for invalid in ("1 hold happy D02", "1 hold happy D05 D05", "1 hold happy D05.wav"):
            self.adapter.topic_generator.generate.return_value = invalid
            self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.return_value = "1 hold happy D05"
        proposal = self.pulse()
        self.assertEqual("D05", proposal["dialogueVoice"])
        self.assertNotIn("D05", proposal["text"])
        self.assertNotIn("speech", proposal)
        self.assertEqual(4, self.adapter.topic_generator.generate.await_count)

    def test_topic_only_profile_is_separate_from_reader_and_diary(self):
        self.adapter.gateway = SimpleNamespace(base="http://127.0.0.1:8642/p/mash", headers={"Authorization": "Bearer fixture"})
        config = {"proactive": {"generation_profile": "topic-only"}}
        with patch.object(personal, "_generation_config", return_value=config):
            personal.configure_generation(self.adapter)
            self.assertEqual("topic-only", self.adapter.topic_generator.name)
            self.assertIsNone(self.adapter.diary_generator)
            self.assertIsNone(self.adapter.generator)
            config["proactive"]["mode"] = "off"
            personal.configure_generation(self.adapter)
            self.assertIsNone(self.adapter.topic_generator)
        with self.assertRaises(personal.Fault):
            personal.settings({"plugins": {"entries": {"hermes-mash": {
                "config": {"proactive": {"generation_profile": "../invalid"}}}}}})

    def test_recheck_current_context_after_selection(self):
        topic = self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()

        async def select(*args, **kwargs):
            self.adapter.runs[ROLE] = {}
            return "1"

        self.adapter.generator.generate.side_effect = select
        self.assertIsNone(self.pulse())
        self.adapter.runs.clear()

        async def withdraw(*args, **kwargs):
            self.state.remove_entry(ROLE, topic)
            return "1"

        self.adapter.generator.generate.side_effect = withdraw
        self.assertIsNone(self.pulse())
        self.assertEqual(2, self.adapter.generator.generate.await_count)
        self.assertFalse(self.ledger())

    def test_cooldown_budget_and_pending_suppress_generation_before_the_call(self):
        self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()
        self.adapter.generator.generate.return_value = "1"
        policy = self.adapter.policy
        policy.reserve(ROLE, "first", None, NOW)
        self.assertIsNone(self.pulse())
        policy.ack(ROLE, "first", "spoken", NOW)
        self.assertIsNone(self.pulse())
        self.at(NOW + timedelta(hours=2))
        (self.root / "stage-r4-preferences.json").write_text('{"invitationLimit":2}')
        self.assertIsNotNone(self.pulse())
        self.clip("followup", "Blender 反向运动学")
        self.at(NOW + timedelta(hours=4))
        self.assertIsNone(self.pulse())
        self.adapter.generator.generate.assert_awaited_once()

    def test_evening_skip_can_be_reconsidered_but_expired_window_is_not_delivered(self):
        self.clip()
        self.say("Blender")
        self.at(NOW.replace(hour=18, minute=59, second=55))
        self.adapter.generator = AsyncMock()
        self.adapter.generator.generate.return_value = "SKIP"
        self.assertIsNone(self.pulse(window="evening"))
        self.assertFalse(self.ledger())

        async def late(*args, **kwargs):
            self.at(NOW.replace(hour=19, minute=0))
            return "1"

        self.adapter.generator.generate.side_effect = late
        self.assertIsNone(self.pulse(window="evening"))
        self.assertFalse(self.ledger())

    def test_topic_generator_uses_only_personal_opt_in_independent_of_diary(self):
        self.adapter.gateway = SimpleNamespace(base="http://127.0.0.1:8642/p/mash", headers={"Authorization": "Bearer fixture"})
        config = {"patrol": {"generation_profile": "patrol-only"}, "diary": {"enabled": False}}
        with patch.object(personal, "settings", return_value=config), patch.object(personal, "native_config", return_value={}):
            personal.configure_generation(self.adapter)
            self.assertIsNone(self.adapter.generator)
            config["generation_profile"] = "personal-writer"
            personal.configure_generation(self.adapter)
            self.assertEqual("personal-writer", self.adapter.generator.name)
            self.assertIsNone(self.adapter.diary_generator)
            config["proactive"] = {"mode": "off"}
            config["diary"]["enabled"] = True
            personal.configure_generation(self.adapter)
            self.assertEqual("personal-writer", self.adapter.diary_generator.name)
            self.assertIsNone(self.adapter.generator)
            self.clip()
            self.say("Blender")
            self.assertIsNone(self.pulse())

    def test_existing_generator_rejects_tools_and_makes_at_most_one_completion(self):
        topic = self.clip()
        self.say("Blender synthetic-letter")
        calls = []
        tools_enabled = True

        def request(method, url, **kwargs):
            calls.append(method)
            if url.endswith("/models"):
                result = {"data": [{"id": "isolated"}]}
            elif url.endswith("/toolsets"):
                result = {"platform": "api_server", "data": [{"enabled": tools_enabled}]}
            else:
                self.assertTrue(url.endswith("/chat/completions"))
                payload = json.loads(kwargs["json"]["messages"][1]["content"])
                self.assertEqual("Blender 动画", payload["candidates"][0]["topic"])
                self.assertNotIn("synthetic", json.dumps(payload))
                result = {"choices": [{"finish_reason": "stop", "message": {"content": "1"}}]}
            end = asyncio.IncompleteReadError(json.dumps(result).encode(), 65537)
            response = SimpleNamespace(status=200, content=SimpleNamespace(readexactly=AsyncMock(side_effect=end)))
            return nullcontext(response)

        self.adapter.generator = personal.Generator(SimpleNamespace(request=request), "isolated", None)
        with patch("hermes_mash.generation.generation_endpoint", return_value=("http://localhost", "fixture")), \
                patch("asyncio.timeout", return_value=nullcontext()):
            self.assertIsNone(self.pulse())
            self.assertEqual(["GET", "GET"], calls)
            self.assertFalse(self.ledger())
            tools_enabled = False
            calls.clear()
            self.assertEqual(topic, self.pulse()["topicRefId"])
            self.assertEqual(["GET", "GET", "POST"], calls)

    def test_model_choice_cannot_outlive_role_letter_preferences_or_feedback(self):
        topic = self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()
        prefs = self.root / "stage-r4-preferences.json"

        def change_letter():
            self.state.letter("letter.tear", {"roleId": ROLE, "letterId": "letter", "mainChannelId": "main"})

        for change in (lambda: setattr(self.adapter, "persona", {"roleId": ROLE}),
                       lambda: prefs.write_text('{"routinePaused":true}'),
                       change_letter, lambda: self.vote(topic, "less")):
            async def select(*args, **kwargs):
                change()
                return "1"

            self.adapter.generator.generate.side_effect = select
            self.assertIsNone(self.pulse())
            prefs.write_text("{}")
            self.assertFalse(self.ledger())
        self.assertEqual(4, self.adapter.generator.generate.await_count)

    def test_simultaneous_pulses_produce_only_one_decision_and_one_invitation(self):
        topic = self.clip()
        self.say("Blender")
        self.adapter.generator = AsyncMock()

        async def reenter(*args, **kwargs):
            await self.adapter.pulse(ROLE, {"trigger": "idle_resumed", "dnd": {"active": False}})
            return "1"

        self.adapter.generator.generate.side_effect = reenter
        self.assertEqual(topic, self.pulse()["topicRefId"])
        self.adapter.generator.generate.assert_awaited_once()
        self.assertEqual(1, self.ledger()["count"])

    def test_evening_activity_check_may_finish_after_the_window(self):
        topic = self.clip()
        self.vote(topic, "more")
        self.at(NOW.replace(hour=18, minute=59, second=59))
        self.adapter.generator = AsyncMock()

        async def late(*args):
            self.at(NOW.replace(hour=19, minute=0))
            return {"todayMinutes": 20, "completedToday": []}

        with patch.object(personal, "activity", late):
            self.assertIsNone(self.pulse(window="evening"))
        self.adapter.generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())

    def test_untrusted_title_single_host_and_substring_are_not_signals(self):
        topic = self.clip()
        other = self.clip("interest", "星座与神话")
        self.clip("followup", "Blender 反向运动学")
        with self.state.transaction(ROLE, "journal.json", write=True) as data:
            entries = data["entries"]
            entries[topic]["title"] += " synthetic-text"
            entry = entries[other]
            entry["bodyMarkdown"] = entry["bodyMarkdown"].replace("example.org", "www.example.com")
        self.say("星座 like")
        self.adapter.generator = AsyncMock()
        self.assertIsNone(self.pulse())
        self.adapter.generator.generate.assert_not_awaited()

    def test_returned_topic_id_reaches_the_letter_and_only_a_completed_exchange_marks_it(self):
        topic = self.clip("interest", "星座与神话")
        self.vote(topic, "more")
        self.adapter.generator = AsyncMock()
        self.adapter.generator.generate.return_value = "1"
        proposal = self.pulse()
        self.assertEqual(topic, proposal["topicRefId"])
        self.assertFalse(self.ledger().get("discussed"))
        self.adapter.client.command = AsyncMock()

        async def immediate(fn, *args):
            return fn(*args)

        async def respond(**kwargs):
            self.assertIn(topic, kwargs["body"]["instructions"])
            yield "run.completed", {"output": "fixture reply", "session_id": kwargs["body"]["session_id"]}

        self.adapter.gateway = SimpleNamespace(run=respond)
        payload = {"clientMessageId": "question", "roleId": ROLE, "letterId": "letter", "mainChannelId": "main",
                   "text": "fixture question", "topicRefId": proposal["topicRefId"], "acceptDeliveries": True}
        run = {"id": "run_" + "a" * 32, "role": ROLE, "letter": "letter"}
        with patch("asyncio.to_thread", immediate):
            self.run_local(self.adapter.turn(run, payload, self.state.active(ROLE, "main", "letter")))
        self.assertEqual("turn.completed", self.adapter.client.command.await_args.args[0])
        self.assertEqual([topic], self.ledger()["discussed"])
        self.at(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.adapter.generator.generate.assert_awaited_once()

    def test_local_ranking_prefers_specific_match_and_limits_model_to_three(self):
        self.clip()
        specific = self.clip("followup", "Blender 反向运动学")
        self.clip("interest", "星座与神话")
        self.clip("interest", "植物与花期", age=1)
        self.say("Blender IK 星座 植物")
        self.adapter.generator = AsyncMock()
        self.adapter.generator.generate.return_value = "SKIP"
        self.assertIsNone(self.pulse())
        self.assertEqual(3, len(self.adapter.generator.generate.await_args.args[1]["candidates"]))
        self.adapter.generator = None
        self.assertEqual(specific, self.pulse()["topicRefId"])

    def test_no_latin_substring_match_and_no_retargeting_native_brief(self):
        topic = self.clip("followup", "Blender 反向运动学")
        self.say("like")
        self.assertIsNone(self.pulse())
        self.vote(topic, "more")
        self.adapter.brief_route = SimpleNamespace(role=ROLE, topic=topic)
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())


class TopicContinuityFixture(PersonalTopicFixture):
    def setUp(self):
        super().setUp()
        self.conversations()

    def restart(self, now):
        self.at(now)
        self.state = PersonalState(self.state.root)
        self.adapter = PersonalAdapter(None, self.root, self.state, None, self.adapter.config, None)
        self.adapter.role = ROLE
        self.adapter.persona = {"roleId": ROLE}
        self.adapter.client = SimpleNamespace(request=AsyncMock(return_value={"outcome": "spoken"}))
        self.adapter.topic_generator = AsyncMock()
        self.adapter.topic_generator.generate.return_value = "1 nod happy"

    def reply(self, body, text, *, stamp=NOW, outcome="run.completed", message="answer", response="知道了。"):
        async def respond(**kwargs):
            self.assertEqual(text, kwargs["body"]["input"])
            yield outcome, {"output": response, "session_id": kwargs["body"]["session_id"]}

        async def immediate(fn, *args):
            return fn(*args)

        self.at(stamp)
        self.adapter.gateway = SimpleNamespace(run=respond)
        self.adapter.client.command = AsyncMock()
        payload = dict(clientMessageId=message, roleId=ROLE, letterId="letter", mainChannelId="main",
                       text=text, acceptDeliveries=True)
        if body is not None:
            payload["topicRefId"] = body["topicRefId"]
        run = {"id":"run_" + "d"*32, "role":ROLE, "letter":"letter"}
        with patch("asyncio.to_thread", immediate), patch("hermes_mash.state.utcnow", return_value=stamp.isoformat()):
            self.run_local(self.adapter.turn(run, payload, self.state.active(ROLE, "main", "letter")))
        return self.adapter.client.command.await_args.args[0]


class TopicContinuityTests(TopicContinuityFixture, TestCase):
    def guitar(self):
        self.say("我这周在练吉他。")
        body = self.pulse()
        self.assertIn("吉他", body["text"])
        return body

    def test_busy_reply_defers_and_extends_quiet_period_without_writing_a_dislike(self):
        body = self.guitar()
        self.assertEqual("turn.completed", self.reply(body, "我在忙，晚点聊吧。"))
        self.assertFalse(self.ledger().get("discussed"))
        self.restart(NOW + timedelta(minutes=65))
        self.adapter.profile = {"confirmedPreferences":[{"text":"我喜欢摄影"}]}
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.restart(NOW + timedelta(days=1))
        self.assertEqual(body["topicRefId"], self.pulse()["topicRefId"])

    def test_change_subject_stops_this_thread_but_does_not_ban_new_user_initiative(self):
        body = self.guitar()
        self.reply(body, "先不说这个，换个话题吧。")
        self.assertFalse(self.ledger().get("discussed"))
        tomorrow = NOW + timedelta(days=1)
        self.restart(tomorrow)
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢摄影"}]}
        self.assertIn("照片", self.pulse()["text"])
        self.reply(None, "今天我又想聊吉他了。", message="restart", stamp=tomorrow)
        self.restart(tomorrow + timedelta(days=1))
        self.assertIn("吉他", self.pulse()["text"])

    def test_durable_refusal_applies_to_the_subject_not_to_other_interests(self):
        self.reply(self.guitar(), "这个话题我不感兴趣，以后别再问了。")
        self.assertFalse(self.ledger().get("discussed"))
        self.restart(NOW + timedelta(days=9))
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢吉他和摄影"}]}
        self.assertIn("照片", self.pulse()["text"])
        self.assertNotIn("吉他", str(self.adapter.topic_generator.generate.await_args))
        self.reply(None, "我现在又想聊吉他了，以后可以再聊。", message="restore", stamp=NOW + timedelta(days=9))
        self.restart(NOW + timedelta(days=10))
        self.assertIn("吉他", self.pulse()["text"])

    def test_clipping_refusal_blocks_alternate_reading_until_explicit_new_feedback(self):
        current = self.clip()
        older = self.clip("followup", "Blender 反向运动学", age=1)
        self.say("最近我在用 Blender。")
        body = self.pulse()
        self.assertEqual(current, body["topicRefId"])
        self.reply(body, "这个我没兴趣，以后不要再提。")
        self.assertFalse(self.ledger().get("discussed"))
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.vote(older, "more")
        self.assertEqual(older, self.pulse()["topicRefId"])

    def test_progress_follows_up_once_across_restart_without_disclosing_the_detail(self):
        body = self.guitar()
        self.reply(body, "换和弦有点难，我还在放慢速度练，synthetic-private。")
        self.assertEqual([body["topicRefId"]], self.ledger()["discussed"])
        self.at(NOW + timedelta(hours=3))
        self.assertIsNone(self.pulse())
        tomorrow = NOW + timedelta(days=1)
        self.restart(tomorrow)
        self.adapter.topic_generator.generate.return_value = "1 thinking serious\n前辈，你想换一把吉他吗？"
        next_body = self.pulse()
        self.assertIsNotNone(next_body)
        self.assertIn("换和弦", next_body["text"])
        self.assertNotIn("换一把", next_body["text"])
        self.assertNotEqual(body["topicRefId"], next_body["topicRefId"])
        self.assertEqual(("thinking","serious"), (next_body["actionId"], next_body["emotion"]))
        self.adapter.topic_generator.generate.assert_awaited_once()
        selection = self.adapter.topic_generator.generate.await_args.args[1]
        self.assertEqual({"occasion","period","candidates"}, set(selection))
        self.assertEqual({"number","topic","mentioned","followed","ageDays"}, set(selection["candidates"][0]))
        self.assertFalse(selection["candidates"][0]["followed"])
        for marker in ("synthetic", "换和弦", "放慢", "answer"):
            self.assertNotIn(marker, str(selection))
            self.assertNotIn(marker, json.dumps(self.ledger(), ensure_ascii=False))
        self.assertNotIn("吉他", json.dumps(self.ledger(), ensure_ascii=False))
        self.restart(tomorrow + timedelta(days=1))
        self.assertIsNone(self.pulse())

    def test_unprompted_specific_progress_waits_until_tomorrow_and_respects_resolution(self):
        self.say("昨天一直在调整角色的转身动作，还是有点生硬。")
        self.assertIsNone(self.pulse())
        tomorrow = NOW + timedelta(days=1)
        self.restart(tomorrow)
        body = self.pulse()
        self.assertIsNotNone(body)
        self.assertIn("转身", body["text"])
        self.assertNotIn("转身", str(self.adapter.topic_generator.generate.await_args))
        self.reply(body, "已经调好了，转起来很自然，就按这版。", stamp=tomorrow)
        self.assertIn(body["topicRefId"], self.ledger()["discussed"])
        self.restart(tomorrow + timedelta(days=1))
        self.assertIsNone(self.pulse())

    def test_resolution_before_reminder_and_stale_or_deleted_evidence_cancel_it(self):
        self.reply(self.guitar(), "换和弦还有点难。")
        self.reply(None, "已经解决了，换和弦现在很顺了！", message="done", stamp=NOW + timedelta(hours=1))
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.reply(None, "今天我又在练吉他，换和弦还是有点卡。", message="new", stamp=NOW + timedelta(days=1))
        self.restart(NOW + timedelta(days=2))
        self.assertTrue(self.adapter.topic_candidates(ROLE, NOW + timedelta(days=2)))
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW + timedelta(days=8)))
        self.state.letter("letter.history.delete", {"roleId":ROLE, "letterId":"letter"})
        self.assertIsNone(self.pulse())

    def test_failure_and_stale_reference_cannot_silence_a_subject(self):
        body = self.guitar()
        self.assertEqual("turn.failed", self.reply(body, "以后别再问这个了", outcome="run.failed"))
        self.assertEqual("turn.completed", self.reply(body, "这个我没兴趣", message="stale"))
        self.assertFalse(self.ledger().get("discussed"))
        self.restart(NOW + timedelta(days=1))
        self.assertIn("吉他", self.pulse()["text"])

    def test_short_responses_and_negations_do_not_create_false_permanent_preferences(self):
        from hermes_mash.conversation import _intent
        groups = {
            "later": ["我正在忙", "我在开会", "晚点吧", "改天吧", "先放放吧", "改天再跟我说",
                      "我不是不感兴趣，只是现在没空", "现在先别问，等我忙完", "今天没兴趣，改天聊",
                      "今天先别再提吉他了"],
            "switch": ["先不说这个，聊点别的吧", "换一个吧", "今天就先这样", "不用了，谢谢", "先别问这个了"],
            "decline": ["我对这个不感兴趣", "以后别再问我了", "以后不要再提这个", "这个话题我没什么兴趣"],
            "done": ["已经解决了", "转身现在很顺了", "不用调了，就按这版", "已经调好了"],
            "progress": ["还没解决", "换和弦还有点难", "这次调试又卡住了", "我打算明天再试一下"],
            "answered": ["好呀", "我不是不喜欢", "还在看电影呢，挺开心的", "我很喜欢这个话题"],
        }
        for kind, phrases in groups.items():
            for phrase in phrases:
                with self.subTest(phrase=phrase):
                    self.assertEqual(kind, _intent(phrase))

    def test_short_completion_closes_the_last_open_detail_without_reviving_generic_question(self):
        self.say("我最近在练吉他，换和弦还有点难。")
        self.reply(None, "现在已经解决了。", stamp=NOW + timedelta(minutes=1))
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_quoted_third_party_or_private_details_are_not_our_unfinished_business(self):
        for i, text in enumerate(("我朋友最近在练吉他，换和弦有点难。", "她说她最近在学摄影，还在调光圈。",
                                  "我的钢琴练习还没完成，保密。", "我最近没有练吉他，只是在看别人弹。",
                                  "请翻译这段话，我最近在调角色转身动作，有点生硬。")):
            self.reply(None, text, message=f"example{i}", stamp=NOW + timedelta(minutes=i))
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_other_hobby_is_not_assigned_the_same_unfinished_detail(self):
        self.say("我今天喜欢拍照，练吉他还没学会换和弦。")
        tomorrow = NOW + timedelta(days=1)
        topics = self.adapter.topic_candidates(ROLE, tomorrow)
        self.assertEqual(["吉他"], [t.label for t in topics if t.source == "接着聊"])
        self.reply(None, "我的转身动作已经调好了。", stamp=NOW + timedelta(minutes=5))
        topics = self.adapter.topic_candidates(ROLE, tomorrow)
        self.assertEqual(["吉他"], [t.label for t in topics if t.source == "接着聊"])

    def test_no_follow_up_just_after_midnight_or_after_correction(self):
        self.say("我最近在调整角色的转身动作，还是有点生硬。")
        tomorrow = NOW + timedelta(days=1)
        self.assertFalse(self.adapter.topic_candidates(ROLE, tomorrow.replace(hour=0)))
        self.assertTrue(self.adapter.topic_candidates(ROLE, tomorrow))
        self.adapter.profile = {"memoryCorrections":[{"action":"delete","wrongClaim":"正在调角色转身"}]}
        self.assertFalse(self.adapter.topic_candidates(ROLE, tomorrow))

    def test_followup_expires_before_display_and_can_retry_but_a_visible_one_is_not_repeated(self):
        self.say("最近调试时又卡住了，程序还没修好。")
        self.at(NOW + timedelta(days=1))
        self.adapter.client.request.return_value = {"outcome":"queued_cue"}
        body = self.pulse()
        self.adapter.policy.ack(ROLE, body["proactiveId"], "expired", NOW + timedelta(days=1))
        self.restart(NOW + timedelta(days=2))
        shown = self.pulse()
        self.assertEqual(body["topicRefId"], shown["topicRefId"])
        self.adapter.policy.ack(ROLE, shown["proactiveId"], "ignored", NOW + timedelta(days=2))
        self.restart(NOW + timedelta(days=3))
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger().get("discussed"))

    def test_two_ordinary_turns_can_give_a_specific_detail_only_in_the_same_letter(self):
        self.say("最近我又开始练吉他了。")
        self.reply(None, "换和弦还是有点难。", stamp=NOW + timedelta(minutes=1))
        self.restart(NOW + timedelta(days=1))
        self.assertIn("换和弦", self.pulse()["text"])
        self.reply(None, "已经搞定了。", message="end", stamp=NOW + timedelta(days=1, minutes=1))
        self.restart(NOW + timedelta(days=2))
        self.assertIsNone(self.pulse())

    def test_no_binding_a_detail_from_another_letter(self):
        self.say("最近我又开始练吉他了。")
        self.state.letter("letter.tear", {"roleId":ROLE, "letterId":"letter", "reason":"user_tear"})
        with self.state.transaction(ROLE, "letters.json") as data:
            new_id = data["active"]
        with patch("hermes_mash.state.utcnow", return_value=(NOW + timedelta(minutes=1)).isoformat()):
            self.state.record_turn({"roleId": ROLE, "letterId":new_id},"other","换和弦还是有点难。","好的",[])
        self.restart(NOW + timedelta(days=1))
        self.assertNotIn("换和弦", self.pulse()["text"])

    def test_only_subject_is_deferred_not_independent_subjects_in_one_clause(self):
        self.say("我最近在学吉他和钢琴。")
        topics = self.adapter.topic_candidates(ROLE, NOW)
        self.assertEqual({"吉他","钢琴"}, {x.label for x in topics})
        self.assertTrue(all(x.source == "近期交流" for x in topics))

    def test_no_repeat_via_a_new_anchor_when_reply_names_the_hobby(self):
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢吉他"}]}
        self.reply(self.pulse(), "我今天练吉他时觉得很开心。")
        self.at(NOW + timedelta(hours=2))
        self.assertIsNone(self.pulse())
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())

    def test_explicit_permission_can_restore_a_previously_rejected_named_subject(self):
        self.reply(self.guitar(), "我对吉他没兴趣，以后别再问了。")
        self.reply(None, "以后可以多聊聊吉他了。", stamp=NOW + timedelta(days=1), message="more")
        self.restart(NOW + timedelta(days=2))
        self.assertIn("吉他", self.pulse()["text"])

    def test_decline_still_applies_to_local_readings_without_topic_profile(self):
        self.clip()
        self.say("Blender")
        self.reply(self.pulse(), "这个话题以后别再提了。")
        self.restart(NOW + timedelta(days=1))
        self.adapter.topic_generator = None
        self.assertIsNone(self.pulse())

    def test_correction_during_followup_decision_prevents_delivery_and_consumes_no_slot(self):
        self.say("我调角色转身动作还有点生硬。")
        self.at(NOW + timedelta(days=1))
        async def withdraw(*args, **kwargs):
            self.adapter.profile = {"memoryCorrections":[{"action":"delete","wrongClaim":"在调转身动作"}]}
            return "1 nod serious"
        self.adapter.topic_generator.generate.side_effect = withdraw
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.assertFalse(self.ledger())

    def test_temporary_no_with_the_subject_named_remains_temporary(self):
        body = self.guitar()
        self.reply(body, "今天不想聊吉他，明天再说吧。")
        self.restart(NOW + timedelta(days=1))
        self.assertEqual(body["topicRefId"], self.pulse()["topicRefId"])

    def test_disliking_a_specific_song_does_not_opt_out_of_guitar_forever(self):
        self.reply(self.guitar(), "我不喜欢这首歌，换一首吧。")
        self.restart(NOW + timedelta(days=9))
        self.adapter.profile = {"confirmedPreferences":[{"text":"喜欢吉他"}]}
        self.assertIn("吉他", self.pulse()["text"])

    def test_new_progress_on_a_different_topic_is_not_a_followup_about_the_original_one(self):
        self.reply(self.guitar(), "最近在调角色的转身动作，还有点生硬。")
        self.restart(NOW + timedelta(days=1))
        topics = self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1))
        self.assertEqual(["动画制作"], [t.label for t in topics])
        self.assertIn("转身", topics[0].question)

    def test_followup_does_not_survive_an_explicit_later_resolution_from_the_same_letter(self):
        self.say("最近在用 Blender 调转身动作，感觉有点生硬。")
        self.reply(None, "转身这件事已经解决了。", stamp=NOW + timedelta(minutes=5))
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())

    def test_recording_failure_never_commits_the_reply_or_sends_a_second_terminal_event(self):
        body = self.guitar()
        with patch.object(self.adapter.policy, "record_response", side_effect=OSError):
            self.assertEqual("turn.completed", self.reply(body, "以后别再问这个了。"))
        events = [call.args[0] for call in self.adapter.client.command.await_args_list]
        self.assertEqual(["turn.started", "turn.delta", "turn.completed"], events)
        self.assertFalse(self.ledger().get("responses"))
        self.assertFalse(self.ledger().get("discussed"))

    def test_correcting_a_detail_without_the_hobby_name_removes_the_question(self):
        self.reply(self.guitar(), "换和弦有点难。")
        self.restart(NOW + timedelta(days=1))
        self.adapter.profile = {"memoryCorrections":[{"action":"delete","wrongClaim":"换和弦有点难"}]}
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_request_to_leave_out_the_previous_message_prevents_reuse(self):
        self.say("最近我调试时卡住了。")
        self.reply(None, "刚才那件事不要记，也别再提了。", stamp=NOW + timedelta(minutes=1))
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
