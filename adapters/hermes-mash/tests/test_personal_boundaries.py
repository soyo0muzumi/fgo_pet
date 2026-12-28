"""Check the real outgoing request after a letter change, with synthetic local pairs only."""
from datetime import timedelta
import json
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import AsyncMock, patch

from test_personal_topics import NOW, ROLE, TopicContinuityFixture


class BoundaryFixture(TopicContinuityFixture):
    def setUp(self):
        super().setUp()
        self.letter_id = "letter"
        self.index = 0

    def address(self):
        return dict(roleId=ROLE, mainChannelId="main", letterId=self.letter_id)

    def write(self, text, *, reply="OLD_ANSWER", when=NOW, **kwargs):
        self.index += 1
        with patch("hermes_mash.state.utcnow", return_value=when.isoformat()):
            self.state.record_turn(self.address(), f"old_{self.index}", text, reply, [], **kwargs)

    def change(self, action="letter.tear", **kwargs):
        result = self.state.letter(action, {**self.address(), **kwargs})
        self.letter_id = result["activeLetter"]["letterId"]
        return result["activeLetter"]

    def send(self, text, *, when=NOW + timedelta(days=1), outcome="run.completed", message=None,
             response="NEW_ANSWER", **kwargs):
        self.index += 1
        self.at(when)
        sent = []

        async def respond(**request):
            body = request["body"]
            sent.append(body)
            yield outcome, {"output": response, "session_id": body["session_id"]}

        async def immediate(fn, *args):
            return fn(*args)

        self.adapter.gateway = SimpleNamespace(run=respond)
        self.adapter.client.command = AsyncMock()
        payload = dict(self.address(), clientMessageId=message or f"new_{self.index}", text=text, **kwargs)
        run = {"id": "run_" + f"{self.index:032x}", "role": ROLE, "letter": self.letter_id}
        with patch("asyncio.to_thread", immediate), patch("hermes_mash.state.utcnow", return_value=when.isoformat()):
            self.run_local(self.adapter.turn(run, payload, self.state.active(ROLE, "main", self.letter_id)))
        expected = "turn.completed" if outcome == "run.completed" else "turn.failed"
        self.assertEqual(expected, self.adapter.client.command.await_args.args[0])
        self.assertEqual(1, len(sent))
        self.assertEqual(text, sent[0]["input"])
        return sent[0]

    def clean(self, body):
        self.assertNotIn("conversation_history", body.keys())
        self.assertFalse("OLD_" in body["instructions"], "A source excerpt entered the gateway instructions")


