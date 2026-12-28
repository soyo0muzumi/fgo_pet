"""Repeatable 30-day replays. Only the clock, external generator, gateway and Stage are synthetic."""
from collections import Counter
from datetime import timedelta
import json
import time
from unittest import TestCase
from unittest.mock import patch

from test_personal_boundaries import BoundaryFixture
from test_personal_topics import NOW, ROLE


class CalendarFixture(BoundaryFixture):
    def setUp(self):
        super().setUp()
        self.events = []
        self.topic_days = set()
        self.sessions = {}
        self.day = 0

    def log(self, stamp, phase, result, **extra):
        self.events.append(dict(id=len(self.events) + 1, day=self.day, at=stamp.isoformat(),
                                phase=phase, result=result, **extra))

    def start(self, day, *, restart=False, preference=None):
        self.assertEqual(self.day + 1, day)
        self.day = day
        self.today = NOW.replace(hour=8, minute=0) + timedelta(days=day - 1)
        self.at(self.today)
        if self.state.active(ROLE, "main", self.letter_id)["turns"]:
            with patch("hermes_mash.state.utcnow", return_value=self.today.isoformat()):
                self.change(reason="day_rollover")
            self.log(self.today, "letter", "rollover")
        if restart:
            self.restart(self.today)
        self.adapter.persona = {"roleId": ROLE, "actions": ["thinking", "nod"], "emotions": ["serious", "happy"]}
        self.adapter.profile = {"confirmedPreferences": [{"text": preference}]} if preference else {}
        self.log(self.today, "day", "restart" if restart else "ready")

    def message(self, text, *, hour=8, minute=10, reply_to=None, fail=False, response="NEW_ANSWER"):
        stamp = self.today.replace(hour=hour, minute=minute)
        kwargs = {"topicRefId": reply_to["topicRefId"]} if reply_to else {}
        view = dict(schema=1, roleId=ROLE, sampledAtMs=int(time.time() * 1000), activity="idle",
                    reason="rest", posture="standing", emotion="neutral", availability="idle",
                    supportedActions=["thinking", "nod"])
        calls = self.adapter.topic_generator.generate.await_count
        body = self.send(text, when=stamp, outcome="run.failed" if fail else "run.completed",
                         acceptDeliveries=True, stageObservation=view, response=response, **kwargs)
        self.assertEqual(calls, self.adapter.topic_generator.generate.await_count)
        self.clean(body)
        self.assertFalse("NEW_ANSWER" in body["instructions"])
        self.assertEqual(self.letter_id, self.sessions.setdefault(body["session_id"], self.letter_id))
        self.log(stamp, "reply", "expected_failure" if fail else "completed",
                 cue="上封信提过" in body["instructions"], linked=bool(reply_to))
        return body["instructions"]

    def attempt(self, hour, minute=0, *, trigger="idle_resumed", window=None, dnd=False,
                outcome="spoken", decision="1 nod happy"):
        stamp = self.today.replace(hour=hour, minute=minute)
        self.at(stamp)
        post = self.adapter.client.request
        select = self.adapter.topic_generator.generate
        select.reset_mock()
        select.return_value = decision
        post.reset_mock()
        post.return_value = {"outcome": outcome}
        payload = {"pulseId": f"pls_{len(self.events):032x}", "roleId": ROLE, "trigger": trigger,
                   "context": {"opportunity": window} if window else {}, "dnd": {"active": dnd}}
        self.run_local(self.adapter.pulse(ROLE, payload))
        self.assertLessEqual(select.await_count, 1)
        if select.await_count:
            request = select.await_args.args[1]
            self.assertEqual({"occasion", "period", "candidates"}, set(request))
            self.assertNotIn("OLD_", json.dumps(request))
            self.assertNotIn("NEW_ANSWER", json.dumps(request))
            for item in request["candidates"]:
                self.assertEqual({"number", "topic", "ageDays", "mentioned", "followed"}, set(item))
            self.log(stamp, "selector", "pick" if decision.startswith("1 ") else "skip_or_invalid",
                     choices=len(request["candidates"]))
        self.assertLessEqual(post.await_count, 1)
        body = post.await_args.args[2] if post.await_count else None
        if body:
            self.assertEqual(("POST", "/v1/stage/propose-proactive"), post.await_args.args[:2])
            self.assertNotIn("OLD_", body["text"])
            self.assertNotIn("NEW_ANSWER", body["text"])
            if body.get("topicRefId"):
                self.assertNotIn((self.day, body["topicRefId"]), self.topic_days)
                self.topic_days.add((self.day, body["topicRefId"]))
            self.assertLessEqual(self.ledger()["count"], 4)
        self.log(stamp, "opportunity", outcome if body else "silent", trigger=window or trigger,
                 dnd=dnd, topic=bool(body and body.get("topicRefId")))
        return body

    def acknowledge(self, body, stamp, status):
        data = dict(roleId=ROLE, proactiveId=body["proactiveId"], outcome=status)
        with patch("hermes_mash.adapter.datetime") as clock:
            clock.now.return_value.astimezone.return_value = stamp
            self.run_local(self.adapter.dispatch("ambient.proactive_ack", data, f"ack_{len(self.events)}"))
        self.log(stamp, "ack", status)

    def finish(self, days=30, *, entries=()):
        self.assertEqual(list(range(1, days + 1)), [e["day"] for e in self.events if e["phase"] == "day"])
        self.assertEqual(sorted(e["at"] for e in self.events), [e["at"] for e in self.events])
        self.assertCountEqual(entries, [item["id"] for item in self.state.entries(ROLE)])
        self.assertFalse(self.state.corrections(ROLE))
        self.assertNotIn("OLD_", json.dumps(self.ledger()))
        self.assertNotIn("NEW_ANSWER", json.dumps(self.ledger()))
        self.assertLessEqual(len(self.ledger().get("proposals", {})), 64)
        with self.state.transaction(ROLE, "letters.json") as archive:
            saved = sum(len(letter["turns"]) for letter in archive["letters"].values())
            self.assertNotIn("上封信提过", json.dumps(archive, ensure_ascii=False))
        completed = sum(e["result"] == "completed" for e in self.events)
        deleted = sum(e.get("pairs", 0) for e in self.events if e["result"] == "source_deleted")
        self.assertEqual(2 * (completed - deleted), saved)
        if type(self).__module__ == "__main__":
            print(json.dumps({"scenario": self._testMethodName, "synthetic": True, "days": days,
                              "counts": Counter(e["phase"] for e in self.events), "events": self.events}))


