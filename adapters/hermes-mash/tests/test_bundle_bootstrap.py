from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import importlib.util
import os
from pathlib import Path
import sys
import threading
import types

import pytest


BOOTSTRAP_PATH = Path(__file__).resolve().parents[3] / "tools" / "scripts" / "mash-hermes" / "mash_bundle_bootstrap.py"


def load_bootstrap(monkeypatch):
    hermes_cli = types.ModuleType("hermes_cli")
    hermes_cli_config = types.ModuleType("hermes_cli.config")
    hermes_cli_config.save_config = lambda *_args, **_kwargs: None
    hermes_cli_config.get_env_value_prefer_dotenv = lambda name: None
    hermes_cli_auth = types.ModuleType("hermes_cli.auth")
    hermes_cli_auth.PROVIDER_REGISTRY = {}
    monkeypatch.setitem(sys.modules, "hermes_cli", hermes_cli)
    monkeypatch.setitem(sys.modules, "hermes_cli.config", hermes_cli_config)
    monkeypatch.setitem(sys.modules, "hermes_cli.auth", hermes_cli_auth)

    try:
        import hermes_mash.__main__  # noqa: F401
    except ModuleNotFoundError:
        pkg = types.ModuleType("hermes_mash")
        main_mod = types.ModuleType("hermes_mash.__main__")
        main_mod.run = lambda *_a, **_k: None
        patrol_mod = types.ModuleType("hermes_mash.patrol")
        patrol_mod.install_cron = lambda *_a, **_k: None
        settings_mod = types.ModuleType("hermes_mash.settings")
        settings_mod.hermes_home = lambda: Path(os.environ.get("HERMES_HOME", str(Path.cwd())))
        settings_mod.native_config = lambda: {}
        settings_mod.settings = lambda cfg: cfg.get("plugins", {}).get("entries", {}).get("hermes-mash", {}).get("config", {})
        stage_mod = types.ModuleType("hermes_mash.stage")
        stage_mod.audit = lambda *_a, **_k: None
        soul_mod = types.ModuleType("hermes_mash.soul")
        soul_mod.ensure_soul_file = lambda *_a, **_k: False
        for name, mod in (
            ("hermes_mash", pkg),
            ("hermes_mash.__main__", main_mod),
            ("hermes_mash.patrol", patrol_mod),
            ("hermes_mash.settings", settings_mod),
            ("hermes_mash.stage", stage_mod),
            ("hermes_mash.soul", soul_mod),
        ):
            monkeypatch.setitem(sys.modules, name, mod)

    spec = importlib.util.spec_from_file_location("mash_bundle_bootstrap_under_test", BOOTSTRAP_PATH)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def test_prepare_generation_isolates_lock_dir_and_multiplex_flag(tmp_path, monkeypatch):
    bootstrap = load_bootstrap(monkeypatch)
    home = tmp_path / "hermes"
    home.mkdir()
    monkeypatch.setenv("HERMES_HOME", str(home))
    monkeypatch.setenv("PYTHONPYCACHEPREFIX", str(home / ".pycache"))
    monkeypatch.setenv("PYTHONDONTWRITEBYTECODE", "1")
    monkeypatch.setenv("OPENAI_API_KEY", "fixture-secret")

    env = bootstrap.prepare_generation(
        {
            "plugins": {"entries": {"hermes-mash": {"config": {"generation_profile": bootstrap.MANAGED_PROFILE}}}},
            "model": {"provider": "custom", "default": "fixture-model", "base_url": "http://127.0.0.1:9999/v1"},
        },
        primary_port=18642,
    )

    assert env is not None
    expected_folder = home / "profiles" / bootstrap.MANAGED_PROFILE
    assert env["HERMES_HOME"] == str(expected_folder)
    assert env["HERMES_GATEWAY_LOCK_DIR"] == str(expected_folder / "gateway-locks")
    assert env["GATEWAY_MULTIPLEX_PROFILES"] == "false"
    assert env["PYTHONPYCACHEPREFIX"] == str(home / ".pycache")
    assert "PYTHONDONTWRITEBYTECODE" not in env


