"""Personal conversation continuity, using synthetic letter pairs and a local clock."""
from datetime import timedelta
import json
import time
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import AsyncMock, patch

from hermes_mash.delivery import active_binding, directory
from hermes_mash.state import Fault
from test_personal_topics import NOW, ROLE, TopicContinuityFixture


class ContinuationTests(TopicContinuityFixture, TestCase):
    def setUp(self):
        super().setUp()
        self.n = 0

    def write(self, text, *, when=None, letter="letter", reply="收到。"):
        self.n += 1
        stamp = when or NOW + timedelta(minutes=self.n)
        self.at(stamp)
        with patch("hermes_mash.state.utcnow", return_value=stamp.isoformat()):
            self.state.record_turn({"roleId": ROLE, "letterId": letter}, f"turn{self.n}", text, reply, [])

    def tomorrow(self):
        return self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1))

    def test_multiple_short_progress_updates_then_resolution_cancel_the_question(self):
        self.write("最近我在练吉他，换和弦还是有点难。")
        self.write("还是有点卡。")
        self.write("又试了两次，还是没解决。")
        self.write("现在已经搞定了。")
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())

    def test_named_update_keeps_the_specific_detail_of_the_same_activity(self):
        self.write("最近我在练吉他，换和弦还有点难。")
        self.write("吉他还在练。")
        self.restart(NOW + timedelta(days=1))
        body = self.pulse()
        self.assertIn("换和弦", body["text"])
        self.assertNotIn("换和弦", str(self.adapter.topic_generator.generate.await_args))
        self.assertNotIn("换和弦", json.dumps(self.ledger(), ensure_ascii=False))

    def test_a_known_problem_waits_even_when_other_signals_would_offer_it_today(self):
        self.write("最近我在练吉他，换和弦还没学会。")
        self.adapter.profile = {"confirmedPreferences": [{"text": "喜欢吉他和摄影"}]}
        today = self.adapter.topic_candidates(ROLE, NOW + timedelta(hours=1))
        self.assertEqual(["摄影"], [item.label for item in today])
        self.assertEqual(["摄影"], [item.label for item in self.adapter.topic_candidates(
            ROLE, (NOW + timedelta(days=1)).replace(hour=0))])
        guitar = [item for item in self.tomorrow() if item.label == "吉他"]
        self.assertEqual(1, len(guitar))
        self.assertIn("换和弦", guitar[0].question)

    def test_a_related_reading_cannot_bypass_the_unfinished_work_window(self):
        self.clip()
        self.write("我最近调 Blender 转身动作时卡住了。")
        self.assertEqual([], self.adapter.topic_candidates(ROLE, NOW + timedelta(minutes=2)))
        self.assertEqual(["接着聊"], [t.source for t in self.tomorrow()])

    def test_two_details_in_one_subject_keep_only_the_open_issue(self):
        self.write("最近我在调角色的转身动作，还是有点生硬。")
        self.write("转身已经调好了，口型还没对上。")
        topics = self.tomorrow()
        self.assertEqual(["动画制作"], [t.label for t in topics])
        self.assertIn("口型", topics[0].question)
        self.assertNotIn("转身", topics[0].question)
        self.write("口型也解决了。")
        self.assertEqual([], self.tomorrow())

    def test_a_switch_after_a_short_status_leaves_other_topics_available(self):
        self.write("我最近在练吉他，换和弦还有点难。")
        self.write("还是有点卡。")
        self.write("这件事先不说了，换个话题吧。")
        self.write("我在学摄影。")
        self.assertEqual(["摄影"], [t.label for t in self.tomorrow()])

    def test_short_update_defers_the_next_check_in_until_a_new_date_and_twelve_hours(self):
        self.write("我最近在练吉他，换和弦还是有点难。", when=NOW.replace(hour=22, minute=30))
        self.write("还是没解决。", when=NOW.replace(hour=23, minute=40))
        early = (NOW + timedelta(days=1)).replace(hour=11, minute=20)
        self.assertEqual([], self.adapter.topic_candidates(ROLE, early))
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_unrelated_interruption_and_later_completion_do_not_close_the_old_subject(self):
        self.write("我最近在练吉他，换和弦还有点难。")
        self.write("我先去喝点水。")
        self.write("弄好了。")
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_a_single_short_reply_does_not_resolve_two_different_activities(self):
        self.write("最近我练吉他时卡住了。钢琴还没练会。")
        self.write("已经解决了。")
        self.assertEqual({"吉他", "钢琴"}, {t.label for t in self.tomorrow()})

    def test_a_bound_invitation_answer_can_also_close_after_two_more_short_updates(self):
        self.write("最近我开始练吉他了。")
        body = self.pulse()
        self.assertEqual("turn.completed", self.reply(body, "换和弦还是有点难。", stamp=NOW + timedelta(minutes=2)))
        self.write("还在练。", when=NOW + timedelta(minutes=3))
        self.write("已经练会了。", when=NOW + timedelta(minutes=4))
        self.assertEqual([], self.tomorrow())
        self.assertEqual([body["topicRefId"]], self.ledger()["discussed"])

    def test_a_clear_new_problem_can_reopen_a_finished_thread(self):
        self.write("我最近练吉他，换和弦有点难。")
        self.write("解决了。")
        self.assertEqual([], self.tomorrow())
        self.write("我最近又在练吉他，换和弦还是有点卡。")
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def hint(self, text="上次我们聊到哪了？", **fields):
        return self.adapter.stage_context({"roleId": ROLE, "letterId": "letter", "mainChannelId": "main",
                                           "text": text, **fields})

    def test_direct_request_uses_only_one_catalog_cue_from_this_letter(self):
        self.write("最近我在练吉他，换和弦还是有点难，fixture-private。", reply="fixture-answer")
        self.restart(NOW + timedelta(days=1))
        context = self.hint()
        for marker in ("吉他", "换和弦", "进行"):
            self.assertIn(marker, context)
        for marker in ("fixture", "turn1", "我在练", "有点难", "letter"):
            self.assertNotIn(marker, context)
        self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_direct_recap_knows_the_result_without_creating_a_followup(self):
        self.write("我最近在调角色的转身动作，还是有点生硬。")
        self.write("还没调好。")
        self.write("已经解决了。")
        hint = self.hint("刚才我们说到哪儿了？")
        self.assertIn("转身", hint)
        self.assertIn("完成", hint)
        self.assertEqual([], self.tomorrow())

    def test_neutral_discussion_does_not_invent_unfinished_work(self):
        self.write("今天聊了聊摄影。")
        hint = self.hint("接着上次的话题吧。")
        self.assertIn("摄影", hint)
        self.assertNotIn("进行", hint)
        self.assertNotIn("完成", hint)

    def test_when_the_user_names_a_previous_topic_do_not_mix_in_the_last_one(self):
        self.write("最近在练吉他，换和弦还是有点难。")
        self.write("我今天在调角色转身动作，还是有点生硬。")
        self.assertIn("转身", self.hint())
        earlier = self.hint("上次吉他聊到哪了？")
        self.assertIn("换和弦", earlier)
        self.assertNotIn("转身", earlier)
        self.assertFalse(self.hint("上次钢琴聊到哪了？"))
        self.assertFalse(self.hint("吉他和转身动作上次聊到哪了？"))

    def test_ambiguous_or_unrelated_latest_exchange_cannot_choose_a_subject_for_us(self):
        self.write("我在练吉他，也在练钢琴。")
        self.assertFalse(self.hint())
        self.write("我最近在练吉他，换和弦还是有点难。")
        self.write("我刚出门。")
        self.assertFalse(self.hint())
        self.assertIn("换和弦", self.hint("接着上次的吉他聊。"))

    def test_pure_recap_is_not_new_evidence_and_does_not_restart_the_timer(self):
        self.write("我最近在练吉他，换和弦还是有点难。")
        self.write("上次吉他聊到哪里了？", when=NOW + timedelta(days=1))
        items = self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1, minutes=1))
        self.assertEqual(["接着聊"], [t.source for t in items])
        self.assertIn("换和弦", items[0].question)
        self.write("现在已经练会了。", when=NOW + timedelta(days=1, minutes=2))
        self.assertEqual([], self.adapter.topic_candidates(ROLE, NOW + timedelta(days=2)))

    def test_recap_is_opt_in_text_only_and_does_not_guess_after_a_tear(self):
        self.write("我最近在练吉他，换和弦有点难。")
        for text in ("可以", "继续", "下次再聊", "帮我写个总结。", "朋友说上次聊到哪了？",
                     "请翻译「上次聊到哪了」。", "不要接着上次聊。", "刚才那件事别记，上次聊到哪了？"):
            with self.subTest(text=text):
                self.assertFalse(self.hint(text))
        for change in ({"topicRefId": "old"}, {"followupId": "id"}, {"followupTurn": True},
                       {"attachments": [{"kind": "file"}]}, {"roleId": "other"}, {"letterId": "other"},
                       {"mainChannelId": "other"}):
            self.assertFalse(self.hint(**change))
        self.assertTrue(self.hint())
        self.state.letter("letter.tear", {"roleId": ROLE, "letterId": "letter", "reason": "user_tear"})
        self.assertFalse(self.hint())
        with self.state.transaction(ROLE, "letters.json") as data:
            active = data["active"]
        self.assertFalse(self.hint(letterId=active))
        self.write("这封信写点新东西。", letter=active)
        self.assertFalse(self.hint("上次吉他聊到哪了？", letterId=active))

    def test_corrections_privacy_and_inactive_settings_suppress_the_hint(self):
        self.write("最近我在练吉他，换和弦还是有点难。")
        self.adapter.profile = {"memoryCorrections": [{"wrongClaim": "换和弦有点难"}]}
        self.assertFalse(self.hint())
        self.adapter.profile = {"proactivePreferences": {"mode": "off"}}
        self.assertFalse(self.hint())
        self.adapter.profile = {}
        self.assertTrue(self.hint())
        self.adapter.topic_generator = None
        self.assertFalse(self.hint())
        self.restart(NOW + timedelta(minutes=3))
        self.write("刚才那件事情不要记。")
        self.assertFalse(self.hint("上次吉他聊到哪了？"))
        self.write("最近在练钢琴，保密。")
        self.assertFalse(self.hint())

    def test_recaps_do_not_cross_an_opt_out_a_pause_or_a_new_date_cutoff(self):
        self.write("最近我在练吉他，换和弦还是有点难。")
        self.write("今天先别聊吉他。")
        self.assertFalse(self.hint("上次吉他聊到哪了？"))
        self.restart(NOW + timedelta(days=1))
        self.assertIn("换和弦", self.hint("上次吉他聊到哪了？"))
        self.write("以后别再问吉他了。", when=NOW + timedelta(days=1))
        self.assertFalse(self.hint("上次吉他聊到哪了？"))
        self.write("我最近在研究编程，调试时卡住了。", when=NOW + timedelta(days=1, hours=1))
        self.assertIn("调试", self.hint())
        self.restart(NOW + timedelta(days=8))
        self.assertFalse(self.hint())

    def test_a_named_withdrawal_stops_both_recaps_and_followups(self):
        self.write("我最近在练吉他，换和弦有点难。")
        self.write("我也在学摄影。")
        self.write("吉他这件事别记了。")
        self.assertFalse(self.hint("上次吉他聊到哪了？"))
        self.assertEqual(["摄影"], [t.label for t in self.tomorrow()])

    def test_an_unrelated_completion_is_not_a_short_reply(self):
        self.write("我最近在练吉他，换和弦有点难。")
        self.write("今天的作业已经完成了。")
        self.assertFalse(self.hint())
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_completion_of_a_different_catalog_detail_is_not_a_short_reply(self):
        self.write("我最近在练吉他，换和弦有点难。")
        self.write("口型调好了。")
        self.assertFalse(self.hint())
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_resolving_one_detail_in_a_later_message_keeps_the_other_open(self):
        self.write("我最近在调角色的转身动作，还是有点生硬。")
        self.write("口型还没对上。")
        self.write("转身已经调好了。")
        self.assertIn("口型", self.tomorrow()[0].question)
        self.write("现在口型也对上了。")
        self.assertEqual([], self.tomorrow())

    def test_withdrawing_a_short_detail_cannot_cause_an_old_problem_to_return(self):
        self.write("我最近在练吉他，换和弦有点难。")
        self.write("先别聊这个了。")
        self.assertEqual([], self.tomorrow())
        self.assertFalse(self.hint("上次吉他聊到哪了？"))

    def test_resumption_of_the_same_problem_after_a_bound_completion_is_allowed(self):
        self.write("最近我开始练吉他了。")
        body = self.pulse()
        self.reply(body, "换和弦已经练会了。", stamp=NOW + timedelta(minutes=2))
        self.write("练吉他的时候换和弦又卡住了。", when=NOW + timedelta(minutes=20))
        self.assertIn("进行", self.hint())
        self.assertEqual(["接着聊"], [t.source for t in self.tomorrow()])

    def test_a_forgotten_detail_is_not_recovered_from_an_older_preference(self):
        self.adapter.profile = {"confirmedPreferences": [{"text": "我喜欢吉他。"}]}
        self.write("吉他练习的事保密，别记了。")
        self.assertFalse(self.hint())
        self.assertEqual([], self.tomorrow())

    def test_ordinary_gateway_turn_keeps_original_input_binding_and_no_extra_requests(self):
        self.write("我最近在练吉他，换和弦还是有点难，fixture-private。", reply="fixture-answer")
        self.adapter.persona = {"roleId": ROLE, "actions": ["thinking", "nod"], "emotions": ["happy", "serious"]}
        self.adapter.client.command = AsyncMock()
        sent = []

        async def respond(**kwargs):
            sent.append(kwargs["body"])
            folder = directory(self.root, run["id"])
            self.assertEqual((ROLE, "letter"), active_binding(folder, run["id"]))
            if availability == "idle":
                self.assertEqual((ROLE, "letter", ["nod", "thinking"]),
                                 active_binding(folder, run["id"], expression=True))
            else:
                with self.assertRaises(Fault) as error:
                    active_binding(folder, run["id"], expression=True)
                self.assertEqual("STALE_TURN", error.exception.error["code"])
            yield "run.completed", {"output": "好的。", "session_id": kwargs["body"]["session_id"]}

        async def immediate(fn, *args):
            return fn(*args)

        self.adapter.gateway = SimpleNamespace(run=respond)
        for i, (text, availability) in enumerate((("上次聊天聊到哪了？", "idle"),
                                                   ("上次吉他聊到哪了？", "quiet"),
                                                   ("谢谢你。", "idle"))):
            moment = NOW + timedelta(minutes=i + 2)
            self.at(moment)
            run = {"id": "run_" + str(i + 1) * 32, "role": ROLE, "letter": "letter"}
            observation = {"schema": 1, "roleId": ROLE, "sampledAtMs": int(time.time() * 1000),
                           "activity": "idle", "reason": "rest", "posture": "standing",
                           "emotion": "happy", "availability": availability, "supportedActions": ["thinking", "nod"]}
            payload = dict(clientMessageId=f"m{i}", roleId=ROLE, letterId="letter", mainChannelId="main",
                           text=text, acceptDeliveries=True, stageObservation=observation)
            with patch("asyncio.to_thread", immediate), patch("hermes_mash.state.utcnow", return_value=moment.isoformat()):
                self.run_local(self.adapter.turn(run, payload, self.state.active(ROLE, "main", "letter")))
            self.assertEqual("turn.completed", self.adapter.client.command.await_args.args[0])
            self.assertEqual(i + 1, len(sent))
            self.assertEqual(text, sent[-1]["input"])
            self.assertEqual(sent[0]["session_id"], sent[-1]["session_id"])
            self.assertNotIn("conversation_history", sent[-1])
            hints = sent[-1]["instructions"]
            self.assertEqual(i < 2, "换和弦" in hints)
            self.assertFalse("fixture-" in hints)
            self.assertEqual(availability == "idle", "stage_express" in hints)
            # File delivery has its own valid run reference even during quiet.
            self.assertTrue("run=" + run["id"] in hints)
            self.assertEqual(availability == "idle", run["id"] in hints.split('"stageObservation":')[-1])
            self.assertFalse((directory(self.root, run["id"]) / "active").exists())
            self.assertFalse(any("run_" + str(j + 1) * 32 in hints for j in range(i)))
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())
        self.assertFalse(self.state.entries(ROLE))
        archive = self.state.active(ROLE, "main", "letter")
        self.assertNotIn("本轮接续请求", json.dumps(archive, ensure_ascii=False))

    def test_previous_file_or_brief_turn_is_never_used_as_an_ordinary_recap(self):
        self.write("我在学摄影。")
        self.write("最近我在练吉他，换和弦还有点难。")
        for offset in (-1, -2):
            with self.state.transaction(ROLE, "letters.json", write=True) as data:
                letter = data["letters"]["letter"]
                letter["turns"][offset]["attachments"] = [{"kind": "file"}]
            self.assertFalse(self.hint())
            with self.state.transaction(ROLE, "letters.json", write=True) as data:
                data["letters"]["letter"]["turns"][offset].pop("attachments")
        with self.state.transaction(ROLE, "letters.json", write=True) as data:
            data["letters"]["letter"]["briefTopicId"] = "brief"
        self.assertFalse(self.hint())

    def test_only_sixteen_recent_exchanges_can_support_a_named_recap(self):
        self.write("最近在练吉他，换和弦还是有点难。")
        for _ in range(15):
            self.write("今天出门了。")
        self.assertIn("换和弦", self.hint("上次吉他聊到哪了？"))
        self.write("收到。")
        self.assertFalse(self.hint("上次吉他聊到哪了？"))

    def test_a_failed_user_update_is_not_a_finished_exchange(self):
        self.write("最近在练吉他，换和弦有点难。")
        self.assertEqual("turn.failed", self.reply(None, "已经练会了。", stamp=NOW + timedelta(minutes=3),
                                                    outcome="run.failed"))
        self.assertIn("进行", self.hint())
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_a_detail_specific_question_can_recall_either_part_of_a_mixed_result(self):
        self.write("最近在用 Blender 调转身动作，还是有点卡。")
        self.write("转身已经调好了，口型还没对上。")
        finished = self.hint("上次转身聊到哪了？")
        pending = self.hint("上次口型聊到哪了？")
        self.assertIn("转身", finished)
        self.assertIn("完成", finished)
        self.assertNotIn("口型", finished)
        self.assertIn("口型", pending)
        self.assertIn("进行", pending)
        self.assertNotIn("转身", pending)
        self.assertFalse(self.hint("上次骨骼聊到哪了？"))

    def test_named_recap_after_another_subject_can_receive_a_short_result_in_the_same_letter(self):
        self.write("我最近在练吉他，换和弦还是有点难。")
        self.write("我在学摄影。")
        self.write("上次吉他聊到哪了？")
        self.write("现在已经练会了。")
        self.assertEqual(["摄影"], [t.label for t in self.tomorrow()])
        self.assertIn("完成", self.hint("上次吉他聊到哪了？"))

    def test_named_recap_in_a_new_letter_cannot_close_work_in_the_previous_letter(self):
        self.write("我最近在练吉他，换和弦还是有点难。")
        self.state.letter("letter.tear", {"roleId": ROLE, "letterId": "letter", "reason": "user_tear"})
        with self.state.transaction(ROLE, "letters.json") as data:
            active = data["active"]
        self.write("上次吉他聊到哪了？", letter=active)
        self.write("已经解决了。", letter=active)
        self.assertFalse(self.hint(letterId=active))
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_asking_for_a_recap_alone_never_creates_interest_in_a_reading(self):
        key = self.clip()
        self.write("上次 Blender 聊到哪了？")
        self.assertFalse(self.hint())
        self.assertEqual([], self.tomorrow())
        self.vote(key, "more")
        items = self.tomorrow()
        self.assertEqual([key], [t.entry_id for t in items])
        self.assertFalse(items[0].mentioned)

    def test_an_explicit_recap_updates_only_the_detail_the_user_pointed_to(self):
        self.write("最近我在调角色的转身动作，还是有点生硬。")
        self.write("口型还没对上。")
        self.write("上次口型聊到哪了？")
        self.write("已经调好了。")
        self.assertIn("转身", self.tomorrow()[0].question)
        self.assertIn("完成", self.hint("上次口型聊到哪了？"))

    def test_a_slow_practice_keeps_the_original_light_invitation_and_next_day_detail(self):
        self.write("最近我在练吉他，换和弦有点慢。")
        current = self.adapter.topic_candidates(ROLE, NOW + timedelta(minutes=5))
        self.assertEqual(["近期交流"], [t.source for t in current])
        self.assertIn("换和弦", self.tomorrow()[0].question)

    def test_explicit_request_requires_real_evidence_with_no_invented_subject(self):
        self.write("我最近在练吉他，换和弦还是有点难。")
        for text in ("我上次说到哪了？", "咱们刚才聊到哪儿了？", "玛修，我们之前讨论到哪一步了？"):
            self.assertIn("换和弦", self.hint(text))
        self.assertFalse(self.hint("上次围棋聊到哪了？"))
        self.assertFalse(self.hint("上次骨骼聊到哪了？"))

    def test_a_recap_never_reaches_behind_a_file_exchange_after_more_text(self):
        self.write("最近我在练吉他，换和弦还有点卡。")
        self.write("这份资料请看看。")
        with self.state.transaction(ROLE, "letters.json", write=True) as data:
            data["letters"]["letter"]["turns"][-2]["attachments"] = [{"kind": "file"}]
        self.write("我最近在学摄影。")
        self.assertIn("摄影", self.hint())
        self.assertFalse(self.hint("上次吉他聊到哪了？"))

    def test_a_recap_never_combines_an_unrelated_positive_or_negative_subject(self):
        self.write("我在练吉他，换和弦有点卡。")
        self.write("今天我在学摄影。")
        self.write("关于吉他那段别记了。摄影可以接着聊。")
        self.assertFalse(self.hint("上次吉他聊到哪了？"))
        self.assertIn("摄影", self.hint("上次摄影聊到哪了？"))

    def test_specific_question_after_separate_updates_still_has_the_right_result(self):
        self.write("我最近在调角色的转身动作，还是有点生硬。")
        self.write("口型还没对上。")
        self.write("转身已经调好了。")
        self.assertIn("完成", self.hint("上次转身聊到哪了？"))
        self.assertIn("进行", self.hint("上次口型聊到哪了？"))
        self.assertIn("口型", self.hint())
