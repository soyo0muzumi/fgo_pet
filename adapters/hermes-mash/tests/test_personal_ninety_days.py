"""Replay one continuous 90-day personal archive with synthetic external responses."""
from datetime import timedelta
import json
from unittest import TestCase
from unittest.mock import patch

from test_personal_month import CalendarFixture
from test_personal_topics import ROLE


class NinetyDayTests(CalendarFixture, TestCase):
    def setUp(self):
        super().setUp()
        self.activity = self.conversations()
        self.discussions = set()

    def day_at(self, number, *, minutes=0, completed=False, preference=None, restart=False):
        self.start(number, restart=restart, preference=preference)
        self.activity.return_value = {
            "todayMinutes": minutes,
            "completedToday": ["PRIVATE_TASK"] if completed else [],
        }

    def available(self, hour=11):
        topics = self.adapter.topic_candidates(ROLE, self.today.replace(hour=hour), self.activity.return_value)
        return [topic.label for topic in topics or ()]

    def invite(self, label, *, hour=11, status="spoken", gesture="nod happy", evening=False):
        # Control only the external model's response. The real adapter must
        # supply the expected choice and revalidate it before reserving.
        def choose(_, request, **kwargs):
            rows = request["candidates"]
            matches = [r["number"] for r in rows if r["topic"] == label]
            self.assertEqual(1, len(matches), (self.day, label, [r["topic"] for r in rows]))
            self.assertNotIn("PRIVATE_TASK", json.dumps(rows))
            return f"{matches[0]} {gesture}"

        generate = self.adapter.topic_generator.generate
        generate.side_effect = choose
        try:
            body = self.attempt(hour, window="evening" if evening else None, outcome="queued_cue")
        finally:
            generate.side_effect = None
        generate.assert_awaited_once()
        action, emotion = gesture.split()
        self.assertEqual((action, emotion), (body.get("actionId", "hold"), body["emotion"]))
        self.assertNotIn("PRIVATE_TASK", body["text"])
        key = body["topicRefId"]
        stamp = self.today.replace(hour=hour)
        self.assertNotIn(key, self.ledger().get("discussed", []))
        self.assertNotIn(key, self.adapter.policy.excluded_topics(ROLE, stamp))
        self.log(stamp, "source", label.split(" · ")[0] if " · " in label else "reading", action=action, face=emotion)
        self.acknowledge(body, stamp + timedelta(seconds=2), "expired" if status == "expired" else "spoken")
        if status == "ignored":
            self.acknowledge(body, stamp + timedelta(seconds=32), "ignored")
        self.acknowledge(body, stamp + timedelta(seconds=35), "queued_cue")
        ledger = self.ledger()
        self.assertEqual(status, ledger["proposals"][body["proactiveId"]]["status"])
        self.assertEqual(status != "expired", key in self.adapter.policy.excluded_topics(ROLE, stamp))
        self.assertNotIn(key, ledger.get("discussed", []))
        return body

    def answer(self, body, text, *, hour=11, response="收到。", discussed=True, fail=False):
        self.message(text, hour=hour, minute=1, reply_to=body, response=response, fail=fail)
        if discussed:
            self.discussions.add(body["topicRefId"])
        self.assertCountEqual(self.discussions, self.ledger().get("discussed", []))

    def first_week(self):
        self.day_at(1)
        self.message("今天先写到这里。")
        first = self.invite("好奇 · 星座与神话 · 星图", hour=18, evening=True, gesture="thinking serious")
        self.answer(first, "我认得最亮的几颗。", hour=18, response="我想把最亮的几颗连进星图。")
        self.day_at(2, restart=True)
        self.message("今天还想聊聊星座。", response="我想从星图上找到几颗熟悉的亮星。")
        self.assertNotIn("星座与神话", self.available())
        self.day_at(3)
        view = self.invite("想法 · 星座与神话 · 星图")
        self.answer(view, "我有个反例，换个角度呢？")
        self.day_at(4, restart=True)
        self.assertTrue("有不同意见" in self.message("玛修，你对观星怎么看？"))
        self.assertFalse("星图" in self.message("你对摄影怎么看？", minute=20))
        self.assertNotIn("摄影", self.available())
        self.day_at(5)
        self.assertNotIn("星座与神话", self.available())
        self.message("我很期待明天的旅行。")
        self.assertEqual("hope", self.adapter.letter_tone.tone.kind)
        self.message("换个话题，看看这个杯子。", minute=11)
        self.assertIsNone(self.adapter.letter_tone)
        self.day_at(6, restart=True)
        other = self.invite("再想想 · 星座与神话 · 传说", gesture="hold shy")
        self.assertNotEqual(view["topicRefId"], other["topicRefId"])
        self.assertNotIn("最亮", other["text"])
        self.day_at(7)
        self.message("明天要考试，我有点紧张。")
        self.assertEqual("care", self.adapter.letter_tone.tone.kind)
        self.message("还是有点卡。", minute=11)
        self.assertEqual(1, self.adapter.letter_tone.tone.depth)

    def shared_activities_and_letters(self):
        self.day_at(8, minutes=15, completed=True, restart=True)
        # The last turn was ambiguous. Do not reach further back to infer the event.
        self.assertFalse("上封信提过" in self.message("我考完了。"))
        self.assertIsNone(self.adapter.letter_tone)
        self.assertFalse("星座与神话" in self.message("玛修，你最近对什么感兴趣？", minute=15))
        self.message("以后别再问我专注的事了。", minute=20)
        task = self.invite("共同经历 · 完成待办")
        self.answer(task, "以后别再问这个话题了。", discussed=False)
        self.day_at(9, minutes=30, completed=True)
        self.assertFalse({"完成待办", "今天的专注"} & set(self.available()))
        self.message("今天请别来打扰我。")
        self.assertIsNone(self.attempt(12, window="lunch"))
        self.assertIsNone(self.attempt(18, window="evening"))

        self.day_at(10)
        self.message("我最近在调角色转身动作，还是有点生硬。OLD_PRIVATE")
        self.assertNotIn("动画制作", self.available())
        self.day_at(11)
        queued = self.invite("接着聊 · 动画制作", status="expired")
        self.day_at(12, restart=True)
        offered = self.invite("接着聊 · 动画制作")
        self.assertEqual(queued["topicRefId"], offered["topicRefId"])
        self.assertIn("转身", offered["text"])
        self.answer(offered, "已经调顺了，就按这版。")
        self.day_at(13, preference="我喜欢吉他")
        self.assertNotIn("动画制作", self.available())
        self.message("以后别再聊吉他了。")
        self.assertNotIn("吉他", self.available())
        self.day_at(14)
        self.message("我朋友喜欢看星座。")
        self.message("假如我最近喜欢弹钢琴。", minute=11)
        self.assertFalse({"星座与神话", "钢琴"} & set(self.available()))
        self.day_at(15, preference="喜欢吉他和摄影")
        self.adapter.profile["memoryCorrections"] = [{"action": "delete", "wrongClaim": "我喜欢摄影"}]
        self.assertFalse({"摄影", "吉他"} & set(self.available()))

        self.day_at(16)
        self.message("我喜欢摄影。", response="我喜欢观察摄影里的光影。")
        previous = self.letter_id
        self.day_at(17, restart=True)
        self.message("今天又拍照了。", response="我想用光影区分傍晚和清晨。")
        self.invite("想法 · 摄影 · 光影")
        self.day_at(18)
        self.assertTrue("光影" in self.message("玛修，你对摄影怎么看？"))
        self.state.letter("letter.history.delete", {**self.address(), "letterId": previous})
        self.log(self.today.replace(minute=11), "letter", "source_deleted", pairs=1)
        self.assertFalse("光影" in self.message("玛修，你对摄影怎么看？", minute=12))

        self.day_at(19, minutes=10, completed=True, restart=True)
        self.assertFalse({"完成待办", "今天的专注"} & set(self.available()))
        self.message("现在可以继续聊聊专注了。")
        self.assertNotIn("完成待办", self.available())
        self.invite("共同经历 · 今天的专注")
        self.day_at(20, minutes=9, completed=True)
        self.message("可以继续聊待办事项了。")
        self.assertNotIn("今天的专注", self.available())
        self.invite("共同经历 · 完成待办", gesture="greet_proactive surprised")
        self.day_at(21)
        self.message("我在开会。", hour=10, minute=0)
        self.assertIsNone(self.attempt(10, 59, trigger="focus_done"))
        self.assertIsNotNone(self.attempt(11, trigger="focus_done"))

    def reading_and_privacy(self):
        self.day_at(22, restart=True)
        with patch("test_personal_topics.NOW", self.today.replace(hour=11)):
            self.clipping = self.clip("interest", "植物与花期")
        self.message("你对养花怎么看？", hour=9)
        # The photo exchange is still in scope, while the question about Mash
        # cannot independently qualify the plant clipping.
        self.assertEqual(["摄影"], self.available(10))
        self.vote(self.clipping, "more")
        self.assertIsNone(self.attempt(11, decision="SKIP"))
        self.assertIsNone(self.attempt(11, 59))
        self.adapter.topic_generator.generate.assert_not_awaited()
        offered = self.invite("植物与花期", hour=12)
        self.assertEqual(self.clipping, offered["topicRefId"])
        self.answer(offered, "现在有点忙，下次再聊吧。", hour=12, discussed=False)
        self.assertIsNone(self.attempt(13, 30, trigger="focus_done"))

        self.day_at(23)
        failed = self.invite("植物与花期")
        self.answer(failed, "我喜欢观察花苞。", discussed=False, fail=True)
        self.day_at(24, restart=True)
        accepted = self.invite("植物与花期")
        self.answer(accepted, "我喜欢在春天观察植物的新叶。")
        self.day_at(25)
        self.vote(self.clipping, "less")
        self.assertNotIn("植物与花期", self.available())

        self.day_at(26)
        self.message("最近在调试程序，还有点卡。OLD_WORK")
        self.message("上面调试的事不要记。", minute=11)
        self.assertFalse("调试" in self.message("刚才调试聊到哪了？", minute=12))
        self.day_at(27, restart=True)
        self.assertNotIn("编程", self.available())
        self.message("今天太好了，我特别开心。")
        self.assertEqual("light", self.adapter.letter_tone.tone.kind)
        self.message("现在有点担心。", minute=11)
        self.assertEqual("care", self.adapter.letter_tone.tone.kind)
        self.message("好多了。", minute=12)
        self.assertIsNone(self.adapter.letter_tone)

        self.day_at(28, minutes=12)
        stale = self.invite("共同经历 · 今天的专注")
        at = self.today.replace(hour=11, minute=1)
        self.restart(at)
        self.log(at, "bridge", "restart")
        self.answer(stale, "最顺利的是第一步。", discussed=False)
        self.day_at(29, completed=True)
        self.assertIsNone(self.attempt(10, decision="invalid"))
        self.assertIsNone(self.attempt(10, 15, dnd=True))
        self.invite("共同经历 · 完成待办")
        self.assertEqual(1, self.ledger()["count"])
        self.day_at(30, restart=True)
        self.assertIsNone(self.attempt(18, window="evening"))
        self.adapter.topic_generator.generate.assert_not_awaited()

    def quiet_fortnight_and_return(self):
        shown = []
        for day in range(31, 45):
            self.day_at(day, preference="我喜欢散步", restart=day % 2 == 0)
            if day in (31, 32, 33, 38, 39, 40):
                body = self.invite("兴趣 · 散步", status="ignored")
                shown.append(body["topicRefId"])
                self.assertIsNone(self.attempt(12, 30, trigger="focus_done"))
            else:
                self.assertIsNone(self.attempt(11))
                self.adapter.topic_generator.generate.assert_not_awaited()
            self.assertCountEqual(self.discussions, self.ledger().get("discussed", []))
        self.assertEqual(1, len(set(shown)))

        self.day_at(45)
        self.message("我今天想去散步。")
        fresh = self.invite("近期交流 · 散步")
        self.assertNotIn(fresh["topicRefId"], shown)
        self.answer(fresh, "我想沿着小路慢慢走。")
        self.day_at(46, restart=True)
        self.assertNotIn("散步", self.available())
        self.message("我最近练吉他，还没练会。")
        self.assertNotIn("吉他", self.available())
        self.day_at(47)
        self.message("明天要考试，我有点紧张。")
        self.day_at(48, restart=True)
        self.assertTrue("「考试」" in self.message("考完了。"))
        self.assertFalse("「考试」" in self.message("帮我算三乘三。", minute=11))
        self.day_at(49, minutes=32, completed=True)
        self.message("今天先别聊专注。")
        self.assertNotIn("今天的专注", self.available())
        self.invite("共同经历 · 完成待办")
        self.day_at(50, minutes=32)
        self.invite("共同经历 · 今天的专注")
        self.day_at(51, restart=True)
        self.message("今天不要来打扰我。")
        self.assertIsNone(self.attempt(9, trigger="day_started"))
        self.message("帮我算一道题。", hour=10)
        self.assertIsNone(self.attempt(13, trigger="focus_done"))
        self.day_at(52)
        self.message("我最近在练钢琴。")
        for i in range(16):
            self.message("嗯。", minute=11 + i)
        self.assertFalse("钢琴" in self.message("上次钢琴聊到哪了？", minute=30))
        self.day_at(53, restart=True)
        self.assertNotIn("钢琴", self.available())
        self.day_at(54)
        self.message("今天写到这里。")
        self.assertIsNone(self.attempt(18, window="evening", decision="SKIP"))
        self.adapter.topic_generator.generate.assert_awaited_once()

    def busy_weeks(self):
        # Exceed the rolling proposal history in the same archive. Sustained
        # use must not erase a long-term opt-out or reopen an older discussion.
        for day in range(55, 83):
            focus = day % 2 == 0
            self.day_at(day, minutes=18 if focus else 0, completed=not focus, restart=day % 3 == 0)
            self.assertIsNone(self.attempt(8, 15, trigger="day_started", dnd=True))
            self.assertIsNotNone(self.attempt(9, trigger="day_started"))
            self.assertIsNone(self.attempt(9, 59, trigger="focus_done"))
            self.assertIsNotNone(self.attempt(12, window="lunch"))
            self.assertIsNotNone(self.attempt(14, trigger="focus_done"))
            status = "expired" if day % 7 == 0 else "ignored" if day % 5 == 0 else "spoken"
            topic = "今天的专注" if focus else "完成待办"
            body = self.invite("共同经历 · " + topic, hour=18, evening=True, status=status)
            if status == "spoken":
                self.answer(body, "最顺利的是第一步。", hour=18)
            self.assertEqual(4, self.ledger()["count"])
            self.assertIsNone(self.attempt(21, trigger="focus_done"))
        self.assertEqual(64, len(self.ledger()["proposals"]))

    def final_days(self):
        self.day_at(83, preference="我喜欢吉他", restart=True)
        self.assertNotIn("吉他", self.available())
        self.message("以后可以继续聊吉他了。", fail=True)
        self.assertNotIn("吉他", self.available())
        self.day_at(84, preference="喜欢吉他")
        self.message("我室友说可以继续聊吉他。")
        self.assertNotIn("吉他", self.available())
        self.day_at(85, preference="喜欢吉他", restart=True)
        self.message("我愿意继续聊聊吉他了。")
        offer = self.invite("近期交流 · 吉他")
        self.answer(offer, "我想练习一下和弦转换。")

        self.day_at(86)
        self.message("我最近在泡茶。", response="我想先留意茶汤的香气。")
        self.day_at(87, restart=True)
        self.message("我今天又试了泡茶。", response="我喜欢观察茶汤的香气怎样变化。")
        view = self.invite("想法 · 泡茶 · 香气", status="expired")
        self.assertFalse("香气" in self.message("你对泡茶怎么看？", hour=12))
        self.day_at(88, restart=True)
        accepted = self.invite("想法 · 泡茶 · 香气")
        self.assertEqual(view["topicRefId"], accepted["topicRefId"])
        self.answer(accepted, "我也想闻闻看。")
        self.day_at(89)
        self.assertTrue("香气" in self.message("你对泡茶怎么看？"))
        self.assertFalse("香气" in self.message("你对摄影怎么看？", minute=20))
        self.message("以后别再问我泡茶的事了。", hour=10)
        self.day_at(90, preference="喜欢泡茶和看书", restart=True)
        self.assertFalse("香气" in self.message("玛修，你最近喜欢什么？"))
        self.assertNotIn("泡茶", self.available())
        self.assertIn("读书", self.available())

    def test_ninety_days_of_letters_interests_activity_and_recovery(self):
        self.first_week()
        self.shared_activities_and_letters()
        self.reading_and_privacy()
        self.quiet_fortnight_and_return()
        self.busy_weeks()
        self.final_days()
        self.assertCountEqual(self.discussions, self.ledger()["discussed"])
        self.assertNotIn("PRIVATE_TASK", json.dumps(self.ledger()))
        self.finish(90, entries=[self.clipping])


if __name__ == "__main__":
    import unittest
    unittest.main()