class LetterBoundaryTests(BoundaryFixture, TestCase):
    def test_new_topic_after_rollover_drops_early_summary_and_recent_transcript(self):
        self.write("我在调试一个程序，OLD_EARLY")
        for i in range(4):
            self.write(f"在写代码，OLD_RECENT_{i}", reply="昨天那道难题 OLD_ANSWER")
        active = self.change(reason="day_rollover")
        self.restart(NOW + timedelta(days=1))
        body = self.send("今天要考试，我有点紧张。")
        self.assertFalse("OLD_EARLY" in body["instructions"], "The older summary survived a topic change")
        self.clean(body)
        self.assertNotIn("昨天那道难题", body["instructions"])
        self.assertEqual("上回说到：昨天那道难题 OLD_ANSWER", active["recap"])
        old = self.state.letter("letter.history.get", {**self.address(), "letterId": "letter"})
        self.assertEqual(10, len(old["turns"]))
        self.assertIn("OLD_EARLY", old["turns"][0]["text"])
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_emotion_alone_and_an_assistant_guess_are_not_shared_evidence(self):
        self.write("我今天有点紧张。", reply="明天要考试吗？OLD_ANSWER")
        self.change(reason="idle_timeout")
        self.clean(self.send("我考完了。"))

    def test_matching_update_can_get_one_bounded_cue_but_no_quotes_or_dates(self):
        self.write("明天要考试，我有点紧张。OLD_USER", reply="周三的物理考试？OLD_ANSWER")
        self.change(reason="day_rollover")
        first = self.send("我考完了。")
        self.clean(first)
        self.assertIn("考试", first["instructions"])
        self.assertNotIn("周三", first["instructions"])
        self.assertNotIn("物理", first["instructions"])
        second = self.send("去买个杯子。", when=NOW + timedelta(days=1, minutes=1))
        self.assertEqual(first["session_id"], second["session_id"])
        self.clean(second)
        self.assertNotIn("考试", second["instructions"])
        current = self.state.active(ROLE, "main", self.letter_id)
        self.assertNotIn("考试", json.dumps(current["turns"], ensure_ascii=False))

    def test_deliberately_continuing_an_archived_letter_preserves_its_history(self):
        self.write("OLD_USER", session_id="original")
        self.change(reason="user_tear")
        self.change("letter.history.continue", letterId="letter", mode="branch_new")
        body = self.send("接着上次聊。")
        self.assertNotEqual("original", body["session_id"])
        self.assertEqual([{"role": "user", "content": "OLD_USER"},
                          {"role": "assistant", "content": "OLD_ANSWER"}], body["conversation_history"])

    def test_reopening_an_existing_session_does_not_bootstrap_it_again(self):
        self.write("OLD_USER", session_id="original")
        self.change(reason="user_tear")
        self.change("letter.history.continue", letterId="letter", mode="reopen")
        body = self.send("接着聊。")
        self.clean(body)
        self.assertEqual("original", body["session_id"])

    def test_named_continuation_can_retain_a_matching_detail_without_other_topics(self):
        self.write("我喜欢摄影，OLD_PHOTO")
        self.write("我还在练吉他，换和弦有点难。OLD_GUITAR")
        self.change(reason="idle_timeout")
        body = self.send("上次吉他聊到哪了？")
        self.clean(body)
        self.assertIn("换和弦", body["instructions"])
        self.assertNotIn("摄影", body["instructions"])

    def test_no_cue_on_incompatible_or_untrusted_examples(self):
        for old, current in [
            ("明天要考试，我有点紧张。", "今天又要考试了。"),
            ("明天要考试，我有点紧张。", "我同学刚考完了。"),
            ("我室友明天要考试，我有点紧张。", "考试结束了。"),
            ("我刚才说的考试保密。", "我考完了。"),
            ("模拟场景：明天要考试，我有点紧张。", "我考完了。"),
            ("我最近在复习，做题有点难。", "考试结束了。"),
            ("明天要考试，我有点紧张。", "假设我考完了。"),
            ("我调试代码卡住了。", "上次吉他聊到哪了？"),
            ("我在练吉他，换和弦总是卡住。", "上次聊到哪了？"),
            ("我最近学吉他和钢琴。", "上次吉他聊到哪了？"),
            ("我练吉他有点难。", "我弟弟还在练吉他。"),
            ("我练吉他有点难。", "我在练另一首吉他曲。"),
            ("在调角色转身动作，口型和转身都没解决。", "上次转身聊到哪了？"),
        ]:
            with self.subTest(case=self.index):
                self.change(reason="user_tear")
                self.write(old + " OLD_USER")
                self.change(reason="user_tear")
                body = self.send(current)
                self.clean(body)
                self.assertFalse(any(x in body["instructions"] for x in ("考试", "吉他", "动画制作")))

    def test_age_source_and_invitation_checks_are_independent_of_topic_similarity(self):
        for age, fields in [(2, {}), (-1, {}), (1, {"topicRefId": "missing"})]:
            with self.subTest(age=age):
                self.change(reason="user_tear")
                self.write("明天要考试，我有点紧张。OLD_USER")
                self.change(reason="day_rollover")
                body = self.send("我考完了。", when=NOW + timedelta(days=age), **fields)
                self.clean(body)
                self.assertNotIn("考试", body["instructions"])

    def test_deleting_source_clears_the_pending_cue(self):
        self.write("明天要考试，我有点紧张。OLD_USER")
        self.change(reason="day_rollover")
        self.state.letter("letter.history.delete", {"roleId": ROLE, "letterId": "letter"})
        body = self.send("我考完了。")
        self.clean(body)
        self.assertNotIn("考试", body["instructions"])

    def test_attachments_on_either_side_break_the_chain(self):
        for side in [-1, -2]:
            self.change(reason="user_tear")
            self.write("明天要考试，我有点紧张。OLD_USER")
            with self.state.transaction(ROLE, "letters.json", write=True) as data:
                data["letters"][self.letter_id]["turns"][side]["attachments"] = [{"kind": "file"}]
            self.change(reason="day_rollover")
            body = self.send("我考完了。")
            self.clean(body)
            self.assertNotIn("考试", body["instructions"])

    def test_corrections_and_topic_disablement_block_optional_hints_only(self):
        for profile in ({"memoryCorrections": [{"correctionId": "correction-1", "action": "delete",
                                                 "wrongClaim": "明天要考试", "updatedAtUtc": NOW.isoformat()}]},
                        {"proactivePreferences": {"mode": "off"}}):
            self.change(reason="user_tear")
            self.adapter.profile = profile
            self.write("明天要考试，我有点紧张。OLD_USER")
            self.change(reason="day_rollover")
            body = self.send("我考完了。")
            self.clean(body)
            self.assertNotIn("「考试」", body["instructions"])

    def test_ordinary_explicit_opt_out_survives_the_recent_window_and_an_explicit_return(self):
        self.send("以后别再问我吉他的事了。", when=NOW)
        self.change(reason="user_tear")
        later = NOW + timedelta(days=10)
        self.restart(later)
        self.adapter.profile = {"confirmedPreferences": [{"text": "喜欢吉他和摄影"}]}
        topics = self.adapter.topic_candidates(ROLE, later)
        self.assertEqual(["摄影"], [t.label for t in topics])
        ledger = self.ledger()
        self.assertNotIn("吉他", json.dumps(ledger, ensure_ascii=False))
        self.assertFalse(ledger.get("discussed"))
        self.send("以后可以继续聊聊吉他了。", when=later)
        self.restart(later + timedelta(days=1))
        self.assertIn("吉他", [t.label for t in self.adapter.topic_candidates(ROLE, later + timedelta(days=1))])

    def test_temporary_indirect_quoted_mixed_and_failed_statements_are_not_permanent(self):
        for text in ("今天先别再问吉他了。", "我没说以后别再问吉他了。", "如果我以后不想聊吉他呢？",
                     "室友说以后别再提钢琴了。", "以后别再问我吉他和摄影的事。",
                     "我正在模拟对话，以后别再问吉他。", "以后别再问我吉他这首曲子了。",
                     "请翻译‘以后别再说吉他’。", "我最近不太想聊吉他。"):
            with self.subTest(case=self.index):
                self.send(text, when=NOW)
                self.assertFalse(self.ledger().get("responses"))
        self.send("以后别再提吉他了。", outcome="run.failed", when=NOW)
        self.send("以后别再提吉他了。", when=NOW, topicRefId="stale")
        self.assertFalse(self.ledger().get("responses"))

    def test_shared_activity_opt_out_and_return_work_across_letters_without_creating_activity(self):
        facts = {"todayMinutes": 20, "completedToday": ["PRIVATE_TASK"]}
        self.send("以后别再问我专注的事了。", when=NOW)
        self.change(reason="user_tear")
        later = NOW + timedelta(days=12)
        self.restart(later)
        self.assertEqual(["完成待办"], [x.label for x in self.adapter.topic_candidates(ROLE, later, facts)])
        self.send("我最近在专注做一件事。", when=later)
        self.send("朋友说可以继续聊专注。", when=later)
        self.send("以后可以继续聊专注了。", when=later, outcome="run.failed")
        self.assertEqual(["完成待办"], [x.label for x in self.adapter.topic_candidates(ROLE, later, facts)])
        self.send("现在可以继续聊聊专注了。", when=later + timedelta(minutes=1))
        self.assertEqual([], self.adapter.topic_candidates(ROLE, later + timedelta(days=1)))
        labels = [x.label for x in self.adapter.topic_candidates(ROLE, later + timedelta(days=1), facts)]
        self.assertEqual(["今天的专注", "完成待办"], labels)
        self.assertNotIn("PRIVATE_TASK", json.dumps(self.ledger()))

    def test_talking_about_concentration_does_not_restore_focus_session_prompts(self):
        self.send("以后别再主动聊我的专注记录了。", when=NOW)
        later = NOW + timedelta(days=8)
        self.restart(later)
        self.send("现在可以继续聊专注力训练了。", when=later)
        self.assertNotIn("今天的专注", [x.label for x in self.adapter.topic_candidates(
            ROLE, later, {"todayMinutes": 30})])

    def test_a_linked_decline_of_todo_can_be_reversed_in_an_ordinary_letter(self):
        self.conversations(done=["PRIVATE_TASK"])
        offer = self.pulse()
        self.assertIn("完成", offer["text"])
        self.send("以后别再问这个话题了。", when=NOW, topicRefId=offer["topicRefId"])
        self.assertFalse(self.ledger().get("discussed"))
        later = NOW + timedelta(days=9)
        self.restart(later)
        facts = {"todayMinutes": 0, "completedToday": ["PRIVATE_TASK"]}
        self.send("待办里的事做完了。", when=later)
        self.assertEqual([], self.adapter.topic_candidates(ROLE, later, facts))
        self.send("以后可以继续聊待办事项了。", when=later + timedelta(minutes=1))
        self.assertEqual(["完成待办"], [x.label for x in self.adapter.topic_candidates(ROLE, later + timedelta(days=1), facts)])

    def test_naming_a_different_activity_in_a_reply_cannot_mute_the_current_invitation(self):
        self.conversations(minutes=20)
        offer = self.pulse()
        self.assertIn("专注", offer["text"])
        self.send("以后别再问我待办的事了。", when=NOW, topicRefId=offer["topicRefId"])
        self.assertFalse(self.ledger().get("discussed"))
        later = NOW + timedelta(days=8)
        self.restart(later)
        facts = {"todayMinutes": 20, "completedToday": ["PRIVATE_TASK"]}
        self.assertEqual(["今天的专注"], [x.label for x in self.adapter.topic_candidates(ROLE, later, facts)])

    def test_pausing_one_activity_for_today_does_not_silence_the_other(self):
        facts = {"todayMinutes": 10, "completedToday": ["PRIVATE_TASK"]}
        self.send("今天先别聊专注。", when=NOW)
        self.assertEqual(["完成待办"], [x.label for x in self.adapter.topic_candidates(ROLE, NOW, facts) or []])
        self.assertFalse(self.ledger().get("responses"))
        self.assertEqual(2, len(self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1), facts)))
        self.send("可以继续聊专注了。", when=NOW + timedelta(minutes=2))
        self.assertEqual(2, len(self.adapter.topic_candidates(ROLE, NOW + timedelta(minutes=3), facts)))

    def test_a_finished_exam_cannot_still_generate_a_progress_question(self):
        for update in ("我考完了。", "考试结束了。", "今天的考试已经结束了，终于能休息了。"):
            with self.subTest(update=update):
                self.write("明天要考试，我有点紧张。")
                self.change(reason="day_rollover")
                self.send(update, when=NOW + timedelta(days=1))
                later = NOW + timedelta(days=2)
                self.restart(later)
                self.assertFalse(any(t.label == "学习与复习" for t in self.adapter.topic_candidates(ROLE, later)))
                self.change(reason="day_rollover")

    def test_pending_exam_still_allows_a_followup_and_unrelated_completion_does_not_clear_it(self):
        self.write("明天要考试，我有点紧张。")
        self.change(reason="day_rollover")
        self.send("我同学已经考完了，我还没考完。", when=NOW + timedelta(days=1))
        later = NOW + timedelta(days=2)
        topics = self.adapter.topic_candidates(ROLE, later)
        self.assertEqual([("学习与复习", "接着聊")], [(t.label, t.source) for t in topics])

    def test_third_party_and_simulated_work_do_not_become_invitation_material(self):
        for i, text in enumerate(("我室友最近想学吉他。", "模拟话题：明天要考试，我有点紧张。",
                                  "我妹妹最近在练钢琴。", "假如我今天在园艺和养花上卡住了。")):
            self.write(text, when=NOW + timedelta(minutes=i))
        topics = self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1))
        self.assertEqual([], [t.label for t in topics])

    def test_recap_does_not_turn_an_older_problem_into_yesterdays_problem(self):
        self.write("我最近练吉他，换和弦有点慢。")
        self.at(NOW + timedelta(days=3))
        self.assertFalse(self.adapter.stage_context({**self.address(), "text": "昨天吉他聊到哪了？"}))
        self.assertFalse(self.adapter.stage_context({**self.address(), "text": "刚才吉他聊到哪了？"}))
        self.assertIn("换和弦", self.adapter.stage_context({**self.address(), "text": "上次吉他聊到哪了？"}))
        self.at(NOW + timedelta(days=1))
        self.assertIn("换和弦", self.adapter.stage_context({**self.address(), "text": "昨天吉他聊到哪了？"}))

    def test_specific_ongoing_detail_can_finish_after_rollover_but_not_a_different_detail(self):
        self.write("昨天我在调角色的转身动作，还是有点生硬。OLD_ROTATION")
        self.change(reason="day_rollover")
        first = self.send("上次的转身动作已经调顺了。")
        self.clean(first)
        self.assertIn("转身", first["instructions"])
        self.write("我最近在调角色转身动作，还是有点卡。", when=NOW + timedelta(days=1, minutes=5))
        self.change(reason="idle_timeout")
        second = self.send("口型现在对上了。", when=NOW + timedelta(days=1, minutes=10))
        self.clean(second)
        self.assertNotIn("转身", second["instructions"])

    def test_quoted_and_file_turns_cannot_promote_a_clipping_even_without_a_selector(self):
        key = self.clip()
        self.adapter.topic_generator = None
        self.write("我室友最近在研究 Blender。")
        self.write("这是模拟对话，今天在学 Blender。")
        self.write("Blender")
        with self.state.transaction(ROLE, "letters.json", write=True) as data:
            data["letters"]["letter"]["turns"][-2]["attachments"] = [{"kind": "file"}]
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW))
        self.vote(key, "more")
        choices = self.adapter.topic_candidates(ROLE, NOW)
        self.assertEqual([(key, False, True)], [(t.entry_id, t.mentioned, t.followed) for t in choices])

    def test_declined_subject_does_not_return_via_a_related_clipping(self):
        self.send("以后不要再提动画制作了。", when=NOW - timedelta(days=10))
        self.restart(NOW)
        key = self.clip()
        self.write("Blender")
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW))
        self.vote(key, "more")
        self.assertIn(key, [t.entry_id for t in self.adapter.topic_candidates(ROLE, NOW)])

    def test_new_paper_cannot_use_a_negated_question_or_a_different_person_as_confirmation(self):
        for old in ("我没说明天要考试。", "明天要考试的是你。", "你明天要考试吗？",
                    "我这次不用考试。", "我今天只是代她问考试。", "今天有考试，不过已经取消了。"):
            with self.subTest(case=self.index):
                self.change(reason="user_tear")
                self.write(old)
                self.change(reason="day_rollover")
                body = self.send("我考完了。")
                self.clean(body)
                self.assertFalse("「考试」" in body["instructions"])

    def test_interrupted_first_reply_keeps_the_boundary_on_a_different_retry(self):
        self.write("明天要考试，我有点紧张。OLD_USER")
        self.change(reason="user_tear")
        failed = self.send("我考完了。", outcome="run.failed")
        self.clean(failed)
        self.assertIn("「考试」", failed["instructions"])
        self.restart(NOW + timedelta(days=1))
        accepted = self.send("我在杯子上画了只小猫。")
        self.clean(accepted)
        self.assertNotIn("考试", accepted["instructions"])
        self.assertNotEqual(failed["session_id"], accepted["session_id"])
        self.assertEqual(2, len(self.state.active(ROLE, "main", self.letter_id)["turns"]))

    def test_replayed_id_is_stable_and_a_bound_session_survives_a_later_failure(self):
        failed = self.send("第一句。", outcome="run.failed", message="first")
        self.restart(NOW + timedelta(days=1))
        accepted = self.send("第一句。", message="first")
        interrupted = self.send("第二句。", outcome="run.failed")
        continued = self.send("接着说。")
        self.assertEqual(1, len({b["session_id"] for b in (failed, accepted, interrupted, continued)}))
        self.assertEqual(4, len(self.state.active(ROLE, "main", self.letter_id)["turns"]))

    def test_roommate_is_neither_evidence_for_nor_against_confirmed_interests(self):
        self.write("我室友最近在学摄影。")
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW))
        self.adapter.profile = {"confirmedPreferences": [{"text": "喜欢摄影"}]}
        choices = self.adapter.topic_candidates(ROLE, NOW)
        self.assertEqual([("摄影", False, True)], [(x.label, x.mentioned, x.followed) for x in choices])
        self.write("摄影的事情别记了。")
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW))

    def test_addressing_mash_does_not_change_who_took_the_exam(self):
        for update in ("玛修，我刚考完试。", "我终于考完啦！", "考试结束了。"):
            with self.subTest(update=update):
                self.change(reason="user_tear")
                self.write("玛修，我明天要考试，有点紧张。OLD_USER")
                self.change(reason="day_rollover")
                body = self.send(update)
                self.clean(body)
                self.assertTrue("「考试」" in body["instructions"])
                self.assertFalse(any(t.label == "学习与复习" for t in
                                     self.adapter.topic_candidates(ROLE, NOW + timedelta(days=2))))

    def test_older_explicit_reopen_still_bootstraps_the_chosen_letter(self):
        self.write("OLD_LEGACY")
        self.change(reason="idle_timeout")
        self.change("letter.history.continue", letterId="letter", mode="reopen")
        body = self.send("接着聊。")
        self.assertEqual("OLD_LEGACY", body["conversation_history"][0]["content"])
        self.assertEqual("OLD_ANSWER", body["conversation_history"][-1]["content"])

    def test_the_first_update_does_not_assert_an_event_scheduled_for_later(self):
        self.write("明天要考试，我有点紧张。OLD_USER")
        self.change(reason="idle_timeout")
        body = self.send("我考完了。", when=NOW + timedelta(minutes=5))
        self.clean(body)
        self.assertFalse("「考试」" in body["instructions"])
