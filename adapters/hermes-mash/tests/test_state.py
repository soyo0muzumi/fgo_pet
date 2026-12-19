from datetime import datetime, timezone

import pytest


def test_ordered_blocks_roundtrip(tmp_path):
    state = State(tmp_path)
    state.bootstrap("role", "main", "one")
    request = dict(roleId="role", letterId="one")
    files = [dict(id="file1", kind="file", title="a.pdf", offset=2),
             dict(id="file2", kind="file", title="a.pdf", offset=3)]
    state.record_turn(request, "msg", "📄文", "MEDIA: fake.pdf", [], "session", attachments=files)
    turns = State(tmp_path).letter("letter.history.get", request)["turns"]
    assert [b.get("text", b.get("ref")) for b in turns[0]["blocks"]] == ["📄", "file1", "文", "file2"]
    assert "attachments" not in turns[1]
    ref = "12345678901234567890abcd12345678"
    state.record_turn(request, "msg2", "", "", [], "session", reply_id="reply2",
                      reply_attachments=[dict(id=ref, offset=0, kind="file", title="report.md", managed=True)])
    assert state.letter("letter.history.get", request)["turns"][-1]["blocks"] == [{"type": "file", "ref": ref}]
    with pytest.raises(Fault):
        state.record_turn(request, "bad", "📄", "ok", [], "session", attachments=[dict(files[0], offset=1)])


from hermes_mash.state import State, Fault
from hermes_mash.proactive import eligible_slot, Policy

ROLE = "official.mash"
CHANNEL = "main:official.mash"


def test_branch_preserves_source_and_delete_checks_revision(tmp_path):
    state = State(tmp_path)
    state.bootstrap(ROLE, CHANNEL, "letter-one")
    current = {"roleId": ROLE, "mainChannelId": CHANNEL, "letterId": "letter-one"}
    state.record_turn(current, "msg-one", "word-for-search", "reply", [])
    torn = state.letter("letter.tear", current)
    source = state.letter("letter.history.get", current)
    branch = state.letter("letter.history.continue", current)
    assert branch["activeLetter"]["resumedFromLetterId"] == "letter-one"
    assert source == state.letter("letter.history.get", current)
    assert state.letter("letter.history.list", {**current, "query": "word-for-search"})["items"][0]["letterId"] == "letter-one"
    with pytest.raises(Fault, match="LETTER_REVISION_CONFLICT"):
        state.letter("letter.history.delete", {**current, "expectedRevision": torn["indexRevision"]})
    state.letter("letter.history.delete", {**current, "expectedRevision": branch["indexRevision"]})
    assert State(tmp_path).letter("letter.history.list", current)["items"][0] == branch["activeLetter"]


def test_correction_is_durable_and_retry_safe(tmp_path):
    state = State(tmp_path)
    payload = {"roleId": ROLE, "entryId": "memo-one", "correctionId": "corr-one",
               "wrongClaim": "old", "correctedFact": "new", "updatedAtUtc": "2026-11-28T01:00:00Z"}
    state.correct("journal.memo.corrected", payload)
    restarted = State(tmp_path)
    assert restarted.entries(ROLE)[0]["bodyMarkdown"] == "new"
    assert restarted.correct("journal.memo.corrected", payload)["correctionId"] == "corr-one"
    assert len(restarted.corrections(ROLE)) == 1


def test_patrol_slot_today_and_backoff(tmp_path):
    now = datetime(2026, 11, 28, 14, tzinfo=timezone.utc)
    assert eligible_slot("0 9 * * *", now, True).hour == 9
    assert eligible_slot("0 9 * * *", now, False) is None
    assert eligible_slot("0 9 * * *", now.replace(hour=8), True) is None
    policy = Policy(State(tmp_path), {"min_cooldown_minutes": 30})
    assert policy.reserve(ROLE, "prop-one", "topic-one", now)
    policy.ack(ROLE, "prop-one", "ignored", now)
    assert not policy.reserve(ROLE, "prop-two", "topic-one", now.replace(hour=14, minute=59))
    assert policy.reserve(ROLE, "prop-two", "topic-one", now.replace(hour=15))




