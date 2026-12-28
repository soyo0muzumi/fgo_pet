"""Personal invitation pacing with a synthetic clock, Stage and selector."""
from datetime import timedelta
from unittest import TestCase
from unittest.mock import AsyncMock, patch

from test_personal_topics import NOW, ROLE, TopicContinuityFixture


class PersonalCadenceTests(TopicContinuityFixture, TestCase):
    def write(self, stamp, text, name):
        with patch("hermes_mash.state.utcnow", return_value=stamp.isoformat()):
            self.state.record_turn({"roleId": ROLE, "letterId": "letter"}, name, text, "收到。", [])

    def interests(self, *names):
        self.adapter.profile = {"confirmedPreferences": [{"text": f"我喜欢{name}。"} for name in names]}

    def dismiss(self, proposal, stamp):
        self.adapter.policy.ack(ROLE, proposal["proactiveId"], "ignored", stamp + timedelta(seconds=30))

    def scheduled(self, when, n, answer="SKIP", window=None):
        self.at(when)
        self.adapter.topic_generator.generate.return_value = answer
        self.adapter.client.request.reset_mock()
        payload = {"pulseId": f"pls_{n:032x}", "roleId": ROLE, "trigger": "idle_resumed",
                   "context": {"opportunity": window} if window else {}, "dnd": {"active": False}}
        with patch.object(self.adapter, "spawn", side_effect=self.run_local):
            self.run_local(self.adapter.dispatch("ambient.pulse", payload, f"event_{n}"))
        if self.adapter.client.request.await_count:
            return self.adapter.client.request.await_args.args[2]

    def test_quiet_today_survives_other_turns_and_restart_across_personal_opportunities(self):
        start = NOW.replace(hour=8)
        self.write(start, "今天想安静一会儿，请不要主动找我。", "quiet")
        self.write(start + timedelta(minutes=5), "我最近在练吉他。", "later")
        self.restart(start + timedelta(minutes=6))
        for hour, trigger, window in ((9, "day_started", None), (12, "idle_resumed", "lunch"),
                                      (14, "focus_done", None), (16, "idle_resumed", None),
                                      (18, "idle_resumed", "evening")):
            with self.subTest(hour=hour):
                self.at(NOW.replace(hour=hour))
                self.assertIsNone(self.pulse(trigger, window))
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger())
        self.restart(start + timedelta(days=1))
        self.assertIsNotNone(self.pulse("day_started"))

    def test_explicit_reopening_and_ordinary_reply_are_different(self):
        self.write(NOW - timedelta(minutes=10), "今天先别打扰我了。", "quiet")
        self.write(NOW - timedelta(minutes=5), "我看了一部电影。", "other")
        self.assertIsNone(self.pulse("focus_done"))
        self.write(NOW, "我忙完了，现在可以主动找我聊天了。", "ready")
        self.assertIsNotNone(self.pulse("focus_done"))
        self.assertFalse(self.ledger().get("responses"))

    def test_explicit_reopening_cannot_shorten_an_existing_delivery_cooldown(self):
        self.assertIsNotNone(self.pulse("focus_done"))
        self.write(NOW + timedelta(minutes=2), "今天先别打扰我。", "pause")
        self.write(NOW + timedelta(minutes=6), "现在可以主动找我了。", "resume")
        self.restart(NOW + timedelta(minutes=59))
        self.assertIsNone(self.pulse("focus_done"))
        self.assertEqual(1, self.ledger()["count"])
        self.at(NOW + timedelta(minutes=60))
        self.assertIsNotNone(self.pulse("focus_done"))
        self.assertEqual(2, self.ledger()["count"])

    def test_quiet_request_during_selection_cancels_an_earlier_invitation(self):
        self.interests("摄影")

        async def quiet(*args, **kwargs):
            self.write(NOW, "今天别主动找我了。", "quiet")
            self.write(NOW, "我的问题已经问完了。", "later")
            return "1 nod happy"

        self.adapter.topic_generator.generate.side_effect = quiet
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())

    def test_quoted_quiet_text_cannot_disable_the_day(self):
        self.write(NOW, "朋友说今天想安静一会儿。", "other")
        self.interests("摄影")
        self.assertIsNotNone(self.pulse())

    def test_negated_quiet_and_quoted_reopening_are_not_direct_instructions(self):
        self.write(NOW, "我今天不想安静地发呆，还是聊点什么吧。", "normal")
        self.interests("摄影")
        self.assertIsNotNone(self.pulse())
        tomorrow = NOW + timedelta(days=1)
        self.write(tomorrow, "今天请先别打扰我。", "quiet")
        self.write(tomorrow, "朋友说现在可以主动找我聊天。", "quote")
        self.restart(tomorrow)
        self.assertIsNone(self.pulse("focus_done"))

    def test_brief_quiet_request_expires_when_user_returns_to_conversation(self):
        self.write(NOW, "我想安静一会儿。", "quiet")
        self.assertIsNone(self.pulse("focus_done"))
        self.write(NOW, "现在忙完了，继续聊聊摄影吧。", "normal")
        self.assertIn("照片", self.pulse()["text"])

    def test_unprompted_busy_message_suspends_care_and_selection_for_one_cooldown(self):
        self.say("我在开会，晚点再聊。")
        self.restart(NOW + timedelta(minutes=55))
        self.interests("摄影")
        self.assertIsNone(self.pulse("focus_done"))
        self.assertIsNone(self.pulse())
        self.assertFalse(self.ledger())
        self.adapter.topic_generator.generate.assert_not_awaited()
        self.at(NOW + timedelta(minutes=60))
        self.assertIsNotNone(self.pulse())

    def test_unprompted_busy_is_cancelled_by_a_new_exchange(self):
        self.write(NOW, "我这会儿有点忙。", "busy")
        self.assertIsNone(self.pulse("focus_done"))
        self.write(NOW, "忙完了，今天想聊聊摄影。", "back")
        self.assertIn("照片", self.pulse()["text"])

    def test_busy_in_a_story_or_topic_specific_deferral_is_not_a_quiet_request(self):
        for i, text in enumerate(("开会时突然想到一个办法。", "我在开会时总会记笔记。",
                                  "朋友说他在开会，晚点再聊。", "吉他晚点再聊，先说摄影。", "现在没有在忙。")):
            with self.subTest(i=i):
                stamp = NOW + timedelta(days=i)
                self.write(stamp, text, str(i))
                self.restart(stamp)
                self.assertIsNotNone(self.pulse("focus_done"))

    def test_more_ways_of_asking_for_a_quiet_day(self):
        for i, text in enumerate(("今天不想被打扰。", "今天请勿打扰。", "今天先别给我发消息。",
                                  "今天不要再来打扰我。", "今天勿扰。")):
            with self.subTest(i=i):
                stamp = NOW + timedelta(days=i)
                self.write(stamp, text, str(i))
                self.restart(stamp)
                self.assertIsNone(self.pulse("focus_done"))

    def test_not_disturbing_other_people_cannot_silence_mash(self):
        self.say("今天别打扰其他同事。")
        self.assertIsNotNone(self.pulse("focus_done"))

    def test_quiet_about_one_subject_still_allows_another(self):
        self.interests("吉他", "摄影")
        self.write(NOW, "今天先别聊吉他，我想谈谈摄影。", "filter")
        body = self.pulse()
        self.assertIsNotNone(body)
        self.assertIn("照片", body["text"])
        self.assertNotIn("吉他", str(self.adapter.topic_generator.generate.await_args.args[1]))

    def test_named_quiet_day_is_neither_interest_nor_a_week_long_veto(self):
        self.interests("吉他", "摄影")
        for i, phrase in enumerate(("今天别主动聊吉他", "今天先别聊吉他", "今天不要主动问我吉他",
                                    "吉他今天请先别提了", "今天别主动找我聊吉他")):
            with self.subTest(i=i):
                stamp = NOW + timedelta(days=i)
                self.write(stamp, phrase + "，我想谈谈摄影。", f"filter{i}")
                today = self.adapter.topic_candidates(ROLE, stamp)
                self.assertEqual(["摄影"], [t.label for t in today or ()])
                tomorrow = self.adapter.topic_candidates(ROLE, stamp + timedelta(days=1))
                guitar = [t for t in tomorrow if t.label == "吉他"]
                self.assertEqual(["兴趣"], [t.source for t in guitar])
        self.assertFalse(self.ledger())

    def test_a_pause_alone_never_creates_a_fresh_interest(self):
        self.write(NOW, "今天别主动聊吉他。", "only")
        self.assertEqual([], self.adapter.topic_candidates(ROLE, NOW))
        self.assertEqual([], self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1)))

    def test_explicit_subject_resume_and_separate_opt_out_survive_scoped_quiet(self):
        self.interests("吉他", "摄影")
        self.write(NOW, "今天别主动聊吉他。我不喜欢摄影。", "first")
        self.assertEqual([], self.adapter.topic_candidates(ROLE, NOW))
        stamp = NOW + timedelta(minutes=5)
        self.write(stamp, "现在又想聊吉他了。", "second")
        for at in (stamp, stamp + timedelta(days=1)):
            self.assertEqual(["吉他"], [t.label for t in self.adapter.topic_candidates(ROLE, at)])

    def test_a_named_pause_covers_related_reading_with_or_without_the_selector(self):
        key = self.clip()
        self.vote(key, "more")
        self.write(NOW, "今天别主动问我 Blender 的事情。", "filter")
        for generator in (self.adapter.topic_generator, None):
            self.adapter.topic_generator = generator
            self.assertEqual([], self.adapter.topic_candidates(ROLE, NOW))
            after = self.adapter.topic_candidates(ROLE, NOW + timedelta(days=1))
            self.assertIn(key, [t.entry_id for t in after])
            self.assertFalse(next(t for t in after if t.entry_id == key).mentioned)

    def test_a_pause_is_not_a_reason_to_read_about_the_subject_tomorrow(self):
        self.clip()
        self.write(NOW, "今天别主动提 Blender 了。", "filter")
        tomorrow = NOW + timedelta(days=1)
        self.assertEqual([], self.adapter.topic_candidates(ROLE, tomorrow))
        self.write(tomorrow, "还想继续聊 Blender。", "ready")
        self.assertTrue(self.adapter.topic_candidates(ROLE, tomorrow)[0].mentioned)

    def test_negated_reopening_after_explicit_quiet_is_not_permission(self):
        self.write(NOW, "今天不要主动找我。", "quiet")
        self.write(NOW, "先不要恢复主动邀请。", "still")
        self.assertIsNone(self.pulse("focus_done"))

    def test_user_can_change_their_mind_in_the_same_message(self):
        self.write(NOW, "我刚才说今天别打扰我，现在可以主动找我聊了。", "changed")
        self.assertIsNotNone(self.pulse("focus_done"))

    def test_dismissed_unshown_queue_does_not_penalize_a_topic(self):
        for day in range(4):
            stamp = NOW + timedelta(days=day)
            self.restart(stamp)
            self.interests("散步")
            self.adapter.client.request.return_value = {"outcome": "queued_cue"}
            body = self.pulse()
            self.assertIsNotNone(body)
            self.dismiss(body, stamp)
            self.assertNotIn("sharedOn", self.ledger()["proposals"][body["proactiveId"]])

    def test_muted_even_if_topic_selection_is_not_configured(self):
        self.say("今天不要再打扰我。")
        self.adapter.topic_generator = None
        self.assertIsNone(self.pulse("focus_done"))
        self.assertFalse(self.ledger())

    def test_dismissed_topic_yields_to_a_fresh_topic_and_recovers_after_a_break(self):
        self.interests("摄影", "散步")
        first = self.pulse()
        self.dismiss(first, NOW)
        self.assertIn("照片", first["text"])
        tomorrow = NOW + timedelta(days=1)
        self.restart(tomorrow)
        self.interests("摄影", "散步")
        second = self.pulse()
        self.assertIn("散步", str(self.adapter.topic_generator.generate.await_args.args[1]["candidates"][0]))
        self.assertNotEqual(first["topicRefId"], second["topicRefId"])
        self.assertFalse(self.ledger().get("responses"))
        self.assertFalse(self.ledger().get("discussed"))

    def test_three_dismissals_pause_unchanged_signal_but_do_not_create_a_dislike(self):
        for day in range(3):
            stamp = NOW + timedelta(days=day)
            self.restart(stamp)
            self.interests("摄影")
            self.dismiss(self.pulse(), stamp)
        for day in (3, 5, 6):
            self.restart(NOW + timedelta(days=day))
            self.interests("摄影")
            self.assertIsNone(self.pulse())
            self.adapter.topic_generator.generate.assert_not_awaited()
        self.assertFalse(self.ledger().get("responses"))
        self.assertFalse(self.ledger().get("discussed"))
        self.restart(NOW + timedelta(days=7))
        self.interests("摄影")
        self.assertIn("照片", self.pulse()["text"])

    def test_a_new_user_initiative_can_reopen_the_subject_earlier(self):
        for day in range(3):
            stamp = NOW + timedelta(days=day)
            self.restart(stamp)
            self.interests("摄影")
            self.dismiss(self.pulse(), stamp)
        later = NOW + timedelta(days=3)
        self.restart(later)
        self.interests("摄影")
        self.write(later, "今天我想聊聊摄影。", "fresh")
        self.assertIn("照片", self.pulse()["text"])
        self.assertIn("近期交流", str(self.adapter.topic_generator.generate.await_args.args[1]))

    def test_rotating_two_ignored_subjects_does_not_bypass_backoff(self):
        keys = []
        for day in range(7):
            stamp = NOW + timedelta(days=day)
            self.restart(stamp)
            self.interests("摄影", "散步")
            body = self.pulse()
            if day >= 3:
                self.assertIsNone(body)
                self.adapter.topic_generator.generate.assert_not_awaited()
            else:
                self.dismiss(body, stamp)
                keys.append(body["topicRefId"])
        self.assertEqual(2, len(set(keys)))
        self.interests("摄影", "散步", "吉他")
        self.assertIn("吉他", self.pulse()["text"])
        self.assertFalse(self.ledger().get("discussed"))
        self.assertFalse(self.ledger().get("responses"))

    def test_four_weeks_of_queued_invitations_with_daily_restart_and_duplicate_ack(self):
        # One return per day. Always pick the first of two unchanged interests.
        series = []
        for day in range(28):
            stamp = NOW + timedelta(days=day)
            self.restart(stamp)
            self.interests("摄影", "散步")
            self.adapter.client.request.return_value = {"outcome": "queued_cue"}
            body = self.scheduled(stamp, day, "1 nod happy")
            series.append(body["topicRefId"] if body else None)
            if not body:
                self.adapter.topic_generator.generate.assert_not_awaited()
                continue
            self.assertEqual(("nod", "happy"), (body["actionId"], body["emotion"]))
            for offset, status in ((2, "spoken"), (32, "ignored"), (33, "ignored")):
                payload = {"roleId": ROLE, "proactiveId": body["proactiveId"], "outcome": status}
                with patch("hermes_mash.adapter.datetime") as clock:
                    clock.now.return_value.astimezone.return_value = stamp + timedelta(seconds=offset)
                    self.run_local(self.adapter.dispatch("ambient.proactive_ack", payload, f"ack_{day}_{offset}"))
            self.assertEqual(1, self.ledger()["ignored"])
        self.assertEqual(16, series.count(None))
        for i in range(len(series) - 6):
            shown = [key for key in series[i:i + 7] if key]
            self.assertEqual(3, len(shown))
            self.assertEqual(2, len(set(shown)))
        self.assertFalse(self.ledger().get("discussed"))
        self.assertFalse(self.ledger().get("responses"))
        self.assertFalse(self.state.entries(ROLE))

    def test_never_count_multiple_dismissals_on_one_date_as_several_days(self):
        self.interests("摄影", "散步", "吉他")
        for hour in (8, 12, 16):
            stamp = NOW.replace(hour=hour)
            self.at(stamp)
            self.dismiss(self.pulse(), stamp)
        self.assertEqual(3, self.ledger()["ignored"])
        self.restart(NOW + timedelta(days=1))
        self.interests("摄影", "散步", "吉他")
        self.assertIsNotNone(self.pulse())

    def test_expired_queued_cues_and_read_but_unanswered_do_not_count_as_dismissals(self):
        for day, outcome in enumerate(("queued_cue", "spoken", "queued_cue", "spoken", "queued_cue")):
            stamp = NOW + timedelta(days=day)
            self.restart(stamp)
            self.interests("摄影")
            self.adapter.client.request.return_value = {"outcome": outcome}
            body = self.pulse()
            self.assertIsNotNone(body)
            if outcome == "queued_cue":
                self.adapter.policy.ack(ROLE, body["proactiveId"], "expired", stamp + timedelta(minutes=30))
        self.assertFalse(self.ledger().get("discussed"))

    def test_identical_idle_opportunities_use_only_one_selection_per_cooldown(self):
        self.interests("摄影")
        for n in range(10):
            self.assertIsNone(self.scheduled(NOW + timedelta(minutes=6*n), n))
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.assertFalse(self.ledger())
        self.assertIsNotNone(self.scheduled(NOW + timedelta(hours=1), 11, "1 nod happy"))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)

    def test_missing_or_bad_pulse_ids_use_the_numbered_stage_request(self):
        self.interests("摄影")
        self.adapter.topic_generator.generate.return_value = "SKIP"
        with patch.object(self.adapter, "spawn", side_effect=self.run_local):
            for i, value in enumerate((None, "x" * 129, ["wrong"], "bad id", "")):
                self.at(NOW + timedelta(minutes=6 * i))
                payload = {"roleId": ROLE, "trigger": "idle_resumed", "dnd": {"active": False}}
                if value is not None:
                    payload["pulseId"] = value
                self.run_local(self.adapter.dispatch("ambient.pulse", payload, f"event_{i}"))
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.assertFalse(self.ledger())

    def test_unavailable_selector_and_bad_format_are_not_hot_retried(self):
        self.interests("摄影")
        for n in range(3):
            self.assertIsNone(self.scheduled(NOW + timedelta(minutes=6*n), n, None))
        self.adapter.topic_generator.generate.assert_awaited_once()
        self.interests("散步")
        for n in (3, 4, 5):
            self.assertIsNone(self.scheduled(NOW + timedelta(minutes=6*n), n, "1 nod thinking"))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)
        self.assertFalse(self.ledger())

    def test_new_candidates_can_be_reconsidered_independently(self):
        self.interests("摄影")
        self.assertIsNone(self.scheduled(NOW, 1))
        self.interests("摄影", "吉他")
        self.assertIsNotNone(self.scheduled(NOW + timedelta(minutes=6), 2, "1 thinking serious"))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)

    def test_evening_and_new_letter_activity_are_separate_opportunities(self):
        self.interests("摄影")
        self.write(NOW, "事情有进展了。", "early")
        self.assertIsNone(self.scheduled(NOW.replace(hour=17), 1))
        self.assertIsNone(self.scheduled(NOW.replace(hour=17, minute=48), 2))
        self.assertEqual(1, self.adapter.topic_generator.generate.await_count)
        self.write(NOW.replace(hour=17, minute=50), "回来了。", "later")
        self.assertIsNone(self.scheduled(NOW.replace(hour=17, minute=54), 3))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)
        self.assertIsNotNone(self.scheduled(NOW.replace(hour=18), 4, "1 nod happy", window="evening"))
        self.assertEqual(3, self.adapter.topic_generator.generate.await_count)

    def test_same_event_cannot_be_replayed_after_eligibility_changes(self):
        self.interests("摄影")
        self.assertIsNone(self.scheduled(NOW, 11))
        self.interests("吉他")
        self.assertIsNone(self.scheduled(NOW + timedelta(minutes=6), 11, "1 nod happy"))
        self.assertIsNotNone(self.scheduled(NOW + timedelta(minutes=7), 12, "1 nod happy"))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)

    def test_an_interleaved_evening_does_not_erase_the_idle_return_cooldown(self):
        self.interests("摄影")
        self.say("这封信就写到这里。")
        self.assertIsNone(self.scheduled(NOW.replace(hour=17, minute=55), 1))
        self.assertIsNone(self.scheduled(NOW.replace(hour=18, minute=3), 2, window="evening"))
        self.assertIsNone(self.scheduled(NOW.replace(hour=18, minute=10), 3, "1 nod happy"))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)
        self.assertFalse(self.ledger())

    def test_a_quiet_request_during_activity_lookup_blocks_the_plain_evening_greeting(self):
        self.adapter.topic_generator = None
        stamp = NOW.replace(hour=18)
        self.at(stamp)

        async def activity(*args):
            self.write(stamp, "今天别主动来找我了。", "quiet")
            return {"todayMinutes": 20, "completedToday": []}

        with patch("hermes_mash.personal.activity", side_effect=activity):
            self.assertIsNone(self.pulse(window="evening"))
        self.assertFalse(self.ledger())

    def test_new_connection_resets_transient_attempts_but_does_not_reset_real_budget(self):
        self.interests("摄影")
        self.assertIsNone(self.scheduled(NOW, 1))
        self.adapter.client = AsyncMock()
        self.adapter.client.request.return_value = {"outcome": "spoken"}
        self.assertIsNotNone(self.scheduled(NOW + timedelta(minutes=6), 2, "1 nod happy"))
        self.adapter.client = AsyncMock()
        self.assertIsNone(self.scheduled(NOW + timedelta(minutes=12), 3, "1 nod happy"))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)
        self.assertEqual(1, self.ledger()["count"])

    def test_same_client_switching_context_does_not_store_private_text_or_call_in_a_loop(self):
        self.interests("吉他")
        self.say("最近想学吉他，fixture-private。")
        self.assertIsNone(self.scheduled(NOW, 1))
        self.interests("散步")
        self.assertIsNone(self.scheduled(NOW + timedelta(minutes=6), 2))
        self.interests("吉他")
        self.assertIsNone(self.scheduled(NOW + timedelta(minutes=12), 3))
        self.assertEqual(2, self.adapter.topic_generator.generate.await_count)
        self.assertFalse(self.ledger())
        self.assertNotIn("fixture-private", str(self.adapter.topic_generator.generate.await_args_list))
