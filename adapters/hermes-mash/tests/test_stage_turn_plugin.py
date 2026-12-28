import copy
from importlib.util import module_from_spec, spec_from_file_location
from pathlib import Path
from types import SimpleNamespace
import unittest
from unittest.mock import patch


path = Path(__file__).parents[1] / "plugins" / "mash-stage-turn" / "__init__.py"
spec = spec_from_file_location("stage_turn_test", path)
plugin = module_from_spec(spec)
spec.loader.exec_module(plugin)


class TurnPluginTests(unittest.TestCase):
    session = "mash_" + "1" * 32
    current = "run_" + "b" * 32
    stale = "run_" + "a" * 32

    def request(self):
        return {"messages": [
            {"role": "system", "content": 'test\n{"stage_express":{"run":"' + self.current + '"}}\nend'},
            {"role": "user", "content": "old"},
            {"role": "assistant", "content": self.stale},
            {"role": "user", "content": "hello"},
        ], "tools": [{"name": "unchanged"}]}

    def apply(self, body, **options):
        return plugin.augment(body, **{"session_id": self.session, "platform": "api_server", **options})

    def test_only_current_provider_copy_changes(self):
        body = self.request()
        original = copy.deepcopy(body)
        result = self.apply(body)
        wire = result["request"]
        self.assertEqual(body, original)
        self.assertEqual(wire["messages"][:-1], original["messages"][:-1])
        self.assertEqual(wire["tools"], original["tools"])
        text = wire["messages"][-1]["content"]
        self.assertTrue(text.startswith("hello"))
        self.assertIn(self.current, text)
        self.assertNotIn(self.stale, text)
        self.assertIsNone(self.apply(wire))

    def test_user_text_and_history_never_supply_the_binding(self):
        body = self.request()
        messages = body["messages"]
        marker = messages[0]["content"]
        messages[-1]["content"] = marker
        for system in ("", marker * 2, marker.replace(self.current, "run_short")):
            messages[0]["content"] = system
            self.assertIsNone(self.apply(body))

    def test_no_other_platform_session_or_completed_tool_call(self):
        body = self.request()
        self.assertIsNone(self.apply(body, platform="cli"))
        self.assertIsNone(self.apply(body, session_id="other"))
        body["messages"].append({"role": "tool", "content": "done"})
        self.assertIsNone(self.apply(body))

    def test_does_not_change_attachments(self):
        body = self.request()
        parts = [{"type": "image_url", "image_url": {"url": "test"}}, {"type": "text", "text": "hello"}]
        body["messages"][-1]["content"] = parts
        wire = self.apply(body)["request"]["messages"][-1]["content"]
        self.assertEqual(parts, wire[:-1])
        self.assertIn(self.current, wire[-1]["text"])
        self.assertEqual(len(parts), 2)

    def test_registers_only_request_middleware(self):
        registrations = {}
        plugin.register(type("Context", (), {"register_middleware": registrations.__setitem__})())
        self.assertEqual(["llm_request"], list(registrations))

    def test_callback_requires_the_mash_profiles_own_plugin(self):
        profile = path.resolve().parent / "profiles" / "mash"
        constants = SimpleNamespace(get_hermes_home=lambda: profile)
        with patch.dict("sys.modules", {"hermes_constants": constants}):
            for home, enabled in ((profile, True), (profile.parent / "other", False),
                                  (profile / "nested" / "mash", False)):
                installed = home / "plugins" / "mash-stage-turn" / "__init__.py"
                with self.subTest(home=home), patch.object(plugin, "__file__", str(installed)):
                    result = plugin._scoped_request(
                        request=self.request(), platform="api_server", session_id=self.session)
                    self.assertEqual(enabled, result is not None)
            other = profile.parent / "other"
            constants.get_hermes_home = lambda: other
            with patch.object(plugin, "__file__", str(other / "plugins" / "mash-stage-turn" / "__init__.py")):
                self.assertIsNone(plugin._scoped_request(
                    request=self.request(), platform="api_server", session_id=self.session))
