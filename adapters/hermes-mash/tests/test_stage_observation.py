import json
from pathlib import Path
from tempfile import TemporaryDirectory
import time
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from hermes_mash.adapter import Adapter
from hermes_mash.delivery import active_binding, directory
from hermes_mash.personal import PersonalAdapter
from hermes_mash.state import Fault


class Intercepted(BaseException):
    """Stop before any network request."""


class ObservationTests(unittest.TestCase):
    def request(self, *, personal=True, linked=False, overrides=None, role="official.mash.paladin", managed=False,
                run_id="run_" + "b" * 32, catalog=None, text="test"):
        async def immediate(fn, *args):
            return fn(*args)

        async def noop(*args):
            pass

        real_time = time.time

        def capture(**kwargs):
            self.body = kwargs["body"]
            self.expression_binding = None
            if managed:
                with patch("time.time", real_time):
                    folder = directory(adapter.root, run["id"])
                    self.assertEqual((role, "letter"), active_binding(folder, run["id"]))
                    try:
                        self.expression_binding = active_binding(folder, run["id"], expression=True)
                    except Fault:
                        pass
            raise Intercepted()

        gateway = SimpleNamespace(run=capture)
        route = SimpleNamespace(role=role, topic="topic", session="original", verify=noop, gateway=gateway)
        state = SimpleNamespace(entries=lambda _: [], corrections=lambda _: [], bind_brief=lambda *a: None,
                                letter=lambda *a: {"turns": []})
        cls = PersonalAdapter if personal else Adapter
        temporary = TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        adapter = cls(None, Path(temporary.name), state, gateway, {}, None, brief_route=route)
        adapter.client = SimpleNamespace(command=noop)
        adapter.role = role
        adapter.persona = {"roleId": role, "actions": ["thinking", "nod"], "emotions": ["happy"]}
        if catalog:
            adapter.persona.update(catalog)
        adapter.prepare_input = lambda *a: "test"
        payload = {"clientMessageId": "msg", "roleId": role, "letterId": "letter",
                   "mainChannelId": "channel", "text": text}
        if overrides is not None:
            payload["stageObservation"] = {
                "schema": 1, "roleId": role, "sampledAtMs": 100000, "activity": "idle",
                "reason": "rest", "posture": "standing", "emotion": "happy", "availability": "idle",
                "supportedActions": ["thinking", "greet_proactive"], **overrides,
            }
        letter = {"updatedAtUtc": "0", "turns": []}
        if linked:
            letter.update(briefTopicId="topic", sessionId="original")
        run = {"id": "run", "role": role, "letter": "letter"}
        if managed:
            run["id"] = run_id
            payload["acceptDeliveries"] = True
        with patch("time.time", return_value=101), patch("asyncio.to_thread", immediate):
            with self.assertRaises(Intercepted):
                adapter.turn(run, payload, letter).send(None)
        return self.body

    def test_optional_tool_only_for_managed_idle_ordinary_letters(self):
        for overrides, managed, linked, expected in [
                ({}, True, False, True), (None, True, False, False), ({}, False, False, False),
                ({"availability": "quiet"}, True, False, False), ({}, True, True, False),
                ({"sampledAtMs": 1}, True, False, False)]:
            body = self.request(overrides=overrides, managed=managed, linked=linked)
            self.assertEqual(expected, "stage_express" in body.get("instructions", ""))
            self.assertEqual(("official.mash.paladin", "letter", ["thinking"]) if expected else None,
                             self.expression_binding)

    def test_dialogue_menu_offers_only_verified_voices_with_a_silent_default(self):
        ids = [f"D{i:02d}" for i in range(1,21) if i != 5]
        body = self.request(overrides={"dialogueVoices": ids, "emotion":"neutral"},
                            managed=True, text="我很期待一起看海")
        system = body["instructions"]
        self.assertIn("voice_id", system)
        self.assertIn('"voice_id":"D04"', system)
        self.assertIn("D02", system)
        self.assertNotIn("D05", system)
        for code in ids:
            self.assertIn(code, system)
        self.assertEqual("test", body["input"])
        subset = self.request(overrides={"dialogueVoices":["D11"]}, managed=True)["instructions"]
        self.assertIn("D11", subset)
        self.assertNotIn("D02", subset)
        self.assertNotIn("D01", subset)

    def test_missing_unsafe_or_quiet_dialogue_never_advertises_speech(self):
        for value in [None, [], "D02", ["D02","D02"], ["D05"], ["M22"], ["D00"],
                      ["D02","inject"], ["D01","D21"], [["D04"]]]:
            system = self.request(overrides={"dialogueVoices":value}, managed=True)["instructions"]
            self.assertIn("stage_express",system)
            self.assertNotIn("voice_id",system)
            self.assertNotIn("inject",system)
        for extra in ({"availability":"quiet"}, {"invitationSelected":True}, {"sampledAtMs":1},
                      {"availability":"focus"}):
            system = self.request(overrides={"dialogueVoices":["D02"], **extra},managed=True)["instructions"]
            self.assertNotIn("voice_id",system)
        for message in ("不用出声，文字回复就好", "我正在开会", "别朗读了", "请保持安静",
                        "开会中", "请只回我文字", "这次不要说日语", "别再念给我听了"):
            system = self.request(overrides={"dialogueVoices":["D02"]}, managed=True, text=message)["instructions"]
            self.assertNotIn("voice_id",system)

    def snapshot(self, **kw):
        body = self.request(**kw)
        self.assertEqual("test", body["input"])
        blocks = [json.loads(line)["stageObservation"] for line in body.get("instructions", "").splitlines()
                  if line.startswith('{"stageObservation":')]
        self.assertLessEqual(len(blocks), 1)
        return blocks[0] if blocks else None

    def test_only_active_persona_intersection_reaches_instructions(self):
        snapshot = self.snapshot(overrides={"extra": "never_forward"})
        self.assertIsNotNone(snapshot)
        self.assertEqual(["thinking"], snapshot["supportedActions"])
        self.assertEqual(("standing", "rest", "happy"),
                         (snapshot["posture"], snapshot["reason"], snapshot["emotion"]))
        self.assertNotIn("extra", snapshot)
        self.assertNotIn("sampledAtMs", snapshot)
        self.assertNotIn("roleId", snapshot)

    def test_v5_nod_keeps_the_current_letter_and_observed_actions(self):
        snapshot = self.snapshot(managed=True, overrides={
            "supportedActions": ["greet_proactive", "thinking", "nod"], "invitationSelected": True,
        })
        self.assertIsNotNone(snapshot)
        self.assertTrue(snapshot["invitationSelected"])
        self.assertEqual(["nod", "thinking"], snapshot["supportedActions"])
        self.assertEqual(("official.mash.paladin", "letter", ["nod", "thinking"]), self.expression_binding)

    def test_prior_receipt_reduces_repeated_examples_without_changing_the_actual_lease(self):
        end = dict(actionId="nod", emotion="happy", outcome="completed", reason="settled",
                   body=True, face=True, untrusted="never_forward")
        overrides = dict(lastExpression=end, supportedActions=["thinking", "nod"], emotion="neutral")
        body = self.request(managed=True, overrides=overrides, catalog={"emotions": ["happy", "shy", "serious"]})
        self.assertEqual(("official.mash.paladin", "letter", ["nod", "thinking"]), self.expression_binding)
        self.assertEqual("test", body["input"])
        instructions = body["instructions"]
        self.assertNotIn("never_forward", instructions)
        snapshot, = [json.loads(line)["stageObservation"] for line in instructions.splitlines()
                     if line.startswith('{"stageObservation":')]
        end.pop("untrusted")
        self.assertEqual(end, snapshot["lastExpression"])
        choices = [json.loads(line)["calls"][0]["arguments"] for line in instructions.splitlines()
                   if line.startswith('{"calls":')]
        self.assertTrue(any(c.get("action_id") == "thinking" for c in choices))
        self.assertTrue(any(c.get("action_id") is None and c["emotion"] == "shy" for c in choices))
        self.assertFalse(any(c.get("action_id") == "nod" or c["emotion"] == "happy" for c in choices))
        self.assertNotIn("lastExpression", self.request(overrides=overrides).get("instructions", ""))
        self.assertNotIn("lastExpression", self.request(managed=True, linked=True, overrides=overrides)
                         .get("instructions", ""))

    def test_incomplete_or_interrupted_playback_does_not_imply_full_success(self):
        for end in [
            dict(actionId="nod", emotion="happy", outcome="partial", reason="settled", body=True, face=False),
            dict(emotion="happy", outcome="substituted", reason="settled", face=False),
            dict(actionId="nod", outcome="interrupted", reason="preempted"),
            dict(actionId="thinking", outcome="unconfirmed", reason="timeout"),
            dict(actionId="thinking", outcome="unconfirmed", reason="gap"),
        ]:
            with self.subTest(outcome=end["outcome"]):
                view = self.snapshot(managed=True, overrides={"lastExpression": end})
                self.assertEqual(end, view["lastExpression"])

    def test_malformed_terminal_evidence_cannot_inject_prompts_or_expand_capabilities(self):
        end = dict(actionId="nod", emotion="happy", outcome="completed", reason="settled", body=True, face=True)
        for bad in [[], {}, dict(end, actionId="another"), dict(end, actionId="greet_proactive"),
                    dict(end, emotion="shy"), dict(end, reason=["settled"]), dict(end, outcome="unknown"),
                    dict(end, reason="text"), dict(end, body=1), dict(end, face=False),
                    dict(end, outcome="partial"), dict(end, outcome="interrupted", reason="busy"),
                    dict(outcome="unconfirmed", reason="timeout"),
                    dict(emotion="happy", outcome="completed", reason="settled", body=True, face=True)]:
            with self.subTest(fields=type(bad)):
                view = self.snapshot(managed=True, overrides={"lastExpression": bad})
                self.assertNotIn("lastExpression", view)
                self.assertEqual(["thinking"], view["supportedActions"])
        self.assertIsNone(self.snapshot(managed=True, overrides={"sampledAtMs": 0, "lastExpression": end}))

    def test_a_repeated_soft_cue_cannot_restore_a_tool_reminder(self):
        from hermes_mash.observation import stage_context
        previous = dict(emotion="happy", outcome="completed", reason="settled", face=True)
        view = dict(schema=1, roleId="official.mash", activity="idle", availability="idle", reason="rest",
                    posture="standing", sampledAtMs=100, supportedActions=["nod"], emotion="neutral",
                    lastExpression=previous)
        persona = dict(roleId="official.mash", actions=["nod"], emotions=["happy", "shy"])
        tone = SimpleNamespace(kind="light", note="soft", face="happy", depth=1)
        delivery = SimpleNamespace(run_id="run_" + "d" * 32, expression_actions=["nod"])
        context = stage_context(view, persona, 110, delivery, tone=tone)
        self.assertIn("soft", context)
        self.assertNotIn("stage_express", context)
        self.assertNotIn(delivery.run_id, context)
        previous.update(outcome="interrupted", reason="busy", face=None)
        fresh = stage_context(view, persona, 110, delivery, tone=tone)
        self.assertIn(delivery.run_id, fresh)
        self.assertNotIn('"action_id"', fresh)
        self.assertEqual(1, fresh.count('{"calls":'))

    def test_same_letter_refreshes_tool_arguments_only_in_current_instructions(self):
        previous = None
        for marker in ("c", "d"):
            turn = "run_" + marker * 32
            body = self.request(managed=True, overrides={"supportedActions": ["nod"]}, run_id=turn)
            self.assertEqual("test", body["input"])
            self.assertTrue("mcp__mash_desk_kit__stage_express" in body["instructions"])
            bindings = [json.loads(line)["stage_express"] for line in body["instructions"].splitlines()
                        if line.startswith('{"stage_express":')]
            self.assertEqual([{"run": turn}], bindings)
            if previous:
                self.assertNotIn(previous, body["instructions"])
            previous = turn

    def test_unrecognized_action_invalidates_the_entire_observation(self):
        self.assertIsNone(self.snapshot(managed=True, overrides={"supportedActions": ["nod", "unknown"]}))
        self.assertIsNone(self.expression_binding)

    def test_natural_reactions_are_independent_calls_for_the_latest_turn_only(self):
        actions = ["greet_proactive", "thinking", "nod"]
        catalog = {"actions": actions, "emotions": ["happy", "shy", "serious", "sleepy", "surprised"]}
        for letter in ("a", "b"):
            run = "run_" + letter * 32
            body = self.request(managed=True, overrides={"supportedActions": actions}, catalog=catalog, run_id=run)
            instructions = body["instructions"]
            self.assertTrue(instructions.rindex("stageObservation") > instructions.rindex("deliver_file"))
            choices = set()
            for line in instructions.splitlines():
                if not line.startswith('{"calls":'):
                    continue
                call, = json.loads(line)["calls"]
                self.assertEqual("mcp__mash_desk_kit__stage_express", call["name"])
                args = call["arguments"]
                self.assertEqual(run, args.pop("run"))
                self.assertLessEqual(args.keys(), {"action_id", "emotion"})
                choices.add((args.get("action_id"), args.get("emotion")))
            self.assertTrue({("greet_proactive", "happy"), ("nod", "shy"), ("nod", "happy"),
                             ("thinking", "serious"), (None, "surprised")} <= choices)
            self.assertEqual("test", body["input"])

    def test_choice_templates_never_expand_the_lease_or_emotion_catalog(self):
        text = self.request(managed=True, overrides={"supportedActions": ["greet_proactive"]})["instructions"]
        arguments = [json.loads(line)["calls"][0]["arguments"] for line in text.splitlines()
                     if line.startswith('{"calls":')]
        self.assertTrue(arguments)
        self.assertTrue(all("action_id" not in a and a["emotion"] == "happy" for a in arguments))
        for data in (None, {"availability": "quiet"}, {"availability": "focus"}, {"availability": "busy"},
                     {"availability": "reduced"}, {"sampledAtMs": 1}):
            text = self.request(managed=True, overrides=data)["instructions"]
            self.assertFalse('{"calls":' in text)

    def test_invitation_busy_and_quiet_never_expose_actions(self):
        for reason in ("awaiting_input", "invitation"):
            snapshot = self.snapshot(overrides={"reason": reason, "activity": "holding_letter", "availability": "busy"})
            self.assertIsNotNone(snapshot)
            self.assertEqual(reason, snapshot["reason"])
            self.assertEqual([], snapshot["supportedActions"])
        self.assertEqual([], self.snapshot(overrides={"availability": "quiet"})["supportedActions"])

    def test_invalid_stale_and_cross_role_snapshots_are_omitted(self):
        for data in ({"roleId": "other"}, {"sampledAtMs": 1}, {"sampledAtMs": 999000},
                     {"schema": True}, {"reason": "free text"}, {"emotion": []},
                     {"posture": "private"}, {"availability": None}, {"supportedActions": ["thinking"] * 99},
                     {"supportedActions": [{}]}, {"activity": "fake"}, {"invitationSelected": "true"}):
            with self.subTest(values=list(data)):
                self.assertIsNone(self.snapshot(overrides=data))

    def test_selected_invitation_is_a_separate_event_from_current_pose(self):
        observation = self.snapshot(overrides={"invitationSelected": True})
        self.assertTrue(observation.get("invitationSelected"))
        self.assertEqual("idle", observation["activity"])
        self.assertNotIn("read", observation)
        self.assertNotIn("approved", observation)

    def test_standard_legacy_and_original_brief_sessions_unchanged(self):
        self.assertIsNone(self.snapshot(personal=False, overrides={}))
        self.assertIsNone(self.snapshot())
        self.assertEqual({"input": "test", "session_id": "original"},
                         self.request(linked=True, overrides={}))
