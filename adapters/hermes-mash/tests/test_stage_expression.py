import inspect
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from hermes_mash import mcp_server
from hermes_mash.delivery import Delivery
from hermes_mash.state import Fault


def immediate(coroutine):
    try:
        coroutine.send(None)
    except StopIteration as done:
        return done.value
    raise AssertionError("Unexpected external I/O")


class ExpressionTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.run = {"id": "run_" + "a" * 32, "letter": "one", "role": "official.mash.paladin"}
        self.persona = {"roleId": self.run["role"], "actions": ["thinking", "present_prop", "nod"],
                        "emotions": ["happy"]}
        self.state = SimpleNamespace(persona=lambda role: self.persona)
        self.calls = []
        self.response = {"accepted": True, "outcome": "partial", "body": True, "face": False,
                         "symbol": True, "unknown": "discard"}

    async def request(self, method, route, payload):
        self.calls.append((method, route, payload))
        return self.response

    def lease(self, actions=("thinking",), **kwargs):
        return Delivery(self.root, self.run, dict(roleId=self.run["role"], letterId=self.run["letter"]),
                        expression_actions=actions, **kwargs)

    def express(self, action="thinking", emotion="happy"):
        return immediate(mcp_server.express_turn(self.root, self, self.state, self.run["id"], action, emotion))

    def test_bound_role_letter_and_partial_draw(self):
        with self.lease():
            receipt = self.express()
        method, path, data = self.calls[0]
        self.assertEqual(("POST", "/v1/stage/perform"), (method, path))
        self.assertEqual((self.run["role"], "one", self.run["id"]),
                         (data["roleId"], data["expressionLetter"], data["expressionRun"]))
        self.assertEqual(("thinking", "happy"), (data["actionId"], data["emotion"]))
        self.assertEqual({"accepted": True, "outcome": "partial", "body": True, "face": False,
                          "symbol": True}, receipt)

    def test_nod_requires_active_binding_and_matching_persona(self):
        self.response = {"accepted": True, "outcome": "rendered", "body": True}
        with self.lease(("greet_proactive", "thinking", "nod", "present_prop")):
            self.assertEqual("rendered", self.express("nod", None)["outcome"])
            self.persona["actions"].remove("nod")
            with self.assertRaises(Fault):
                self.express("nod", None)
        self.assertEqual(["nod"], [data["actionId"] for _, _, data in self.calls])

    def test_missing_or_closed_lease_and_file_only_turn_denied(self):
        with self.assertRaises(Fault):
            self.express()
        with self.lease(None):
            with self.assertRaises(Fault):
                self.express()
        with self.assertRaises(Fault):
            self.express()
        self.assertFalse(self.calls)

    def test_reply_voice_is_an_optional_id_bound_to_the_same_letter_and_turn(self):
        def choose(clip, run=None):
            return immediate(mcp_server.express_turn(self.root, self, self.state, run or self.run["id"],
                                                     "nod", "happy", voice_id=clip))

        with self.lease(("nod",), dialogue_voices=("D02", "D20")):
            for value in ("D01", "D05", "D21", "d02", "M22", "D02 ", "../D02", "D02.wav", "", ["D02"]):
                with self.subTest(value=value), self.assertRaises(Fault):
                    choose(value)
            with self.assertRaises(Fault):
                choose("D02", "run_" + "b"*32)
            self.assertEqual("partial", choose("D02")["outcome"])
            self.express("nod")
        with self.assertRaises(Fault):
            choose("D02")
        with self.lease(("nod",)), self.assertRaises(Fault):
            choose("D02")
        self.assertEqual(2, len(self.calls))
        request = self.calls[0][2]
        self.assertEqual(("D02", "nod", "happy", self.run["id"], "one"),
                         tuple(request[k] for k in ("dialogueVoice", "actionId", "emotion",
                                                    "expressionRun", "expressionLetter")))
        self.assertNotIn("speech", request)
        self.assertNotIn("dialogueVoice", self.calls[1][2])

    def test_only_observed_actions_and_published_emotions(self):
        with self.lease():
            for action, emotion in [("present_prop", None), ("nod", None), ("idle", None),
                                    (None, "unknown"), (None, None)]:
                with self.assertRaises(Fault):
                    self.express(action, emotion)
            self.persona["roleId"] = "other"
            with self.assertRaises(Fault):
                self.express()
        self.assertFalse(self.calls)

    def test_emotion_only_and_old_or_malformed_host_cannot_claim_a_draw(self):
        with self.lease(()):
            for response in [{"accepted": True}, {"accepted": True, "outcome": "rendered"},
                             {"accepted": True, "face": "yes", "outcome": "rendered"}]:
                self.response = response
                self.assertEqual("unconfirmed", self.express(None)["outcome"])
            self.response = {"accepted": True, "outcome": "rendered", "face": True, "symbol": False}
            self.assertEqual("rendered", self.express(None)["outcome"])
            self.response = {"accepted": False, "reason": "busy", "outcome": "rejected"}
            self.assertEqual("busy", self.express(None)["reason"])

    def test_action_only_and_interrupted_requests_never_invent_a_face(self):
        with self.lease():
            self.response = {"accepted": True, "body": False, "face": True, "outcome": "substituted"}
            self.assertEqual({"accepted": True, "outcome": "substituted", "body": False},
                             self.express(emotion=None))
            self.response = {"accepted": True, "outcome": "interrupted", "reason": "preempted"}
            self.assertEqual(self.response, self.express())
            self.response = {"accepted": False, "outcome": "rendered", "reason": "arbitrary"}
            self.assertEqual({"accepted": False, "outcome": "rejected"}, self.express())
            self.response = {}
            with self.assertRaises(Fault):
                self.express()

    def test_run_is_required_only_by_personal_mcp(self):
        for personal, patrol in [(True, False), (False, False), (True, True)]:
            registered = {}
            def register(fn):
                registered[fn.__name__] = fn
                return fn
            server = SimpleNamespace(tool=lambda: register)
            with patch.object(mcp_server, "MCPServer", lambda name: server):
                mcp_server.make_server(self.root, self.state, "official.mash", personal=personal, patrol=patrol)
            args = list(inspect.signature(registered["stage_express"]).parameters)
            self.assertEqual(["run", "action_id", "emotion"] if personal and not patrol else
                             ["action_id", "emotion", "look_at", "posture"], args)
