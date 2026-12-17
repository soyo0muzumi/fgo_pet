"""Offline cross-entry checks. No real profile, scheduler or transport."""
import asyncio
from datetime import datetime, timezone
from unittest.mock import AsyncMock, Mock

from hermes_mash import generation, patrol, personal, settings
from hermes_mash.state import State

ROLE = "official.mash"
NOW = datetime(2026, 12, 7, 22, 30, tzinfo=timezone.utc)
FACTS = {"todayMinutes": 25, "completedToday": []}


def test_standard_and_personal_use_same_writer_with_separate_roots(tmp_path, monkeypatch):
    standard = tmp_path / "standard"
    desktop = tmp_path / "desktop"
    desktop.mkdir()
    local = personal.PersonalState(desktop / "mash-data")
    monkeypatch.setattr(settings, "native_config", lambda: {})
    monkeypatch.setattr(settings, "settings", lambda _: {"generation_profile": "standard-writer"})
    monkeypatch.setattr(settings, "gateway_config", lambda _: ("http://127.0.0.1:8642", "fixture"))
    monkeypatch.setattr(settings, "data_root", lambda: standard)
    monkeypatch.setattr(patrol, "cron_now", lambda: NOW)
    monkeypatch.setattr(patrol, "stage_root", lambda: tmp_path)
    monkeypatch.setattr(patrol, "StageClient", lambda *_: AsyncMock())
    for module in (personal, patrol):
        monkeypatch.setattr(module, "activity", AsyncMock(return_value=FACTS))
    calls = []

    async def generate(self, instructions, context, *, limit):
        calls.append((self.name, instructions, context["date"]))
        return self.name

    monkeypatch.setattr(generation.Generator, "generate", generate)
    gateway = Mock(base="http://127.0.0.1:8642/p/mash", headers={"Authorization": "Bearer fixture"})
    config = {"patrol": {"generation_profile": "patrol-only"}}
    monkeypatch.setattr(personal, "native_config", lambda: {"plugins": {"entries": {"hermes-mash": {"config": config}}}})
    assert personal.personal_diary_generator(None, gateway) is None
    config["generation_profile"] = "personal-writer"
    bridge = personal.PersonalAdapter(None, desktop, local, gateway, {}, None)
    bridge.role = ROLE
    bridge.client = AsyncMock()
    bridge.diary_generator = personal.personal_diary_generator(None, gateway)
    asyncio.run(patrol.scheduled("diary"))
    asyncio.run(bridge.run_due(ROLE, NOW))
    assert [row[0] for row in calls] == ["standard-writer", "personal-writer"]
    assert calls[0][1:] == calls[1][1:]
    for state, expected in ((State(standard), "standard-writer"), (local, "personal-writer")):
        assert state.diary_entries(ROLE)[0]["bodyMarkdown"] == expected
        assert state.entries("other.role") == []


def test_v5_projection_and_visual_failure_preserve_history(tmp_path, monkeypatch):
    state = State(tmp_path)
    state.save_persona(ROLE, {})
    with state.transaction(ROLE, "journal.json", write=True) as data:
        data["entries"] = {kind: {"chapter": kind, "roleId": ROLE, "id": kind}
                           for kind in ("memo", "topics")}
    monkeypatch.setattr(generation, "DIARY_VISUALS", {ROLE: {
        "image.fixture": {"available": True, "kind": "image", "label": "fixture"}}})
    writer = AsyncMock()
    writer.generate.side_effect = ["留下这一行。", TimeoutError()]
    assert asyncio.run(patrol.save_diary(state, ROLE, NOW, FACTS, writer))
    page, = state.diary_entries(ROLE)
    assert page["bodyMarkdown"] == "留下这一行。" and not page.get("visualId")
    assert len(state.entries(ROLE)) == 3 and writer.generate.await_count == 2
    writer.generate.side_effect = ["补一行。", '{"assetId":"image.fixture","reason":"fixture"}']
    assert asyncio.run(patrol.save_diary(state, ROLE, NOW, FACTS, writer, supplement=True))
    updated, = state.diary_entries(ROLE)
    assert updated["visualId"] == "image.fixture" and updated["id"] == page["id"]
    assert updated["bodyMarkdown"] == page["bodyMarkdown"] + "\n\n补一行。"


