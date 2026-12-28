"""Model readiness is an advisory observation, not an admission check."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace
import unittest
from unittest.mock import Mock, patch

from hermes_mash import personal


def local_config(url="http://127.0.0.1:39001/v1"):
    return {"model": {"provider": "custom:desk"},
            "custom_providers": [{"name": "other", "base_url": "http://127.0.0.1:39002/v1"},
                                 {"name": "desk", "base_url": url}]}


class ReadinessTests(unittest.TestCase):
    def test_only_the_selected_unambiguous_local_endpoint_is_considered(self):
        self.assertEqual(39001, personal.local_model_port(local_config()))
        for config in (None, {}, {"model": "other"}, {"model": []},
                       dict(local_config(), model={"provider": "custom:unknown"}),
                       dict(local_config(), custom_providers=local_config()["custom_providers"] * 2),
                       dict(local_config(), model={"provider": "custom:desk", "base_url": "https://example.org"}),
                       dict(local_config(), fallback_providers=["other"]),
                       dict(local_config(), custom_providers={}),
                       dict(local_config(), model={"provider": "local"})):
            self.assertIsNone(personal.local_model_port(config))
        for url in ("http://example.org:39001/v1", "http://127.0.0.1:99999/v1", "http://127.0.0.1/v1",
                    "http://localhost:39001/v1", "http://127.0.0.1:39001@host/v1",
                    "http://127.0.0.1:39001/v1?x=y", "http://127.0.0.1:39001/other",
                    "http://[broken", "http://127.0.0.1:0", None, 42):
            with self.subTest(url=url):
                self.assertIsNone(personal.local_model_port(local_config(url)))

    def test_only_a_missing_listener_can_set_the_hint(self):
        def listener(host, port=39001, status="LISTEN"):
            return SimpleNamespace(status=status, laddr=(host, port))

        sockets = Mock()
        table = SimpleNamespace(net_connections=sockets, CONN_LISTEN="LISTEN", Error=OSError)
        with patch("hermes_mash.personal.native_config", return_value=local_config()), \
                patch.dict("sys.modules", {"psutil": table}):
            sockets.return_value = [listener("127.0.0.1", 39002), listener("127.0.0.1", status="ESTABLISHED")]
            self.assertTrue(personal.local_model_missing())
            for host in ("127.0.0.1", "0.0.0.0", "::"):
                sockets.return_value = [listener(host)]
                self.assertFalse(personal.local_model_missing())
            for error in (PermissionError(), RuntimeError("GetExtendedTcpTable failed")):
                sockets.side_effect = error
                self.assertFalse(personal.local_model_missing())
        with patch("hermes_mash.personal.native_config", side_effect=OSError()):
            self.assertFalse(personal.local_model_missing())
        with patch("hermes_mash.personal.native_config", return_value=local_config()), \
                patch.dict("sys.modules", {"psutil": None}):
            self.assertFalse(personal.local_model_missing())


class ReadinessTurnTests(unittest.IsolatedAsyncioTestCase):
    async def test_advisory_stays_out_of_letters_and_model_requests_and_never_blocks_recovery(self):
        role = "official.mash.paladin"
        sent, events = [], []

        async def stream(**kw):
            sent.append(kw["body"])
            yield "run.completed", {"output": "ack", "session_id": "test_session"}

        async def record(event, data):
            events.append((event, data))

        with TemporaryDirectory() as folder:
            root = Path(folder)
            state = personal.PersonalState(root / "mash-data")
            state.bootstrap(role, "channel", "letter")
            adapter = personal.PersonalAdapter(None, root, state, SimpleNamespace(run=stream), {}, None)
            adapter.role, adapter.persona = role, {"roleId": role}
            adapter.client = SimpleNamespace(command=record)
            adapter.model_missing = Mock(side_effect=[True, False, TimeoutError()])
            for i, expected_hint in enumerate((True, False, False)):
                payload = dict(roleId=role, mainChannelId="channel", letterId="letter",
                               clientMessageId=f"msg_{i}", text="fixture", acceptDeliveries=True)
                await adapter.turn(dict(id="run_" + str(i) * 32, role=role, letter="letter"), payload,
                                   state.active(role, "channel", "letter"))
                self.assertEqual(["turn.started", "turn.delta", "turn.completed"], [t for t, _ in events])
                self.assertEqual(expected_hint, events[0][1].get("localModelMissingAtStart") is True)
                self.assertNotIn("localModelMissingAtStart", json.dumps(events[1:]))
                events.clear()
            self.assertEqual(3, len(sent))
            saved = state.active(role, "channel", "letter")
            self.assertEqual(6, len(saved["turns"]))
            self.assertNotIn("localModelMissingAtStart", json.dumps([sent, saved]))
