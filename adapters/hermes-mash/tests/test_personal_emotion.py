"""Exercise conversational tone through ordinary, synthetic personal letter turns."""
import asyncio
from datetime import timedelta
import json
import time
from types import SimpleNamespace
from unittest import TestCase
from unittest.mock import AsyncMock, patch

from hermes_mash.delivery import active_binding, directory
from hermes_mash.emotion import response_tone
from hermes_mash.mcp_server import express_turn
from hermes_mash.state import Fault
from test_personal_topics import NOW, ROLE, PersonalTopicFixture
from test_stage_turn_plugin import plugin


def choices(instructions):
    return [json.loads(line)["calls"][0]["arguments"] for line in instructions.splitlines()
            if line.startswith('{"calls":')]


class ResponseToneTests(TestCase):
    def test_strong_signals_need_no_history_and_do_not_copy_the_text(self):
        for cue, text in (("care", "今天我工作有点不顺，心里很难受。"), ("care", "我感觉好累啊。"),
                          ("care", "明天要考试了，有点紧张。"), ("care", "我有点不开心。"),
                          ("hope", "终于要出发啦！我好期待。"), ("hope", "我一直盼着这一天。"),
                          ("light", "我今天真的挺开心的！"), ("light", "今天很轻松，哈哈。")):
            with self.subTest(signal=text):
                tone = response_tone(text, None, NOW)
                self.assertEqual(cue, tone and tone.kind)
                self.assertTrue(text not in repr(tone) and text not in tone.note)

    def test_no_new_mood_from_uncertain_indirect_or_negated_messages(self):
        for text in ("朋友最近很紧张", "同学说她很期待", "他今天很开心", "听说今天很开心",
                     "妈妈今天很开心。", "小王真的很紧张。", "希望你也能开心。", "你很期待吗",
                     "“我很难过”这句话是什么意思", "请翻译我很紧张", "假如我很开心呢", "我开玩笑说我好难过",
                     "不要记住我今天很难过", "这是隐私，我有点担心", "我担心，今天别打扰我。",
                     "我根本不担心", "我已经没有那么紧张", "这并不值得期待", "其实不是不开心",
                     "我想知道什么是紧张", "如何让人开心", "我很开心，帮我写份清单", "晚安，今天很开心。",
                     "这段代码到底哪里不对？", "开心.exe", "紧张感是这部电影的特色。",
                     "我很期待 https://example.org", "我很难过 " + "长" * 195 + " 是一句台词"):
            with self.subTest(sample=text[:18]):
                self.assertIsNone(response_tone(text, None, NOW))

    def test_short_replies_are_compatible_with_their_subject_and_stance(self):
        for start, follow, expected in (
                ("我明天要考试，有些紧张。", "嗯，我想再试试。", "care"),
                ("今天真的好累。", "还没缓过来呢。", "care"),
                ("我有点担心。", "还是没解决。", "care"),
                ("我担心明天的考试。", "考试还是没准备好。", "care"),
                ("我很期待明天的旅行。", "我还在等消息呢。", "hope"),
                ("我好期待。", "希望如此。", "hope"),
                ("我好期待。", "还差最后一点。", "hope"),
                ("今天真开心。", "哈哈哈，确实。", "light"),
                ("我很开心。", "是呀，想想都好笑。", "light"),
                ("今天很开心。", "还是没解决。", None),
                ("今天好累。", "哈哈，笑死我了。", "light"),
                ("期待下周的旅行。", "明天的考试。", None),
                ("明天考试我很紧张。", "相机的问题解决了。", None),
                ("帮我写份清单", "嗯。", None)):
            with self.subTest(follow=follow):
                tone = response_tone(follow, response_tone(start, None, NOW), NOW)
                self.assertEqual(expected, tone and tone.kind)

    def test_resolving_one_of_two_problems_must_not_claim_both_are_over(self):
        prior = response_tone("我有点担心。", None, NOW)
        for update in ("还没完全解决。", "我还没有解决。", "解决了一半，另外一半还没解决。",
                       "以为已经搞定了，结果还是不行。", "还没好呢。", "未解决。"):
            with self.subTest(update=update):
                tone = response_tone(update, prior, NOW)
                self.assertEqual("care", tone and tone.kind)
        for update in ("问题解决了。", "终于好了！", "现在好多了。", "已经没事啦。", "我不紧张了。",
                       "都搞定了。", "现在可以放心了。", "总算松了一口气。"):
            with self.subTest(update=update):
                tone = response_tone(update, prior, NOW)
                self.assertEqual("settled", tone and tone.kind)
        for update in ("问题解决了吗？", "这次能解决吗", "希望早点解决。", "要是已经解决了就好了。",
                       "如果解决了，我就通知你。", "我的意思不是解决了。"):
            with self.subTest(update=update):
                self.assertIsNone(response_tone(update, prior, NOW))

    def test_deadline_uses_initial_time_and_never_crosses_midnight_or_a_clock_reversal(self):
        for minutes in (-1, 0, 14, 15, 60):
            with self.subTest(minutes=minutes):
                first = response_tone("我今天有些担心。", None, NOW)
                last = response_tone("还是有点卡。", first, NOW + timedelta(minutes=minutes))
                self.assertEqual(0 <= minutes < 15, bool(last))
        first = response_tone("我很期待明天。", None, NOW.replace(hour=23, minute=58))
        self.assertIsNone(response_tone("嗯。", first, first.started + timedelta(minutes=3)))
        first = response_tone("我好期待。", None, NOW)
        second = response_tone("还在等。", first, NOW + timedelta(minutes=14))
        self.assertTrue(second)
        self.assertIsNone(response_tone("嗯。", second, NOW + timedelta(minutes=16)))

    def test_a_new_clear_signal_has_priority_over_a_previous_resolution(self):
        first = response_tone("我有点担心。", None, NOW)
        for line, kind in (("终于解决了，现在特别开心！", "light"), ("不紧张了，反而很期待。", "hope"),
                           ("有点高兴，但还是担心。", "care"), ("我很期待，可也很不安。", "care")):
            with self.subTest(update=line):
                tone = response_tone(line, first, NOW)
                self.assertEqual(kind, tone and tone.kind)

    def test_a_result_requires_a_finished_claim_and_can_be_superseded_by_a_later_signal(self):
        first = response_tone("明天要考试，我有点担心。", None, NOW)
        for update, expected in (("考试通过了，我好开心！", "light"), ("终于解决了我好开心啊！", "light"),
                                 ("现在已经不怎么紧张了。", "settled"), ("刚才是我说错了，其实不紧张。", None),
                                 ("考试通过了没", None), ("我担心考试没通过。", "care"),
                                 ("其实我没有那么开心。", None), ("我不是想安静，我还是有点紧张。", "care"),
                                 ("考试结束了，但是我更担心了。", "care"),
                                 ("刚刚只解决了一部分。", "care"), ("现在还没解决，别催我。", None),
                                 ("还是别记住这件事了。", None)):
            with self.subTest(update=update):
                tone = response_tone(update, first, NOW)
                self.assertEqual(expected, tone and tone.kind)

    def test_nouns_instructions_and_observed_dialogue_are_not_moods(self):
        for text in ("我不安装那个软件。", "我不安排这个周末的行程。", "我觉得这个地方很不安全。",
                     "我很难过这一关。", "我看到小明很高兴。", "我想让小猫开心。", "我写的台词是我好累。",
                     "我在测试一个叫开心的函数。", "我真希望大家都能开心。", "请解释'我很紧张'这句话。",
                     "这次项目叫‘好开心’", "我想知道为什么会紧张", "我不想聊，我好累。"):
            with self.subTest(example=text):
                self.assertIsNone(response_tone(text, None, NOW))


