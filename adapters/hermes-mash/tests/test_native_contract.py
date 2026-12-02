"""Read-only upstream contract probes using the installed Hermes runtime and synthetic data."""

from datetime import datetime, timedelta
import sys
from types import ModuleType, SimpleNamespace
from unittest.mock import patch

import pytest

from hermes_mash.patrol import install_cron


def test_native_runs_accept_ephemeral_instructions_and_explicit_history():
    source = pytest.importorskip("gateway.platforms.api_server_runs")
    api = pytest.importorskip("gateway.platforms.api_server")
    history = [{"role": "user", "content": "Synthetic historical user"},
               {"role": "assistant", "content": "Synthetic historical reply"}]
    result = source._resolve_conversation_history(None, {"session_id": "fixture-sid",
        "instructions": "Synthetic override", "conversation_history": history},
        "new turn", _openai_error=api._openai_error)
    assert result == (history, "Synthetic override", None, None)
    http_routes = {route[1] for _, route in api._CAPABILITY_ENDPOINTS}
    assert "/v1/runs" in http_routes
    assert not any("compact" in route or "compress" in route for route in http_routes)


def test_native_gateway_applies_zero_tools_when_constructing_agent(tmp_path, monkeypatch):
    api = pytest.importorskip("gateway.platforms.api_server")
    model_tools = pytest.importorskip("model_tools")
    from gateway.config import PlatformConfig

    monkeypatch.setenv("HERMES_HOME", str(tmp_path))
    profile_config = {"platform_toolsets": {"api_server": []}, "mcp_servers": {"fixture": {"enabled": True}}}
    runner = ModuleType("gateway.run")
    runner._checkpoint_agent_kwargs = lambda _: {}
    runner._current_max_iterations = lambda: 1
    runner._resolve_runtime_agent_kwargs = lambda: {"model": "fixture"}
    runner._resolve_gateway_model = lambda: "fixture"
    runner._load_gateway_config = lambda: profile_config
    runner._gateway_runner_ref = lambda: None
    runner.GatewayRunner = SimpleNamespace(_load_reasoning_config=lambda _: None, _load_fallback_model=lambda: None)
    captured = {}

    def fake_agent(**kwargs):
        captured.update(kwargs)
        return SimpleNamespace()

    agent_module = ModuleType("run_agent")
    agent_module.AIAgent = fake_agent
    monkeypatch.setitem(sys.modules, "gateway.run", runner)
    monkeypatch.setitem(sys.modules, "run_agent", agent_module)
    adapter = api.APIServerAdapter(PlatformConfig(enabled=True, extra={"key": "synthetic-wp5"}))
    monkeypatch.setattr(adapter, "_ensure_store", lambda: None)
    adapter._create_agent(ephemeral_system_prompt="synthetic zero-tool fixture")
    assert captured["enabled_toolsets"] == [] and captured["max_iterations"] == 1
    assert model_tools.get_tool_definitions(enabled_toolsets=captured["enabled_toolsets"], quiet_mode=True) == []


def test_native_cron_missed_0900_fires_once_in_isolated_profile(tmp_path, monkeypatch):
    import sys

    jobs = pytest.importorskip("cron.jobs")
    from hermes_constants import get_hermes_home
    from hermes_time import now
    monkeypatch.setenv("HERMES_HOME", str(tmp_path))
    assert get_hermes_home() == tmp_path
    with jobs.use_cron_store(tmp_path / "cron"):
        install_cron(tmp_path, {})
        install_cron(tmp_path, {})
        rows = jobs.load_jobs()
        assert len(rows) == 2
        job = next(row for row in rows if row["name"] == "mash-desk-kit-patrol")
        assert job["interpreter"] == sys.executable
        assert job["schedule"]["expr"] == "0 9 * * *" and job["catch_up"] is True
        today = now().replace(hour=14, minute=0, second=0, microsecond=0)
        job["next_run_at"] = (today - timedelta(hours=5)).isoformat()
        jobs.save_jobs(rows)
        with patch.object(jobs, "_hermes_now", return_value=today):
            due = jobs.get_due_jobs()
            assert [row["id"] for row in due] == [job["id"]]
            assert jobs.mark_job_run(job["id"], success=True)
            assert jobs.get_due_jobs() == []
    assert (tmp_path / "scripts" / "mash-desk-kit-patrol.py").is_file()
