"""Personal Mash's interests, independent choices and reversible opinions."""
from datetime import timedelta
import json
from unittest import TestCase
from unittest.mock import patch

from hermes_mash import interests, personal
from hermes_mash.routine import Task
from hermes_mash.topic_research import INTERESTS, reading_note
from test_personal_topics import NOW, ROLE, TopicContinuityFixture


class MashInterestTests(TopicContinuityFixture, TestCase):
    def exchange(self, day, text, response, name=None):
        with patch("hermes_mash.state.utcnow", return_value=(NOW + timedelta(days=day)).isoformat()):
            self.state.record_turn({"roleId": ROLE, "letterId": "letter"}, name or f"fixture{day}",
                                   text, response, [])

    def night(self, offset=0):
        self.at(NOW.replace(hour=18) + timedelta(days=offset))
        return self.pulse(window="evening")

    def options(self):
        call = self.adapter.topic_generator.generate.await_args
        self.assertIsNotNone(call)
        request = call.args[1]
        self.assertEqual({"occasion", "period", "candidates"}, set(request))
        for row in request["candidates"]:
            self.assertEqual({"number", "topic", "mentioned", "followed", "ageDays"}, set(row))
        self.assertLessEqual(len(request["candidates"]), 3)
        return request["candidates"]

    def ask(self, text="玛修，你最近对什么感兴趣？"):
        return self.adapter.stage_context({"roleId": ROLE, "text": text})

    def sky(self):
        self.exchange(-1, "我喜欢看星座，synthetic-private。", "我更喜欢先辨认星座的大致形状。")
        self.exchange(0, "最近我也对星座背后的故事感兴趣。", "我很想知道星座的名字和神话有什么关系。")

    def annotated(self):
        label = "水温与茶汤的香气"
        query = next(q for q, (name, _) in INTERESTS.items() if name == label)
        urls = ["https://example.com/duration", "https://example.org/temperature"]
        pages = [dict(url=urls[0], content="这一段是实验观察的背景。" * 10 + "冲泡时间对茶汤浓度的影响。"),
                 dict(url=urls[1], content="这里描述样品和测量方式。" * 10 + "比较水温对茶汤香气的影响。")]
        response = {"points": [
            {"source": 1, "evidence": "冲泡时间对茶汤浓度的影响", "point": "这份资料讨论了时间与浓度的关系。"},
            {"source": 2, "evidence": "比较水温对茶汤香气的影响", "point": "另一段比较了水温对香气的影响。"}],
            "finding": "一份资料比较水温与香气，另一份关注冲泡时间与浓度。",
            "question": "如果只想调香气，先固定冲泡时间试试好吗？"}
        stamp = (NOW - timedelta(hours=1)).isoformat()
        with patch("hermes_mash.topic_research.utcnow", return_value=stamp), \
                patch("hermes_mash.personal.utcnow", return_value=stamp):
            draft = reading_note(query, dict.fromkeys(urls, "synthetic-title"), pages, response)
            self.assertIsNotNone(draft)
            self.assertTrue(self.adapter.add_note(ROLE, Task("interest", NOW.date()), draft))
        return f"interest_{NOW.date()}"

    def test_first_curiosity_is_an_evening_option_without_pretending_to_have_read(self):
        self.say("今天先写到这里。")
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.adapter.topic_generator.generate.return_value = "2 thinking serious"
        body = self.night()
        self.assertEqual(("thinking", "serious"), (body.get("actionId"), body.get("emotion")))
        rows = self.options()
        self.assertGreaterEqual(len(rows), 2)
        self.assertTrue(all(r["topic"].startswith("好奇 · ") for r in rows))
        self.assertFalse(any(r["followed"] or r["mentioned"] for r in rows))
        self.assertIn(rows[1]["topic"].split(" · ")[-1], body["text"])
        self.assertIn("我", body["text"])
        self.assertTrue(body["text"].endswith("？"))
        self.assertNotRegex(body["text"], "读过|读到|看到|资料|上次|记得|我们聊过")
        self.assertFalse(self.state.entries(ROLE))
        self.assertFalse(self.ledger().get("discussed"))
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.restart(NOW + timedelta(days=1))
        self.exchange(1, "今天的事差不多了。", "辛苦了。")
        self.assertNotIn("topicRefId", self.night(1))
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_repeated_joint_exchanges_offer_a_view_and_never_leak_the_turns(self):
        self.sky()
        self.adapter.topic_generator.generate.return_value = "1 nod happy"
        body = self.pulse()
        rows = self.options()
        self.assertTrue(rows[0]["topic"].startswith("想法 · 星座与神话 · "))
        self.assertFalse(rows[0]["followed"])
        self.assertIn(rows[0]["topic"].split(" · ")[-1], body["text"])
        self.assertIn("我", body["text"])
        self.assertNotIn("synthetic", str(rows))
        self.assertNotIn("名字和神话", str(rows))
        self.assertNotIn("synthetic", body["text"])
        self.assertFalse(self.ledger().get("discussed"))
        self.assertNotRegex(json.dumps(self.ledger(), ensure_ascii=False), "星座|synthetic|名字和神话")
        self.restart(NOW + timedelta(days=1))
        context = self.ask()
        self.assertIn("星座与神话", context)
        self.assertIn(rows[0]["topic"].split(" · ")[-1], context)
        self.assertIn(body["text"].removeprefix("前辈，").split("。")[0], self.ask("你对什么最感兴趣？"))
        self.assertNotIn("synthetic", context)
        self.assertNotIn("星座与神话", self.ask("帮我看看这段代码"))

    def test_direct_reply_to_curiosity_and_later_contribution_develop_the_same_angle(self):
        self.say("今天就先写到这里。")
        self.adapter.topic_generator.generate.return_value = "2 nod happy"
        invitation = self.night()
        self.assertEqual("好奇 · 星座与神话 · 星图", self.options()[1]["topic"])
        self.reply(invitation, "我会把最亮的几颗连成一把勺子。", stamp=NOW.replace(hour=18, minute=42),
                   response="我想把这把勺子也画在星图上。")
        self.assertIn("好奇 · 星座与神话 · 星图", self.ask())
        self.exchange(1, "今天还想聊聊星座。", "我想试试从一张没有线条的星图上找到北斗。")
        self.restart(NOW + timedelta(days=2))
        body = self.pulse()
        self.assertEqual(["想法 · 星座与神话 · 星图"], [r["topic"] for r in self.options()])
        self.assertNotIn("勺子", str(self.options()))
        self.assertIn("星图", body["text"])
        self.assertNotIn("有点好奇", body["text"])
        self.assertNotEqual(invitation["topicRefId"], body["topicRefId"])

    def test_mixed_reading_and_conversation_can_support_a_view_without_claiming_user_preference(self):
        self.annotated()
        self.exchange(-1, "我最近试着泡茶。", "我在意茶汤慢慢变凉时香气会怎么变化。")
        self.pulse()
        row = next(row for row in self.options() if row["topic"].startswith("想法 · 泡茶"))
        self.assertTrue(row["mentioned"])
        self.assertFalse(row["followed"])
        self.assertNotRegex(str(self.options()), "浓度|冲泡|synthetic|变凉|试着")

    def test_a_consistent_view_does_not_randomly_reverse_or_cross_subjects(self):
        self.exchange(-1, "我最近很喜欢聊星座。", "我对星座背后的传说很好奇，想多听一点。")
        self.exchange(0, "今天又看了星座。", "我最喜欢星座的传说，还有流传下来的名字。")
        self.pulse()
        self.assertEqual(["想法 · 星座与神话 · 传说"], [r["topic"] for r in self.options()])

    def test_unrelated_assistant_opinion_is_not_evidence_about_another_subject(self):
        for day in (-1, 0):
            self.exchange(day, "我喜欢聊星座。", f"我喜欢翻看小说的配角故事。前辈喜欢的是星座呀。{day}")
        self.pulse()
        self.assertFalse(any(row["topic"].startswith("想法") for row in self.options()))

    def test_one_day_or_assistant_text_alone_is_not_an_established_view(self):
        self.exchange(-1, "今天过得怎样？", "我更喜欢看星图中的星座。")
        self.exchange(0, "我喜欢聊星座。", "我对星座与神话很感兴趣。", "first")
        self.exchange(0, "想聊聊星座。", "我喜欢读星座背后的传说。", "second")
        self.pulse()
        self.assertFalse(any(r["topic"].startswith("想法") for r in self.options()))
        self.assertNotIn("星座与神话", self.ask())

    def test_copied_conversation_or_mere_acknowledgment_is_not_a_second_observation(self):
        for day in (-2, -1):
            self.exchange(day, "我喜欢看星座。", "我更喜欢先辨认星座的大致形状。")
        self.exchange(0, "我最近对星座很感兴趣。", "前辈喜欢星座，我记下了。")
        self.pulse()
        self.assertFalse(any(row["topic"].startswith("想法") for row in self.options()))

    def test_unanswered_view_does_not_trigger_the_generic_version_of_the_same_topic(self):
        self.sky()
        body = self.pulse()
        self.adapter.policy.ack(ROLE, body["proactiveId"], "ignored", NOW)
        self.restart(NOW + timedelta(days=1))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger().get("discussed"))

    def test_verified_assistant_reading_can_lead_without_user_signal_but_only_labels_leave(self):
        key = self.annotated()
        body = self.pulse()
        self.assertEqual(key, body["topicRefId"])
        rows = self.options()
        self.assertTrue(rows[0]["topic"].startswith("阅读发现 · 水温与茶汤的香气"))
        self.assertFalse(rows[0]["mentioned"] or rows[0]["followed"])
        self.assertNotRegex(str(rows), "浓度|冲泡|固定|example|synthetic")
        self.assertIn("比较水温与香气", body["text"])
        self.assertIn("先固定冲泡时间", body["text"])
        self.assertNotRegex(body["text"], "example|synthetic|你喜欢")
        self.assertFalse(self.ledger().get("discussed"))
        self.restart(NOW + timedelta(days=3))
        self.vote(key, "less")
        self.assertIsNone(self.pulse())

    def test_reading_list_without_comparison_cannot_initiate_a_discovery(self):
        self.clip("interest", "星座与神话")
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_all_interest_catalogs_can_share_a_checked_reading_without_inventing_a_view(self):
        # Exercise the routing for every fixed reading label independently
        # of the separate passage verification fixture.
        for reading in INTERESTS.values():
            with self.subTest(label=reading[0]):
                key = f"interest_{NOW.date()}"
                rows = [(key, NOW, 0, reading, "一段比较结构，另一段注意变化。想对照看看吗？")]
                with patch.object(interests, "_readings", return_value=rows):
                    options = self.adapter.topic_candidates(ROLE, NOW)
                self.assertEqual([(key, reading[0], "阅读发现")],
                                 [(t.entry_id, t.label, t.source) for t in options])

    def test_only_optional_wording_can_fall_back_and_a_second_decision_is_rejected(self):
        self.sky()
        for choice in ("SKIP", "0 nod happy", "1 nod angry", "3 thinking serious", "1 thinking serious\nSKIP",
                       "1 thinking serious\n2 nod happy", "1 thinking serious\n第一句？\n第二句？"):
            self.adapter.topic_generator.generate.return_value = choice
            self.assertIsNone(self.pulse())
            self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.return_value = "1 thinking serious\n今天想从哪几颗亮星开始找星座呢？"
        body = self.pulse()
        self.assertEqual(("thinking", "serious"), (body["actionId"], body["emotion"]))
        self.assertIn("星图", body["text"])
        self.assertNotIn("从哪几颗", body["text"])
        self.assertTrue(body["text"].endswith("？"))

    def test_all_twenty_action_emotion_pairs_are_offered_but_a_gesture_in_the_emotion_slot_is_invalid(self):
        self.say("今天的事情都收尾了。")
        self.adapter.topic_generator.generate.return_value = "3 nod thinking\n前辈，今天聊聊茶的余味好吗？"
        self.assertIsNone(self.night())
        self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.assert_awaited_once()
        instructions = self.adapter.topic_generator.generate.await_args.args[0]
        for gesture in ("nod", "thinking", "greet_proactive", "hold"):
            for mood in ("happy", "shy", "serious", "surprised", "sleepy"):
                pair = f"{gesture} {mood}"
                self.assertIn(pair, instructions)
                self.assertIsNotNone(personal._TOPIC_DECISION.fullmatch("1 " + pair))
            self.assertIsNone(personal._TOPIC_DECISION.fullmatch(f"1 {gesture} thinking"))

    def test_explicit_negation_of_disagreement_cannot_flip_the_view(self):
        self.sky()
        self.reply(self.pulse(), "我并不是不认同，也没有反例。")
        self.restart(NOW + timedelta(days=3))
        self.assertNotIn("再想想", self.ask())
        self.assertIsNone(self.pulse())

    def test_view_reaches_its_end_when_its_basis_ages_out(self):
        self.sky()
        self.pulse()
        self.restart(NOW + timedelta(days=6))
        self.assertNotIn("星座与神话", self.ask())
        self.restart(NOW + timedelta(days=7))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_unfinished_activity_keeps_its_twelve_hour_head_start_over_a_view(self):
        self.sky()
        self.exchange(0, "我还是没弄懂星座，明天再试。", "先休息吧。", "wait")
        self.restart((NOW + timedelta(days=1)).replace(hour=1))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.at(NOW + timedelta(days=1))
        self.assertIn("星座", self.pulse()["text"])
        self.assertTrue(self.options()[0]["topic"].startswith("接着聊 · "))

    def test_no_accidental_echo_of_a_private_or_quoted_topic_as_new_curiosity(self):
        self.say("我朋友喜欢看星座，今天刚在聊这个。")
        self.night()
        self.assertNotIn("星座", str(self.options()))

    def test_disagreement_does_not_reactivate_a_view_after_its_support_expires(self):
        self.sky()
        self.reply(self.pulse(), "我想到了一个反例。")
        self.restart(NOW + timedelta(days=6))
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()

    def test_only_newly_asked_interest_question_can_get_catalog_context(self):
        self.sky()
        self.pulse()
        request = {"roleId": ROLE, "text": "你喜欢什么？"}
        self.assertIn("星图", self.adapter.stage_context(request))
        for field in ({"attachments": [{"kind": "file"}]}, {"followupId": "another"},
                      {"topicRefId": "old"}, {"text": "你喜欢什么？这件事别记。"}):
            self.assertNotIn("星图", self.adapter.stage_context({**request, **field}))

    def test_a_question_about_one_interest_does_not_resurface_a_different_view(self):
        self.sky()
        self.pulse()
        self.restart(NOW + timedelta(days=1))
        self.assertIn("星座与神话", self.ask("玛修，你对观星怎么看？"))
        self.assertIn("星座与神话", self.ask("你最近喜欢什么？"))
        self.assertIn("星座与神话", self.ask("关于星座，你怎么看？"))
        for question in ("玛修，你对摄影怎么看？", "你对这个杯子怎么看？", "你还记得我喜欢什么吗？",
                         "我喜欢星座，你对这个杯子怎么看？", "我喜欢看星座，关于摄影，你怎么看？",
                         "你对摄影怎么看？我最近在看星座。"):
            with self.subTest(question=question):
                self.assertFalse("星座与神话" in self.ask(question))

    def test_an_interest_query_alone_cannot_become_the_users_preference_or_a_new_view(self):
        self.exchange(-1, "玛修，你最近对摄影感兴趣吗？", "我喜欢摄影里的光影。")
        self.exchange(0, "玛修，你为什么喜欢摄影？", "我还喜欢用摄影表现光影里的层次。")
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.exchange(0, "我最近在学摄影，你喜欢拍照吗？", "我想试试清晨的光线。", "mine")
        self.assertIsNotNone(self.pulse())
        self.assertEqual(["近期交流 · 摄影"], [row["topic"] for row in self.options()])

    def test_asking_mash_what_she_likes_is_not_a_subscription_to_related_clippings(self):
        key = self.clip("interest", "星座与神话")
        self.say("你对星座怎么看？")
        self.assertIsNone(self.pulse())
        self.vote(key, "more")
        offer = self.pulse()
        self.assertEqual(key, offer["topicRefId"])
        self.assertFalse(self.options()[0]["mentioned"])
        self.assertTrue(self.options()[0]["followed"])

    def test_mash_can_answer_a_direct_query_with_a_polite_or_omitted_pronoun(self):
        self.sky()
        self.pulse()
        for question in ("玛修，最近对什么感兴趣呀？", "你最感兴趣的是什么呢？", "想听听你对星座的想法。",
                         "可以告诉我你最近对什么感兴趣吗？"):
            with self.subTest(question=question):
                self.assertTrue("星座与神话" in self.ask(question))

    def test_only_the_users_own_clause_can_supply_a_subject_or_reading_match(self):
        self.clip("interest", "植物与花期")
        sky = self.clip("morning", "星座与神话")
        self.say("我最近喜欢看星座，你喜欢种植物吗？")
        offered = self.pulse()
        self.assertEqual(sky, offered["topicRefId"])
        self.assertEqual(["星座与神话"], [row["topic"] for row in self.options()])

    def test_asking_mash_to_recall_a_preference_does_not_confirm_the_preference(self):
        self.say("你还记得我喜欢摄影吗？")
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())

    def test_a_negative_question_cannot_hide_a_separate_positive_reading_signal(self):
        sky = self.clip("morning", "星座与神话")
        self.say("你不喜欢读书吗？我最近喜欢看星座。")
        self.assertEqual(sky, self.pulse()["topicRefId"])

    def test_a_topic_introducing_a_question_is_part_of_the_question(self):
        self.clip("interest", "植物与花期")
        self.clip("morning", "星座与神话")
        for index, text in enumerate(("关于星座，你怎么看？", "星座，玛修你喜欢吗？", "你平时看星座吗？",
                                      "今天晴天，玛修，最近喜欢看星座吗？")):
            self.exchange(0, text, "我喜欢辨认星图。", f"question{index}")
            with self.subTest(question=text):
                self.assertFalse(self.adapter.topic_candidates(ROLE, NOW))
        self.exchange(0, "我最近在看星座，关于植物，你怎么看？", "我想试试种一盆花。", "mixed")
        self.assertEqual(["星座与神话"], [row.label for row in self.adapter.topic_candidates(ROLE, NOW)])

    def test_asking_whether_mash_dislikes_something_is_not_a_permanent_decline(self):
        self.sky()
        view = self.pulse()
        self.reply(view, "玛修，你不喜欢看星座吗？")
        self.assertIn(view["topicRefId"], self.ledger()["discussed"])
        self.restart(NOW + timedelta(days=1))
        self.assertIn("星座与神话", self.ask("你对观星怎么看？"))

    def test_asking_about_mash_does_not_cancel_or_restore_a_personal_choice(self):
        self.sky()
        self.reply(self.pulse(), "你喜欢看星座吗？我不喜欢。")
        self.assertEqual(["decline"], [row["kind"] for row in self.ledger()["responses"].values()])
        self.restart(NOW + timedelta(days=1))
        self.reply(None, "你还想继续聊星座吗？", stamp=NOW + timedelta(days=1), message="question")
        self.assertEqual(["decline"], [row["kind"] for row in self.ledger()["responses"].values()])
        self.assertNotIn("星座与神话", self.ask())
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1)))

    def test_addressing_mash_by_name_does_not_turn_an_interest_question_into_a_signal(self):
        self.say("玛修，最近喜欢读书吗？")
        self.assertFalse(self.adapter.topic_candidates(ROLE, NOW))

    def test_downgrade_or_deletion_during_view_selection_never_commits_a_choice(self):
        self.sky()

        async def delete(*args, **kwargs):
            self.state.letter("letter.history.delete", {"roleId": ROLE, "letterId": "letter"})
            return "1 thinking serious"

        self.adapter.topic_generator.generate.side_effect = delete
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())
        self.assertNotIn("星图", self.ask())

    def test_declining_during_selection_discards_reading_without_reservation(self):
        key = self.annotated()

        async def discard(*args, **kwargs):
            await self.adapter.dispatch("journal.topic.feedback", {"entryId": key, "choice": "less"}, "req")
            return "1 nod happy"

        self.adapter.topic_generator.generate.side_effect = discard
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.assert_awaited_once()

    def test_opt_out_correction_and_explicit_withdrawal_apply_to_prior_view(self):
        self.sky()
        self.pulse()
        self.adapter.profile = {"memoryCorrections": [{"wrongClaim": "喜欢星图"}]}
        self.assertNotIn("星座与神话", self.ask())
        self.adapter.profile = {}
        self.reply(None, "刚才说的不要记。")
        self.assertNotIn("星座与神话", self.ask())
        self.restart(NOW + timedelta(days=3))
        self.assertIsNone(self.pulse())

    def test_switch_or_delayed_reply_cannot_reinstate_a_view_on_request(self):
        self.sky()
        self.reply(self.pulse(), "换一个话题吧。")
        self.restart(NOW + timedelta(days=1))
        self.assertNotIn("星座与神话", self.ask())
        self.assertIsNone(self.pulse())

    def test_no_views_outside_the_active_opted_in_role(self):
        self.sky()
        self.assertIsNone(self.pulse(dnd=True))
        self.adapter.profile = {"proactivePreferences": {"mode": "off"}}
        self.assertIsNone(self.pulse())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.adapter.profile = {}
        self.pulse()
        self.assertIn("星座与神话", self.ask())
        self.assertEqual("", self.adapter.stage_context({"roleId": "other", "text": "你喜欢什么？"}))
        self.adapter.profile = {"proactivePreferences": {"mode": "off"}}
        self.assertNotIn("星座与神话", self.ask())
        self.adapter.profile = {}
        self.adapter.topic_generator = None
        self.assertNotIn("星座与神话", self.ask())

    def test_queue_expiry_skip_and_unsafe_output_cannot_create_spoken_views(self):
        self.sky()
        self.adapter.topic_generator.generate.return_value = "SKIP"
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.return_value = "1 nod happy\n前辈，我昨天读到你的私人文件，星图在哪里？"
        self.adapter.client.request.return_value = {"outcome": "queued_cue"}
        body = self.pulse()
        self.assertIsNotNone(body)
        self.assertNotIn("私人文件", body["text"])
        self.assertNotIn("星座与神话", self.ask())
        self.adapter.policy.ack(ROLE, body["proactiveId"], "expired", NOW)
        self.restart(NOW + timedelta(days=1))
        self.assertNotIn("星座与神话", self.ask())
        self.assertEqual(body["topicRefId"], self.pulse()["topicRefId"])

    def test_counterexample_reopens_the_view_but_does_not_make_mash_agree_or_dislike(self):
        self.sky()
        body = self.pulse()
        first = self.options()[0]["topic"].split(" · ")[-1]
        self.reply(body, "我不太认同，有个反例，换一种角度也许会不同。")
        self.assertIn(body["topicRefId"], self.ledger()["discussed"])
        self.restart(NOW + timedelta(days=1))
        self.assertIn("再想想", self.ask())
        self.assertIsNone(self.pulse())
        self.restart(NOW + timedelta(days=3))
        other = self.pulse()
        self.assertIsNotNone(other)
        row = self.options()[0]
        self.assertTrue(row["topic"].startswith("再想想 · 星座与神话 · "))
        self.assertNotEqual(first, row["topic"].split(" · ")[-1])
        self.assertNotEqual(body["topicRefId"], other["topicRefId"])
        self.assertNotRegex(other["text"], "你说得对|听你的|已经证实|你错了")
        self.assertIn("再想", other["text"])
        self.assertIn(first, other["text"])
        self.assertNotIn("反例", str(row))
        self.assertIn(other["text"].removeprefix("前辈，").split("。")[0], self.ask())

    def test_a_counterexample_does_not_erase_the_first_linked_answer_behind_a_view(self):
        self.say("今天写到这里。")
        self.adapter.topic_generator.generate.return_value = "2 nod happy"
        curiosity = self.night()
        self.assertIn("星图", curiosity["text"])
        self.reply(curiosity, "我认得最亮的几颗。", message="initial", stamp=NOW.replace(hour=18, minute=42),
                   response="我想把最亮的几颗连进星图。")
        self.exchange(1, "今天还想聊聊星座。", "我想从星图上找到几颗熟悉的亮星。")
        self.restart(NOW + timedelta(days=2))
        view = self.pulse()
        self.assertEqual(["想法 · 星座与神话 · 星图"], [row["topic"] for row in self.options()])
        self.reply(view, "我有个反例，换个角度呢？", message="counter", stamp=NOW + timedelta(days=2, minutes=1))
        self.restart(NOW + timedelta(days=3))
        self.assertIn("有不同意见", self.ask())
        self.assertIsNone(self.pulse())
        self.restart(NOW + timedelta(days=5))
        revised = self.pulse()
        self.assertEqual(["再想想 · 星座与神话 · 传说"], [row["topic"] for row in self.options()])
        self.assertNotIn("最亮", revised["text"])
        self.assertNotIn("最亮", json.dumps(self.ledger(), ensure_ascii=False))
        self.restart(NOW + timedelta(days=7))
        self.assertNotIn("星座与神话", self.ask())

    def test_a_linked_answer_cannot_lend_its_opaque_reference_to_an_unrelated_exchange(self):
        self.say("今天写到这里。")
        self.adapter.topic_generator.generate.return_value = "2 nod happy"
        self.night()
        # No topic link. A plausible answer in the same letter is not enough.
        self.reply(None, "我认得最亮的几颗。", stamp=NOW.replace(hour=18, minute=42),
                   response="我想把最亮的几颗连进星图。")
        self.exchange(1, "今天还想聊聊星座。", "我想从星图上找到几颗熟悉的亮星。")
        self.restart(NOW + timedelta(days=2))
        self.assertFalse(any(t.source == "想法" for t in self.adapter.topic_candidates(ROLE, NOW + timedelta(days=2))))

    def test_each_reconsideration_keeps_both_angles_and_stays_in_the_local_catalog(self):
        for label, angles in interests._ANGLES.items():
            for side in (0, 1):
                with self.subTest(label=label, side=side):
                    option = interests._proposal(ROLE, label, side, "再想想", 3, True, False)
                    text = interests.share(option, "")
                    self.assertLessEqual(len(text), 92)
                    self.assertEqual(1, text.count("？"))
                    for angle in angles:
                        self.assertIn(angle[0], text.split("。")[0])
                    self.assertNotRegex(text, "我错了|你说得对|你一定|资料|曾经|你喜欢的是")

    def test_dislike_or_correction_suppresses_recall_and_reinvitation(self):
        self.sky()
        self.reply(self.pulse(), "以后别再问这个话题了。")
        self.restart(NOW + timedelta(days=3))
        self.assertIsNone(self.pulse())
        self.assertNotIn("星座与神话", self.ask())
        self.assertFalse(self.ledger().get("discussed"))

    def test_correction_and_deleted_letters_retract_the_basis_for_a_view(self):
        self.sky()
        self.pulse()
        self.assertIn("星座与神话", self.ask())
        self.adapter.profile = {"memoryCorrections":[{"action":"delete","wrongClaim":"我喜欢星座"}]}
        self.assertNotIn("星座与神话", self.ask())
        self.adapter.profile = {}
        self.state.letter("letter.history.delete", {"roleId": ROLE, "letterId":"letter"})
        self.assertNotIn("星座与神话", self.ask())

    def test_missing_activity_skipped_evening_and_quiet_request_keep_the_model_idle(self):
        self.assertIsNone(self.night())
        self.say("今天想安静一会儿。")
        self.assertIsNone(self.night())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())