def test_budget_restarts_next_local_day(tmp_path):
    policy = Policy(State(tmp_path), {"daily_budget": 1, "min_cooldown_minutes": 0})
    now = datetime(2026, 11, 28, 23, tzinfo=timezone.utc)
    assert policy.reserve(ROLE, "prop-one", "topic-one", now)
    policy.ack(ROLE, "prop-one", "queued_cue", now)
    policy.ack(ROLE, "prop-one", "expired", now)
    assert not policy.reserve(ROLE, "prop-two", "topic-one", now)
    assert policy.reserve(ROLE, "prop-two", "topic-one", now.replace(day=29, hour=0))


def test_diary_without_generator_never_writes_counts(tmp_path):
    import asyncio
    from hermes_mash.patrol import save_diary

    state = State(tmp_path)
    now = datetime(2026, 11, 28, 22, 30, tzinfo=timezone.utc)
    async def case():
        assert not await save_diary(state, ROLE, now, {"todayMinutes": None, "completedToday": []})
        assert not await save_diary(state, ROLE, now, {"todayMinutes": 25, "completedToday": []})
        assert not await save_diary(state, ROLE, now, {"todayMinutes": 25, "completedToday": []})
    asyncio.run(case())
    assert not state.entries(ROLE)


def test_tear_reasons_recap_and_sanitized_attachment_receipts(tmp_path):
    from hermes_mash.adapter import Adapter, tool_receipt

    state = State(tmp_path)
    state.bootstrap(ROLE, CHANNEL, "letter-a")
    req = {"roleId": ROLE, "mainChannelId": CHANNEL, "letterId": "letter-a"}
    att_meta = Adapter._sanitize_attachments([
        {"kind": "image", "mime": "image/png", "localPath": r"C:\secret\user.png"},
        {"kind": "file", "mime": "application/pdf", "localPath": r"C:\secret\report.pdf", "title": "report.pdf"},
        {"kind": "window", "mime": "text/plain", "textExcerpt": "Selected window snippet"},
    ])
    state.record_turn(req, "msg-a", "帮我看下附件", "已经查看过了。", [], attachments=att_meta)

    torn = state.letter("letter.tear", {**req, "reason": "idle_timeout"})
    new_id = torn["activeLetter"]["letterId"]
    assert torn["activeLetter"]["recap"].startswith("上回说到：")
    assert "已经查看过了" in torn["activeLetter"]["recap"]

    state.record_turn({"roleId": ROLE, "mainChannelId": CHANNEL, "letterId": new_id}, "msg-b", "第二天继续", "早安，前辈。", [])
    rolled = state.letter("letter.tear", {"roleId": ROLE, "mainChannelId": CHANNEL, "letterId": new_id, "reason": "day_rollover"})
    assert rolled["activeLetter"]["recap"].startswith("上回说到：")
    assert "早安" in rolled["activeLetter"]["recap"]

    with pytest.raises(Fault, match="INVALID_REQUEST"):
        state.letter("letter.tear", {"roleId": ROLE, "mainChannelId": CHANNEL, "letterId": rolled["activeLetter"]["letterId"], "reason": "bad_reason"})

    saved = state.letter("letter.history.get", req)
    saved_atts = saved["turns"][0]["attachments"]
    assert len(saved_atts) == 3
    assert saved_atts[0]["kind"] == "polaroid"
    assert saved_atts[1]["title"] == "report.pdf"
    assert "C:\\secret" not in str(saved_atts)

    rc = tool_receipt("tool.completed", {"tool_name": "mcp__mash_desk_kit__todo_board", "tool_call_id": "tc-1"})
    assert rc["detail"] == "待办夹：已整理结果"
    assert "kind" not in rc