def test_supervise_skips_gateways_when_unconfigured_then_waits_for_health_before_adapter(tmp_path, monkeypatch):
    bootstrap = load_bootstrap(monkeypatch)
    home = tmp_path / "hermes"
    home.mkdir()
    config_file = home / "config.yaml"
    config_file.write_text("model: null\n", encoding="utf-8")

    state = {"configured": False, "slept": 0}
    spawns = []

    class HealthHandler(BaseHTTPRequestHandler):
        def log_message(self, *_args):
            pass

        def do_GET(self):
            if self.headers.get("Authorization") == "Bearer test-key" and self.path == "/health/detailed":
                self.send_response(200)
                self.end_headers()
                self.wfile.write(
                    b'{"status":"ok","gateway_state":"running","platforms":{"api_server":{"state":"connected"}}}'
                )
            elif self.headers.get("Authorization") == "Bearer test-key" and self.path == "/health":
                self.send_response(200)
                self.end_headers()
                self.wfile.write(b'{"status":"ok"}')
            else:
                self.send_response(404)
                self.end_headers()

    server = ThreadingHTTPServer(("127.0.0.1", 0), HealthHandler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()

    try:
        monkeypatch.setenv("HERMES_HOME", str(home))
        monkeypatch.setenv("MASH_BUNDLE_GATEWAY_PORT", str(server.server_port))
        monkeypatch.setenv("MASH_BUNDLE_GATEWAY_KEY", "test-key")
        monkeypatch.setattr(bootstrap, "hermes_home", lambda: home)
        monkeypatch.setattr(bootstrap, "install", lambda _cfg: None)
        monkeypatch.setattr(bootstrap, "audit", lambda *_a, **_k: None)

        def fake_native_config():
            if not state["configured"]:
                return {"plugins": {"entries": {"hermes-mash": {"config": {}}}}}
            return {
                "plugins": {"entries": {"hermes-mash": {"config": {"generation_profile": bootstrap.MANAGED_PROFILE}}}},
                "model": {"provider": "custom", "default": "fixture-model", "base_url": "http://127.0.0.1:9999/v1"},
            }

        monkeypatch.setattr(bootstrap, "native_config", fake_native_config)

        class FakeProc:
            def __init__(self, cmd, env):
                self.cmd = cmd
                self.env = env
                self.pid = len(spawns) + 100
                self._poll = None

            def poll(self):
                return self._poll

            def terminate(self):
                self._poll = 0

            def wait(self, timeout=None):
                self._poll = 0
                return 0

        def fake_popen(cmd, env=None):
            spawns.append((cmd, env or {}))
            if cmd[-2:] == ["gateway", "run"] and env and "mash-bundle-generation" in env.get("HERMES_HOME", ""):
                raise KeyboardInterrupt
            return FakeProc(cmd, env or {})

        monkeypatch.setattr(bootstrap.subprocess, "Popen", fake_popen)
        monkeypatch.setattr(bootstrap, "stop_processes", lambda _children: None)

        def fake_sleep(_seconds):
            state["slept"] += 1
            if not state["configured"]:
                assert spawns == []
                state["configured"] = True
                config_file.write_text("model:\n  default: fixture-model\n", encoding="utf-8")

        monkeypatch.setattr(bootstrap.time, "sleep", fake_sleep)

        bootstrap.supervise()

        assert len(spawns) == 3
        primary_cmd, primary_env = spawns[0]
        adapter_cmd, _ = spawns[1]
        gen_cmd, gen_env = spawns[2]
        assert primary_cmd[-2:] == ["gateway", "run"]
        assert primary_env["HERMES_GATEWAY_LOCK_DIR"] == str(home / "gateway-locks")
        assert primary_env["GATEWAY_MULTIPLEX_PROFILES"] == "false"
        assert adapter_cmd[-1] == "run"
        assert gen_cmd[-2:] == ["gateway", "run"]
        assert gen_env["HERMES_GATEWAY_LOCK_DIR"] == str(home / "profiles" / bootstrap.MANAGED_PROFILE / "gateway-locks")
        assert gen_env["GATEWAY_MULTIPLEX_PROFILES"] == "false"
    finally:
        server.shutdown()
        server.server_close()


def test_has_configured_provider_detects_oauth_and_dotenv(tmp_path, monkeypatch):
    import json

    bootstrap = load_bootstrap(monkeypatch)
    home = tmp_path / "hermes"
    home.mkdir()

    assert bootstrap.has_configured_provider(home, {"model": None}) is False

    auth_file = home / "auth.json"
    auth_file.write_text(json.dumps({"active_provider": None, "providers": {}}), encoding="utf-8")
    assert bootstrap.has_configured_provider(home, {}) is False

    auth_file.write_text(
        json.dumps({"active_provider": "openai-codex", "providers": {"openai-codex": {"tokens": {}}}}),
        encoding="utf-8",
    )
    assert bootstrap.has_configured_provider(home, {"model": None}) is True

    auth_file.unlink()
    env_file = home / ".env"
    env_file.write_text("# comment\nOPENAI_API_KEY=\nAPI_SERVER_KEY=local\n", encoding="utf-8")
    assert bootstrap.has_configured_provider(home, {}) is False

    env_file.write_text("OPENAI_API_KEY=sk-fixture\n", encoding="utf-8")
    assert bootstrap.has_configured_provider(home, {"model": None}) is True


def test_supervise_starts_primary_and_adapter_on_oauth_auth_json_without_model_key(tmp_path, monkeypatch):
    import json

    bootstrap = load_bootstrap(monkeypatch)
    home = tmp_path / "hermes"
    home.mkdir()
    (home / "config.yaml").write_text("model: null\n", encoding="utf-8")

    state = {"oauth_saved": False, "sleeps": 0}
    spawns = []

    class HealthHandler(BaseHTTPRequestHandler):
        def log_message(self, *_args):
            pass

        def do_GET(self):
            if self.headers.get("Authorization") == "Bearer test-key" and self.path == "/health/detailed":
                self.send_response(200)
                self.end_headers()
                self.wfile.write(
                    b'{"status":"ok","gateway_state":"running","platforms":{"api_server":{"state":"connected"}}}'
                )
            else:
                self.send_response(404)
                self.end_headers()

    server = ThreadingHTTPServer(("127.0.0.1", 0), HealthHandler)
    thread = threading.Thread(target=server.serve_forever, daemon=True)
    thread.start()

    try:
        monkeypatch.setenv("HERMES_HOME", str(home))
        monkeypatch.setenv("MASH_BUNDLE_GATEWAY_PORT", str(server.server_port))
        monkeypatch.setenv("MASH_BUNDLE_GATEWAY_KEY", "test-key")
        monkeypatch.setattr(bootstrap, "hermes_home", lambda: home)
        monkeypatch.setattr(bootstrap, "install", lambda _cfg: None)
        monkeypatch.setattr(bootstrap, "audit", lambda *_a, **_k: None)
        monkeypatch.setattr(
            bootstrap,
            "native_config",
            lambda: {"plugins": {"entries": {"hermes-mash": {"config": {"generation_profile": bootstrap.MANAGED_PROFILE}}}}, "model": None},
        )

        class FakeProc:
            def __init__(self, cmd, env):
                self.cmd = cmd
                self.env = env
                self.pid = len(spawns) + 200
                self._poll = None

            def poll(self):
                return self._poll

            def terminate(self):
                self._poll = 0

            def wait(self, timeout=None):
                self._poll = 0
                return 0

        monkeypatch.setattr(
            bootstrap.subprocess,
            "Popen",
            lambda cmd, env=None: spawns.append((cmd, env or {})) or FakeProc(cmd, env or {}),
        )
        monkeypatch.setattr(bootstrap, "stop_processes", lambda _children: None)

        def fake_sleep(_seconds):
            state["sleeps"] += 1
            if not state["oauth_saved"]:
                assert spawns == []
                state["oauth_saved"] = True
                (home / "auth.json").write_text(
                    json.dumps({"active_provider": "openai-codex", "providers": {"openai-codex": {"tokens": {}}}}),
                    encoding="utf-8",
                )
            elif len(spawns) >= 2:
                raise KeyboardInterrupt

        monkeypatch.setattr(bootstrap.time, "sleep", fake_sleep)

        bootstrap.supervise()

        assert len(spawns) == 2
        assert spawns[0][0][-2:] == ["gateway", "run"]
        assert spawns[1][0][-1] == "run"
    finally:
        server.shutdown()
        server.server_close()
