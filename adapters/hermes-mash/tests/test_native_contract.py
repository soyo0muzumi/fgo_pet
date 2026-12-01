"""Read-only upstream contract probes using the installed Hermes runtime and synthetic data."""

from datetime import datetime, timedelta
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