def test_stale_role_cannot_publish(tmp_path):
    state = State(tmp_path)
    writer = AsyncMock()
    writer.generate.return_value = "只属于原角色。"
    assert not asyncio.run(patrol.save_diary(state, ROLE, NOW, FACTS, writer, still_current=lambda: False))
    assert not state.entries(ROLE)


def test_same_supplement_input_is_not_regenerated_after_restart(tmp_path):
    writer = AsyncMock()
    writer.generate.side_effect = ["原文。", "新的发现。", "换句话说的新发现。"]
    assert asyncio.run(patrol.save_diary(State(tmp_path), ROLE, NOW, FACTS, writer))
    extra = {**FACTS, "todayMinutes": 40}
    assert asyncio.run(patrol.save_diary(State(tmp_path), ROLE, NOW, extra, writer, supplement=True))
    assert not asyncio.run(patrol.save_diary(State(tmp_path), ROLE, NOW, extra, writer, supplement=True))
    assert writer.generate.await_count == 2
    assert State(tmp_path).diary_entries(ROLE)[0]["bodyMarkdown"] == "原文。\n\n新的发现。"


def test_completed_turn_supplements_only_an_existing_automatic_page(tmp_path, monkeypatch):
    state = State(tmp_path)
    writer = AsyncMock()
    writer.generate.side_effect = ["First page.", "A later thought."]
    bridge = personal.PersonalAdapter(None, tmp_path, state, None, {}, None)
    bridge.role, bridge.client, bridge.diary_generator = ROLE, AsyncMock(), writer
    monkeypatch.setattr("hermes_mash.adapter.activity", AsyncMock(return_value=FACTS))
    async def run():
        await bridge.supplement_diary(ROLE, NOW)
        writer.generate.assert_not_called()
        assert await patrol.save_diary(state, ROLE, NOW, FACTS, writer)
        await bridge.supplement_diary(ROLE, NOW)
        await bridge.supplement_diary(ROLE, NOW)
        assert state.diary_entries(ROLE)[0]["bodyMarkdown"] == "First page.\n\nA later thought."
        assert writer.generate.await_count == 2
        bridge.client.request.assert_awaited_once()
    asyncio.run(run())

def test_personal_turn_honours_pause_and_rechecks_before_commit(tmp_path, monkeypatch):
    state = State(tmp_path / "mash-data")
    state.bootstrap(ROLE, "main:" + ROLE, "letter")
    prefs = tmp_path / "stage-r4-preferences.json"
    writer = AsyncMock()
    writer.generate.return_value = "First note."
    bridge = personal.PersonalAdapter(None, tmp_path, state, None, {}, None)
    bridge.role, bridge.client, bridge.diary_generator = ROLE, AsyncMock(), writer
    monkeypatch.setattr(bridge, "diary_now", lambda: NOW)
    monkeypatch.setattr("hermes_mash.adapter.activity", AsyncMock(return_value=FACTS))

    async def exchange(turn):
        request = {"roleId": ROLE, "letterId": "letter", "clientMessageId": turn, "text": "Synthetic turn"}
        await bridge.complete(request, {"roleId": ROLE, "messageId": "reply_" + turn}, "Reply", [], None)
        await asyncio.gather(*bridge.tasks)

    async def pause_during_generation(*args, **kwargs):
        prefs.write_text('{"routinePaused":true}')
        return "Must not append."

    async def run():
        assert await patrol.save_diary(state, ROLE, NOW, FACTS, writer)
        for value in ('{"routinePaused":true}', '{"dailyNotes":false}'):
            prefs.write_text(value)
            await exchange("turn_" + str(bridge.client.command.await_count))
        assert writer.generate.await_count == 1
        prefs.write_text('{}')
        writer.generate.side_effect = pause_during_generation
        await exchange("third")
        assert writer.generate.await_count == 2
        assert state.diary_entries(ROLE)[0]["bodyMarkdown"] == "First note."
        bridge.client.request.assert_not_called()
        prefs.write_text('{}')
        writer.generate.side_effect = None
        writer.generate.return_value = "New paragraph."
        await exchange("fourth")
        page, = state.diary_entries(ROLE)
        assert page["bodyMarkdown"] == "First note.\n\nNew paragraph."
        bridge.client.request.assert_awaited_once()
    asyncio.run(run())