class PersonalEmotionTests(PersonalTopicFixture, TestCase):
    def setUp(self):
        super().setUp()
        self.adapter.persona = {"roleId": ROLE, "actions": ["thinking", "nod"],
                                "emotions": ["serious", "happy", "shy", "surprised", "sleepy"]}
        self.adapter.client.command = AsyncMock()
        self.calls = []
        self.sequence = 0

    def send(self, text, *, stamp=None, view=None, outcome="run.completed", response="收到。",
             extra=None, on_request=None, lose_ack=False):
        self.sequence += 1
        now = stamp or NOW + timedelta(minutes=self.sequence)
        self.at(now)
        self.rid = f"run_{self.sequence:032x}"
        run = dict(id=self.rid, role=ROLE, letter="letter")
        observation = dict(schema=1, roleId=ROLE, sampledAtMs=int(time.time() * 1000),
                           activity="idle", reason="rest", posture="standing", emotion="neutral",
                           availability="idle", supportedActions=["thinking", "nod"])
        observation.update(view or {})
        payload = dict(clientMessageId=f"message{self.sequence}", roleId=ROLE, letterId="letter",
                       mainChannelId="main", text=text, acceptDeliveries=True, stageObservation=observation)
        payload.update(extra or {})
        run["letter"] = payload["letterId"]
        folder = directory(self.root, self.rid)

        async def gateway(**kwargs):
            body = kwargs["body"]
            self.calls.append(body)
            if payload["acceptDeliveries"]:
                self.assertEqual((ROLE, run["letter"]), active_binding(folder, self.rid))
            if on_request:
                await on_request(body)
            yield outcome, {"output": response, "session_id": body["session_id"]}

        async def immediate(fn, *args):
            return fn(*args)

        self.adapter.gateway = SimpleNamespace(run=gateway)
        letter = self.state.active(ROLE, "main", run["letter"])
        if lose_ack:
            self.adapter.client.command.side_effect = [None, None, Fault("STAGE_OFFLINE"), None]
        with patch("asyncio.to_thread", immediate), patch("hermes_mash.state.utcnow", return_value=now.isoformat()):
            self.run_local(self.adapter.turn(run, payload, letter))
        self.adapter.client.command.side_effect = None
        self.assertFalse((folder / "active").exists())
        self.assertEqual(self.sequence, len(self.calls))
        self.assertEqual("turn.completed" if outcome == "run.completed" and not lose_ack else "turn.failed",
                         self.adapter.client.command.await_args.args[0])
        return self.calls[-1]["instructions"]

    def test_concern_softens_over_two_turns_without_a_second_nod(self):
        self.send("明天的考试让我有点紧张。")
        middle = self.send("我又试了一遍，还是有点卡。")
        self.assertTrue("延续关心" in middle)
        self.assertEqual([{"run": self.rid, "emotion": "serious"}], choices(middle))
        self.assertTrue('{"stage_express":' in middle)
        last = self.send("我再试试看。")
        self.assertTrue("延续关心" in last and "放轻" in last)
        self.assertFalse(choices(last))
        self.assertFalse('{"stage_express":' in last)
        self.assertFalse("延续关心" in self.send("又试了一遍。"))

    def test_anticipation_settles_when_the_uncertainty_ends(self):
        self.send("我好期待明天的旅行！")
        middle = self.send("就快到了。")
        self.assertTrue("延续期待" in middle)
        self.assertEqual([{"run": self.rid, "emotion": "happy"}], choices(middle))
        end = self.send("已经结束了。")
        self.assertTrue("恢复平静" in end)
        self.assertFalse(choices(end))
        self.assertFalse("延续期待" in self.send("嗯嗯。"))

    def test_a_relaxed_exchange_stays_light_and_need_not_restart_a_smile(self):
        self.send("今天真开心，终于能放松一下啦。")
        second = self.send("哈哈，就是这样。", view={"emotion": "happy"})
        self.assertTrue("延续轻松" in second)
        self.assertFalse(choices(second))
        self.assertFalse('{"stage_express":' in second)

    def test_completion_and_explicit_change_win_over_old_tone(self):
        self.send("今天我有些担心。")
        self.assertTrue("延续关心" in self.send("还没解决。"))
        settled = self.send("已经解决了，不用担心了。")
        self.assertTrue("恢复平静" in settled)
        self.assertFalse(choices(settled))
        self.assertFalse("延续关心" in self.send("嗯。"))
        self.send("我很期待周末。")
        self.send("可我现在心里有点难过。")
        self.assertTrue("延续关心" in self.send("还是那件事。"))

    def test_quiet_or_soft_followup_cannot_reuse_a_voice_even_if_the_run_is_current(self):
        view = {"dialogueVoices": ["D02", "D04"]}

        async def silent(body):
            self.assertNotIn("voice_id", body["instructions"])
            with self.assertRaises(Fault):
                active_binding(directory(self.root, self.rid), self.rid, expression=True, voice_id="D02")

        async def ready(body):
            self.assertIn('"voice_id":"D04"', body["instructions"])
            for clip in view["dialogueVoices"]:
                self.assertEqual(ROLE, active_binding(directory(self.root, self.rid), self.rid,
                                                    expression=True, voice_id=clip)[0])

        self.send("我很期待一起看海！", view=view, on_request=ready)
        self.send("就快到了。", view=view, on_request=silent)
        self.send("我正在开会。", view=view, on_request=silent)
        self.send("我很开心！", view={**view, "emotion": "happy"}, on_request=silent)

    def test_followup_runs_against_current_lease_and_never_claims_the_old_frame(self):
        self.state.save_persona(ROLE, self.adapter.persona)
        self.send("明天我要登台，好紧张。")
        first = self.rid
        client = self.adapter.client
        client.request.return_value = {"accepted": True, "outcome": "rendered", "face": True, "symbol": False}

        async def choose(body):
            (args,) = choices(body["instructions"])
            self.assertEqual({"run": self.rid, "emotion": "serious"}, args)
            with self.assertRaises(Fault):
                await express_turn(self.root, client, self.state, first, None, "serious")
            receipt = await express_turn(self.root, client, self.state, args["run"], None, args["emotion"])
            self.assertEqual({"accepted": True, "outcome": "rendered", "face": True, "symbol": False}, receipt)

        self.send("嗯，我想再试试。", on_request=choose)
        client.request.assert_awaited_once()
        method, path, body = client.request.await_args.args
        self.assertEqual(("POST", "/v1/stage/perform"), (method, path))
        self.assertEqual((ROLE, "letter", self.rid, "serious"),
                         (body["roleId"], body["expressionLetter"], body["expressionRun"], body["emotion"]))
        self.assertNotIn("actionId", body)
        self.assertNotIn("tone", body)

    def test_fade_omits_the_plugin_reminder_and_keeps_delivery(self):
        for i, text in enumerate(("我很期待。", "还在等。", "嗯。")):
            system = self.send(text)
            session = self.calls[-1]["session_id"]
            messages = [{"role": "system", "content": system}, {"role": "user", "content": text}]
            result = plugin.augment({"messages": messages}, session_id=session, platform="api_server")
            self.assertEqual(i < 2, result is not None)
            if result:
                self.assertIn(self.rid, result["request"]["messages"][-1]["content"])
            self.assertTrue("run=" + self.rid in system)
            self.assertEqual(text, messages[-1]["content"])

    def test_no_repeat_when_already_selected_or_unavailable(self):
        for state, catalog in (("serious", ["serious"]), ("neutral", ["happy"]), ("neutral", []),
                               ("unknown", ["serious"])):
            with self.subTest(state=state, catalog=catalog):
                self.send("换个话题。")
                self.adapter.persona["emotions"] = catalog
                self.send("我心里有点担心。")
                hints = self.send("还没解决。", view={"emotion": state})
                self.assertTrue("延续关心" in hints)
                self.assertFalse(choices(hints))
                self.assertFalse('{"stage_express":' in hints)

    def test_pure_acknowledgment_carries_tone_only(self):
        self.send("今天我很开心。")
        for text in ("嗯。", "谢谢你。"):
            hints = self.send(text)
            self.assertTrue("延续轻松" in hints)
            self.assertFalse(choices(hints))

    def test_no_stale_emotion_after_an_interruption_or_invitation(self):
        for view in ({"availability": "quiet"}, {"availability": "focus"}, {"availability": "reduced"},
                     {"availability": "busy"}, {"activity": "dragged", "reason": "interaction"},
                     {"activity": "receiving", "reason": "attachment"}, {"sampledAtMs": 0},
                     {"activity": "waiting", "reason": "rest"}, {"activity": "holding_letter"},
                     {"roleId": "other"}, {"invitationSelected": True}):
            with self.subTest(view=view):
                self.send("这次我有些紧张。")
                hints = self.send("我还是紧张。", view=view)
                self.assertFalse("本轮语气参考" in hints)
                if "invitationSelected" not in view:
                    self.assertFalse(choices(hints))
                self.assertFalse("本轮语气参考" in self.send("我再试试。"))

    def test_only_ordinary_text_can_start_or_bridge_a_thread(self):
        for extra in ({"topicRefId": "topic"}, {"acceptDeliveries": False}, {"stageObservation": None},
                      {"attachments": [{"kind": "window", "textExcerpt": "synthetic"}]},
                      {"followupId": "synthetic", "followupTurn": "synthetic"}):
            with self.subTest(fields=list(extra)):
                self.send("我很期待明天。")
                with patch.object(self.adapter, "prepare_input", return_value="synthetic"):
                    self.assertFalse("本轮语气参考" in self.send("我好期待。", extra=extra))
                self.assertFalse("本轮语气参考" in self.send("还在等呢。"))

    def test_a_gateway_failure_or_lost_stage_ack_cannot_advance_a_fresh_tone(self):
        self.send("有些担心。", lose_ack=True)
        self.assertEqual(2, len(self.state.active(ROLE, "main", "letter")["turns"]))
        self.assertFalse("本轮语气参考" in self.send("还没解决。"))
        for outcome in ("run.failed", "run.interrupted", "run.cancelled"):
            self.send("我很期待。", outcome=outcome)
            self.assertFalse("本轮语气参考" in self.send("还在等呢。"))
        self.send("我好紧张。")
        self.send("还没解决。", outcome="run.failed")
        self.assertFalse("本轮语气参考" in self.send("再试试看。"))

    def test_previous_attachments_or_a_different_successful_pair_cannot_be_skipped(self):
        for index in (-1, -2, None):
            self.send("我有点担心。")
            if index is not None:
                with self.state.transaction(ROLE, "letters.json", write=True) as data:
                    data["letters"]["letter"]["turns"][index]["attachments"] = [{"kind": "polaroid"}]
            else:
                self.say("另一轮独立的交流。")
            self.assertFalse("本轮语气参考" in self.send("还没解决。"))

    def test_reconnect_new_letter_and_restart_are_independent(self):
        self.send("我很期待。")
        self.adapter.client = SimpleNamespace(command=AsyncMock(), request=AsyncMock())
        self.assertFalse("本轮语气参考" in self.send("还在等呢。"))
        self.send("我很期待。")
        replacement = type(self.adapter)(None, self.root, self.state, None, self.adapter.config, None)
        replacement.role, replacement.client = ROLE, self.adapter.client
        replacement.persona = self.adapter.persona
        self.adapter = replacement
        self.assertFalse("本轮语气参考" in self.send("还在等呢。"))
        self.send("我很期待。")
        result = self.state.letter("letter.tear", dict(roleId=ROLE, mainChannelId="main", letterId="letter"))
        other = result["activeLetter"]["letterId"]
        self.assertFalse("本轮语气参考" in self.send("还在等呢。", extra={"letterId": other}))

    def test_an_intervening_question_switch_or_withdrawal_ends_the_thread(self):
        for text in ("我现在想安静一下。", "别再聊这个了。", "刚才的事请忘掉。", "先换个话题吧。",
                     "我在学摄影。", "上次我们聊到哪了？", "帮我算一下三乘三。", "我不担心。",
                     "前面那句是台词。", "朋友最近也很紧张。", "我其实想说的是另一件事。"):
            with self.subTest(interruption=text):
                self.send("我有点担心明天的考试。")
                self.assertFalse("本轮语气参考" in self.send(text))
                self.assertFalse("本轮语气参考" in self.send("还是没解决。"))

    def test_hints_are_not_history_new_requests_or_a_new_preference(self):
        self.conversations()
        self.send("我明天要考试，有点紧张，fixture-private。", response="fixture-answer")
        old_run = self.rid
        second = self.send("我再试试。")
        self.assertTrue("延续关心" in second)
        self.assertFalse(any(t in second for t in ("fixture-", old_run, "考试")))
        self.assertEqual("我再试试。", self.calls[1]["input"])
        self.assertEqual(self.calls[0]["session_id"], self.calls[1]["session_id"])
        self.assertEqual({"input", "instructions", "session_id"}, set(self.calls[-1]))
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())
        self.assertFalse(self.state.entries(ROLE))
        self.assertFalse(self.adapter.profile)
        history = self.state.active(ROLE, "main", "letter")
        self.assertEqual(4, len(history["turns"]))
        self.assertFalse("本轮语气参考" in json.dumps(history, ensure_ascii=False))

    def test_new_authoritative_context_invalidates_a_pending_or_held_mood(self):
        profile = {"schemaVersion": "1.0", "roleId": ROLE, "revision": 1,
                   "memoryCorrections": [{"correctionId": "fixture", "wrongClaim": "考试"}]}
        self.send("明天要考试，我有点担心。")
        self.run_local(self.adapter.dispatch("profile.sync", profile, "sync"))
        self.assertFalse("本轮语气参考" in self.send("还没解决。"))

        async def change_profile(_):
            await self.adapter.dispatch("profile.sync", {**profile, "revision": 2}, "sync2")

        self.send("我有点紧张。", on_request=change_profile)
        self.assertFalse("本轮语气参考" in self.send("还是有点卡。"))

    def test_unchanged_short_responses_cannot_restart_the_deadline(self):
        self.send("今天我有点担心。", stamp=NOW)
        second = self.send("还是有点卡。", stamp=NOW + timedelta(minutes=14))
        self.assertTrue("延续关心" in second)
        self.assertFalse("本轮语气参考" in self.send("嗯。", stamp=NOW + timedelta(minutes=15)))

    def test_fading_never_overrules_an_explicit_gesture_or_quiet_request(self):
        self.send("今天我很开心。")
        next_turn = self.send("我很开心，向我挥挥手吧。")
        self.assertFalse("延续轻松" in next_turn)
        self.assertTrue('{"stage_express":' in next_turn)
        self.send("我很期待。")
        quiet = self.send("现在让我静静，先别来打扰。")
        self.assertFalse("延续期待" in quiet)
        self.assertFalse('{"stage_express":' in quiet)
        self.assertFalse(choices(quiet))
        self.assertTrue("run=" + self.rid in quiet)
        self.assertFalse("本轮语气参考" in self.send("就快到了。"))

    def test_repeated_explicit_words_do_not_restart_the_same_gesture(self):
        self.send("我真的很紧张。")
        follow = self.send("我还是很紧张。")
        self.assertTrue("延续关心" in follow)
        self.assertFalse(any(row.get("action_id") for row in choices(follow)))
        self.assertFalse(choices(self.send("我还是很紧张。")))
        self.assertFalse("延续关心" in self.send("还是有点卡。"))

    def test_an_unrelated_result_does_not_close_the_previous_concern(self):
        self.send("明天考试我好紧张。")
        for result in ("空调修好了。", "程序的问题解决了。", "网购的包裹到了。"):
            with self.subTest(result=result):
                self.assertFalse("恢复平静" in self.send(result))
                self.send("明天考试我好紧张。")

    def test_several_acknowledgments_together_do_not_call_for_an_expression(self):
        self.send("今天真开心。")
        answer = self.send("嗯，谢谢你。")
        self.assertTrue("延续轻松" in answer)
        self.assertFalse(choices(answer))

    def test_profile_change_during_input_or_a_snapshot_that_ages_out_drops_the_hint(self):
        def correct(payload, letter):
            profile = {"schemaVersion": "1.0", "roleId": ROLE, "revision": 3}
            self.run_local(self.adapter.dispatch("profile.sync", profile, "sync3"))
            return payload["text"]

        def delay(payload, letter):
            payload["stageObservation"]["sampledAtMs"] = 1
            return payload["text"]

        for prepare in (correct, delay):
            with self.subTest(change=prepare.__name__):
                self.send("今天有点累。")
                with patch.object(self.adapter, "prepare_input", side_effect=prepare):
                    self.assertFalse("本轮语气参考" in self.send("我还是很累。"))
                self.assertFalse("本轮语气参考" in self.send("还没缓过来呢。"))

    def test_opting_out_of_proactive_messages_never_opts_into_a_selector_request(self):
        self.conversations()
        self.adapter.profile = {"proactivePreferences": {"mode": "off"}}
        self.send("我盼着明天。")
        second = self.send("就快到了。")
        self.assertTrue("延续期待" in second)
        self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_cancel_before_the_first_event_does_not_leave_a_resumable_tone(self):
        self.send("我很担心。")

        async def cancel():
            payload = dict(roleId=ROLE, mainChannelId="main", letterId="letter",
                           clientMessageId="cancel-before-start", text="换个话题吧。")
            await self.adapter.dispatch("letter.send", payload, "input")
            task = self.adapter.runs[ROLE]["task"]
            await self.adapter.dispatch("letter.stop", {"roleId": ROLE, "letterId": "letter"}, "stop")
            with self.assertRaises(asyncio.CancelledError):
                await task

        asyncio.run(cancel())
        self.assertFalse(self.adapter.runs)
        self.assertFalse("本轮语气参考" in self.send("我再试试。"))

    def test_old_letter_stop_and_replayed_message_do_not_break_the_active_exchange(self):
        self.send("我很担心。")
        payload = dict(roleId=ROLE, mainChannelId="main", letterId="letter",
                       clientMessageId="message1", text="我很担心。")
        self.run_local(self.adapter.dispatch("letter.send", payload, "replay"))
        self.assertFalse(self.adapter.runs)
        self.run_local(self.adapter.dispatch("letter.stop", {"roleId": ROLE, "letterId": "old"}, "stop"))
        self.assertTrue("延续关心" in self.send("我再试试。"))

    def test_subjective_tone_is_never_introduced_by_the_assistant_reply(self):
        self.send("天气怎么样？", response="我有点担心。")
        self.assertFalse("本轮语气参考" in self.send("还是那件事。"))