class PersonalMonthTests(CalendarFixture, TestCase):
    def test_one_month_of_letters_and_invitations(self):
        def labels(hour=11):
            rows = self.adapter.topic_candidates(ROLE, self.today.replace(hour=hour))
            return [item.label for item in rows or ()]

        self.start(1)
        self.message("我调试代码的时候遇到一道难题，还没解决。OLD_CODE")
        self.assertIsNone(self.attempt(11, dnd=True))

        self.start(2, restart=True)
        prompt = self.message("明天要考试，我有点紧张。")
        self.assertFalse("调试" in prompt or "上封信提过" in prompt)
        self.assertEqual("care", self.adapter.letter_tone.tone.kind)

        self.start(3)
        self.assertIn("「考试」", self.message("我考完了。"))
        self.message("上次调试代码的问题已经解决了。", minute=20)
        self.message("我很期待明天的旅行。", minute=30)
        self.assertEqual("hope", self.adapter.letter_tone.tone.kind)
        self.message("换个话题，看看这个杯子。", minute=31)
        self.assertIsNone(self.adapter.letter_tone)
        self.assertFalse(set(labels()) & {"学习与复习", "编程"})

        self.start(4, preference="我喜欢吉他")
        self.message("以后别再问我吉他的事了。")
        self.assertNotIn("吉他", labels())

        self.start(5)
        self.message("今天请别打扰我。")
        self.assertIsNone(self.attempt(9, trigger="day_started"))
        self.message("帮我算一下三乘三。", hour=10)
        self.restart(self.today.replace(hour=11))
        self.log(self.today.replace(hour=11), "bridge", "restart")
        self.assertIsNone(self.attempt(12, window="lunch"))
        self.assertIsNone(self.attempt(15, trigger="focus_done"))
        self.assertIsNone(self.attempt(18, window="evening"))

        self.start(6)
        self.message("最近在调角色的转身动作，还是有点生硬。OLD_TURN")
        self.assertNotIn("动画制作", labels())

        self.start(7, restart=True)
        offer = self.attempt(11)
        self.assertIn("转身", offer["text"])
        self.assertNotIn(offer["topicRefId"], self.ledger().get("discussed", []))
        self.message("已经调顺了，就按这版。", hour=11, minute=1, reply_to=offer)
        self.assertIn(offer["topicRefId"], self.ledger()["discussed"])

        self.start(8)
        self.assertNotIn("动画制作", labels())
        self.message("我最近在练钢琴，有点难。")
        self.assertNotIn("钢琴", labels())

        self.start(9)
        queued = self.attempt(11, outcome="queued_cue")
        self.assertIn("钢琴", queued["text"])
        self.acknowledge(queued, self.today.replace(hour=11, minute=31), "expired")
        self.assertNotIn(queued["topicRefId"], self.ledger().get("askedOnce", {}))

        self.start(10, restart=True)
        shown = self.attempt(11)
        self.assertEqual(queued["topicRefId"], shown["topicRefId"])
        self.assertIn(shown["topicRefId"], self.ledger()["askedOnce"])

        self.start(11)
        self.assertNotIn("钢琴", labels())
        self.assertNotIn(shown["topicRefId"], self.ledger()["discussed"])
        self.message("我室友最近在学摄影。OLD_OTHER")
        self.assertNotIn("摄影", labels())

        self.start(12)
        self.message("我在开会。", hour=10, minute=0)
        self.assertIsNone(self.attempt(10, 59, trigger="focus_done"))
        self.assertIsNotNone(self.attempt(11, trigger="focus_done"))

        self.start(13, restart=True, preference="喜欢吉他和摄影")
        self.assertNotIn("吉他", labels())
        self.assertIn("摄影", labels())
        self.message("我今天练习了一会儿吉他。")
        self.assertNotIn("吉他", labels())

        self.start(14, preference="喜欢吉他")
        self.message("以后可以继续聊聊吉他了。")
        self.assertIn("吉他", labels())
        guitar = self.attempt(11)
        self.assertIn("吉他", guitar["text"])
        self.message("以后别再问这个了。", hour=11, minute=2, reply_to=guitar)
        self.assertNotIn(guitar["topicRefId"], self.ledger()["discussed"])

        self.start(15, restart=True, preference="喜欢吉他和咖啡")
        self.adapter.profile["memoryCorrections"] = [{
            "correctionId": "coffee", "action": "delete", "wrongClaim": "我喜欢咖啡",
            "updatedAtUtc": self.today.isoformat()}]
        self.assertFalse(set(labels()) & {"咖啡", "吉他"})
        self.message("我想安静一会儿。")
        self.assertIsNone(self.attempt(12, window="lunch"))
        self.message("我忙完啦。", hour=13)
        self.assertIsNotNone(self.attempt(15, trigger="focus_done"))

        self.start(16)
        self.message("明天要考试，我有点紧张。OLD_EXAM")

        self.start(17, restart=True)
        self.assertIn("「考试」", self.message("考完了。", fail=True))
        after = self.message("我们说点别的吧。", minute=20)
        self.assertFalse("上封信提过" in after)
        self.message("考试已经结束了。", minute=30)
        self.assertNotIn("学习与复习", labels())

        self.start(18, preference="我喜欢散步")
        self.assertIsNone(self.attempt(10, decision="SKIP"))
        self.assertIsNone(self.attempt(10, 59))
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertIsNone(self.attempt(11, decision="unreadable"))
        self.assertIsNone(self.attempt(11, 45))
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertIsNotNone(self.attempt(12))
        self.assertEqual(1, self.ledger()["count"])

        self.start(19)
        self.message("我在调角色转身动作，还是有点生硬。")
        self.message("口型也还没对上。", minute=15)
        self.message("转身已经调好了。", minute=20)
        self.assertIn("已完成", self.message("上次转身聊到哪了？", minute=25))

        self.start(20, restart=True)
        offer = self.attempt(13)
        self.assertIn("口型", offer["text"])
        self.assertNotIn("转身", offer["text"])
        self.message("现在口型已经对上了。", hour=13, minute=1, reply_to=offer)

        self.start(21)
        self.assertNotIn("动画制作", labels())
        self.message("昨天调试时卡住了。OLD_DEBUG")
        self.message("上面调试的事不要记。", minute=12)
        self.assertNotIn("调试", self.message("上次编程聊到哪了？", minute=14))

        self.start(22)
        self.assertNotIn("编程", labels())
        self.message("我很期待明天的旅行。")
        self.message("快到了。", minute=12)
        self.assertEqual(1, self.adapter.letter_tone.tone.depth)
        self.message("快到了。", minute=25)
        self.assertIsNone(self.adapter.letter_tone)

        self.start(23, restart=True)
        self.message("我还在调试代码，有点难。OLD_DELETED")
        previous = self.letter_id
        self.assertEqual(2, len(self.state.active(ROLE, "main", previous)["turns"]))
        stamp = self.today.replace(minute=15)
        with patch("hermes_mash.state.utcnow", return_value=stamp.isoformat()):
            self.change(reason="user_tear")
            self.state.letter("letter.history.delete", {**self.address(), "letterId": previous})
        with self.state.transaction(ROLE, "letters.json") as data:
            self.assertNotIn(previous, data["letters"])
        self.log(stamp, "letter", "source_deleted", pairs=1)
        self.assertNotIn("调试", self.message("上次调试聊到哪了？", minute=18))
        self.assertNotIn("编程", labels())

        self.start(24)
        self.message("模拟场景：我最近在练吉他，有点困难。")
        self.assertNotIn("吉他", labels())
        self.message("我最近在练钢琴。", minute=15)

        self.start(25)
        self.assertIn("钢琴", self.message("昨天钢琴聊到哪了？"))
        self.assertFalse("上封信提过" in self.message("上次吉他聊到哪了？", minute=12))

        self.start(26, restart=True)
        self.message("我最近在学摄影。")
        for i in range(16):
            self.message("收到。", minute=11 + i)
        self.assertNotIn("摄影", self.message("上次摄影聊到哪了？", minute=30))
        self.assertNotIn("摄影", labels())

        self.start(27, preference="喜欢吉他和散步")
        self.assertNotIn("吉他", labels())
        self.message("今天先别聊散步。")
        self.assertNotIn("散步", labels())

        self.start(28, restart=True, preference="喜欢吉他和散步")
        self.assertIn("散步", labels())
        self.assertNotIn("吉他", labels())
        self.message("这次我在练钢琴，还没练会。")
        self.assertNotIn("钢琴", labels())

        self.start(29)
        self.message("钢琴已经练会了。")
        self.message("谢谢你。", minute=15)
        self.assertNotIn("钢琴", labels())
        self.message("今天不要再来打扰我。", minute=20)
        self.assertIsNone(self.attempt(17))

        self.start(30, restart=True, preference="我喜欢吉他")
        self.assertNotIn("吉他", labels())
        self.assertIsNotNone(self.attempt(9, trigger="day_started"))
        self.message("我们可以再聊聊吉他了。", hour=10)
        self.assertIn("吉他", labels())
        self.assertEqual(1, sum(e["result"] == "expected_failure" for e in self.events))
        self.finish()

    def test_busy_month_budget_cooldown_and_dnd(self):
        for day in range(1, 31):
            self.start(day, restart=day % 2 == 0)
            self.assertIsNone(self.attempt(8, 15, trigger="day_started", dnd=True))
            self.assertIsNotNone(self.attempt(9, trigger="day_started"))
            self.assertIsNone(self.attempt(9, 59, trigger="focus_done"))
            self.assertIsNone(self.attempt(10, 30, trigger="day_started"))
            self.assertIsNotNone(self.attempt(12, window="lunch"))
            self.assertIsNone(self.attempt(12, 5, window="lunch"))
            self.assertIsNotNone(self.attempt(14, trigger="focus_done"))
            if day % 3 == 0:
                self.restart(self.today.replace(hour=14, minute=20))
                self.log(self.today.replace(hour=14, minute=20), "bridge", "restart")
            self.assertIsNone(self.attempt(14, 59, trigger="focus_done"))
            self.assertIsNotNone(self.attempt(16, trigger="focus_done"))
            self.assertIsNone(self.attempt(18, window="evening"))
            self.assertIsNone(self.attempt(20, trigger="focus_done"))
            self.assertEqual(4, self.ledger()["count"])
            self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertEqual(120, sum(e["result"] == "spoken" for e in self.events))
        self.assertFalse(self.ledger().get("discussed"))
        self.finish()

    def test_no_response_backoff_and_recovery(self):
        shown = []
        for day in range(1, 31):
            self.start(day, restart=True, preference="喜欢摄影和散步")
            body = self.attempt(15, outcome="queued_cue")
            if body:
                self.assertEqual(("nod", "happy"), (body["actionId"], body["emotion"]))
                shown.append(day)
                at = self.today.replace(hour=15)
                for secs, status in ((2, "spoken"), (32, "ignored"), (33, "ignored")):
                    self.acknowledge(body, at + timedelta(seconds=secs), status)
                self.assertEqual(1, self.ledger()["ignored"])
                self.assertIsNone(self.attempt(16, 30))
            self.assertFalse(self.ledger().get("discussed"))
            self.assertFalse(self.ledger().get("responses"))
        self.assertEqual([1, 2, 3, 8, 9, 10, 15, 16, 17, 22, 23, 24, 29, 30], shown)
        self.finish()


if __name__ == "__main__":
    import unittest
    unittest.main()
