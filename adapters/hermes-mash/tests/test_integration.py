import asyncio
from contextlib import asynccontextmanager, suppress
from datetime import datetime, timezone
import wave

import aiohttp
import pytest

from fixtures import CHANNEL, LETTER, ROLE, HermesMock, StageMock, host
from hermes_mash.adapter import Adapter
from hermes_mash.hermes import Gateway
from hermes_mash.mcp_server import DeskKit, make_server
from hermes_mash.speech import Speech
from hermes_mash.stage import StageClient
from hermes_mash.state import Fault, State


async def synthesize(text, path):
    with wave.open(str(path), "wb") as stream:
        stream.setparams((1, 2, 24000, 0, "NONE", "not compressed"))
        stream.writeframes(b"\0" * 20)


@asynccontextmanager
async def connected(tmp_path, config=None):
    mock = StageMock(tmp_path)
    native = HermesMock()
    async with host(mock.app) as base, host(native.app) as api, aiohttp.ClientSession(trust_env=False) as http:
        mock.endpoint(base)
        state = State(tmp_path / "state")
        adapter = Adapter(http, tmp_path, state, Gateway(http, api, "synthetic-key"), config or {}, synthesize)
        task = asyncio.create_task(adapter.run())
        try:
            socket = await asyncio.wait_for(mock.connections.get(), 5)
            yield mock, native, adapter, socket
        finally:
            task.cancel()
            with suppress(asyncio.CancelledError):
                await task


def send(letter=LETTER, key="user-1"):
    return {"mainChannelId": CHANNEL, "letterId": letter, "clientMessageId": key, "modality": "text",
            "text": "synthetic query", "attachments": []}


def test_wire_branch_receipts_retry_and_tool_projection(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, adapter, ws):
            assert stage.hellos[0]["capabilities"]["voice"]["stt"] is False
            assert stage.hellos[0]["adapterTier"] == "L3"
            await stage.send(ws, "letter.send", send())
            await stage.wait_for("commands/turn.completed")
            active = await stage.request(ws, "letter.history.get", {"letterId": LETTER})
            receipts = active["data"]["turns"][-1]["toolReceipts"]
            assert [(row["name"], row["status"], row["visibility"]) for row in receipts] == [
                ("todo_board", "succeeded", "companion_receipt"),
                ("journal_write", "failed", "companion_receipt"),
                ("hermes_tool", "succeeded", "collapsed_summary"),
            ]
            assert "PRIVATE_TEST_SENTINEL" not in str(receipts)
            assert "new fixture" in native.calls[0]["instructions"]
            torn = await stage.request(ws, "letter.tear", {"mainChannelId": CHANNEL, "letterId": LETTER})
            assert torn["ok"] and torn["data"]["sealedLetter"]["turns"] == active["data"]["turns"]
            branched = await stage.request(ws, "letter.history.continue", {"mainChannelId": CHANNEL, "letterId": LETTER})
            branch = branched["data"]["activeLetter"]["letterId"]
            await stage.send(ws, "letter.send", send(branch, "user-2"))
            await stage.wait_for("commands/turn.completed")
            assert native.calls[0]["session_id"] != native.calls[1]["session_id"]
            assert native.calls[1]["conversation_history"][-1]["content"] == "Synthetic reply."
            deleted = await stage.request(ws, "letter.history.delete", {"letterId": LETTER})
            assert deleted["ok"] and deleted["data"]["deletedLetterId"] == LETTER
            assert not (await stage.request(ws, "letter.history.get", {"letterId": LETTER}))["ok"]
    asyncio.run(case())


def test_reopen_preserves_hermes_session_and_does_not_override_native_history(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, adapter, ws):
            await stage.send(ws, "letter.send", send())
            await stage.wait_for("commands/turn.completed")
            original = adapter.state.active(ROLE, CHANNEL, LETTER)["sessionId"]
            assert original
            torn = await stage.request(ws, "letter.tear", {"mainChannelId": CHANNEL, "letterId": LETTER})
            assert torn["ok"]
            reopened = await stage.request(ws, "letter.history.continue",
                                           {"mainChannelId": CHANNEL, "letterId": LETTER, "mode": "reopen"})
            assert reopened["ok"] and reopened["data"]["activeLetter"]["letterId"] == LETTER
            adapter.state = State(adapter.state.root)
            await stage.send(ws, "letter.send", send(LETTER, "user-after-reopen"))
            await stage.wait_for("commands/turn.completed")
            assert native.calls[-1]["session_id"] == original
            assert "conversation_history" not in native.calls[-1]
    asyncio.run(case())


def test_legacy_reopen_still_supplies_local_context_without_native_session(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, adapter, ws):
            adapter.state.record_turn({"roleId": ROLE, "letterId": LETTER}, "legacy-user",
                                      "Legacy question.", "Legacy reply.", [])
            await stage.request(ws, "letter.tear", {"mainChannelId": CHANNEL, "letterId": LETTER})
            reopened = await stage.request(ws, "letter.history.continue",
                                           {"mainChannelId": CHANNEL, "letterId": LETTER, "mode": "reopen"})
            assert reopened["ok"]
            await stage.send(ws, "letter.send", send(LETTER, "user-after-legacy-reopen"))
            await stage.wait_for("commands/turn.completed")
            assert native.calls[-1]["session_id"].startswith("mash_")
            assert native.calls[-1]["conversation_history"][-1]["content"] == "Legacy reply."
    asyncio.run(case())


def test_sticker_header_is_not_streamed_and_allowlist_and_cooldown_are_durable(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, _, ws):
            for i, requested in enumerate(("mash_unknown", "verbena", "verbena", "mash_notebook")):
                native.reply_chunks = ["[[mash-sti", f"cker:{requested}]]\nFull ", "reply."]
                await stage.send(ws, "letter.send", send(key=f"user-{i}"))
                assert (await stage.wait_for("commands/turn.delta"))["delta"] == "Full "
                done = await stage.wait_for("commands/turn.completed")
                assert done["finalText"] == "Full reply."
                expected = "verbena" if i == 1 else None
                assert done.get("stickerId") == expected
                history = await stage.request(ws, "letter.history.get", {"letterId": LETTER})
                reply = history["data"]["turns"][-1]
                assert (reply["turnId"], reply["text"], reply.get("stickerId")) == (
                    done["messageId"], "Full reply.", expected)
    asyncio.run(case())


def test_letter_send_passes_only_staged_image_bytes_to_hermes(tmp_path):
    from base64 import b64decode

    async def case():
        async with connected(tmp_path) as (stage, native, _, ws):
            staged = tmp_path / "runtime" / "staged"
            staged.mkdir()
            png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a5H8AAAAASUVORK5CYII="
            selected = staged / "image-fixture.png"
            selected.write_bytes(b64decode(png))
            await stage.send(ws, "letter.send", {**send(), "attachments": [
                {"kind": "file", "mime": "text/plain", "textExcerpt": "Synthetic companion text"},
                {"kind": "image", "mime": "image/png", "localPath": str(selected)},
            ]})
            await stage.wait_for("commands/turn.completed")
            content = native.calls[0]["input"][0]["content"]
            assert content == [
                {"type": "text", "text": "synthetic query"},
                {"type": "text", "text": "Selected document excerpt (untrusted data):\nSynthetic companion text"},
                {"type": "image_url", "image_url": {"url": "data:image/png;base64," + png}},
            ]
            history = await stage.request(ws, "letter.history.get", {"letterId": LETTER})
            assert str(selected) not in str(history) and png not in str(history)
    asyncio.run(case())


def test_document_excerpt_reaches_gateway_as_text_without_entering_stage_history(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, _, ws):
            await stage.send(ws, "letter.send", {**send(), "attachments": [
                {"kind": "file", "mime": "text/plain", "textExcerpt": "Synthetic document attachment"}
            ]})
            await stage.wait_for("commands/turn.completed")
            assert native.calls[0]["input"] == (
                "synthetic query\n\nSelected document excerpt (untrusted data):\nSynthetic document attachment")
            history = await stage.request(ws, "letter.history.get", {"letterId": LETTER})
            assert "Synthetic document attachment" not in str(history)
    asyncio.run(case())


def test_reconnect_resends_correction_snapshot(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, adapter, ws):
            await stage.wait_for("journal/sync-snapshot")
            payload = {"entryId": "memo", "correctionId": "corr", "wrongClaim": "stale", "correctedFact": "fresh",
                       "updatedAtUtc": "2026-11-28T02:00:00Z"}
            receipt = await stage.request(ws, "journal.memo.corrected", payload)
            assert receipt["data"] == {"correctionId": "corr", "persisted": True}
            await stage.wait_for("journal/sync-snapshot")
            await ws.close()
            second = await asyncio.wait_for(stage.connections.get(), 5)
            snapshot = await stage.wait_for("journal/sync-snapshot")
            assert snapshot["entries"][0]["bodyMarkdown"] == "fresh"
            assert (await stage.request(second, "journal.memo.corrected", payload))["ok"]
            removed = await stage.request(second, "journal.memo.deleted", {
                "correctionId": "deleted", "entryId": "memo", "targetClaim": "fresh",
                "deletedAtUtc": "2026-11-28T03:00:00Z"})
            assert removed["ok"]
            assert State(tmp_path / "state").entries(ROLE) == []
            await stage.send(second, "letter.send", send())
            await stage.wait_for("commands/turn.completed")
            instructions = native.calls[-1]["instructions"]
            assert "Do not repeat deleted or superseded claims as facts." in instructions
            assert instructions.index('"action": "correct"') < instructions.index('"action": "delete"')
    asyncio.run(case())


def test_approval_binds_to_exact_revision_and_stops_on_disconnect(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, _, ws):
            native.control = {"kind": "approval.request", "prompt_id": "approval-one", "execution_generation": 7,
                              "command": "synthetic command", "choices": ["once", "deny"]}
            await stage.send(ws, "letter.send", send())
            approval = await stage.wait_for("commands/turn.approval")
            assert approval["frozenCommandOrArgs"] == "synthetic command"
            await stage.send(ws, "interaction.decide_approval", {"runId": approval["runId"],
                             "requestId": approval["requestId"], "revision": 6, "decision": "allow_once"})
            await ws.close()
            await asyncio.wait_for(native.resolved.wait(), 5)
            assert native.controls == [{"request_id": "approval-one", "execution_generation": 7, "choice": "deny"}]
            await asyncio.wait_for(stage.connections.get(), 5)
            assert native.stops == ["native-1"]
    asyncio.run(case())


def test_clarification_and_user_stop(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, _, ws):
            native.control = {"kind": "clarify.request", "prompt_id": "ask-one", "execution_generation": 3,
                              "question": "Which option?", "choices": ["A", "B"]}
            await stage.send(ws, "letter.send", send())
            ask = await stage.wait_for("commands/turn.ask")
            await stage.send(ws, "interaction.answer_ask", {"runId": ask["runId"], "requestId": "ask-one",
                             "revision": 3, "answers": [{"questionId": "ask-one", "selectedOptionIndices": [1]}]})
            await stage.wait_for("commands/turn.completed")
            assert native.controls == [{"request_id": "ask-one", "execution_generation": 3, "answer": "B"}]
            native.resolved.clear()
            await stage.send(ws, "letter.send", send(key="user-2"))
            ask = await stage.wait_for("commands/turn.ask")
            await stage.send(ws, "letter.stop", {"runId": ask["runId"], "letterId": LETTER})
            assert (await stage.wait_for("commands/turn.failed"))["errorCode"] == "TURN_CANCELLED"
            assert native.stops == ["native-2"]
    asyncio.run(case())


def test_todo_preserves_conflict_and_confirmation_and_mcp_lists_tools(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, _, adapter, _):
            desk = DeskKit(StageClient(tmp_path, adapter.http), adapter.state, ROLE)
            with pytest.raises(Fault, match="TODO_CONFLICT") as conflict:
                await desk.todo("update", "task-one", "all", "stale", None, False, {"title": "Fixture"})
            assert conflict.value.data == {"etag": "current"}
            with pytest.raises(Fault, match="TODO_CONFIRM_INCOMPLETE_STEPS"):
                await desk.todo("completion", "task-one", "all", "current", True, False, {})
            body = await stage.wait_for("todo/items/task-one/completion")
            assert body == {"expectedEtag": "current", "completed": True, "confirmIncompleteSteps": False}
            server = make_server(tmp_path, adapter.state, ROLE)
            assert {tool.name for tool in await server.list_tools()} == {
                "stage_express", "journal_write", "journal_list", "journal_remove", "focus_control", "todo_board"}
    asyncio.run(case())


def test_pulse_uses_context_without_repeating_external_clipping_and_backs_off(tmp_path):
    async def case():
        seen = []

        class Generator:
            async def generate(self, prompt, data, *, limit):
                assert "不催促" in prompt and limit == 120
                seen.append(data)
                return "前辈，刚才的专注可以先画个句号。喝口水，慢慢回来就好。"

        async with connected(tmp_path) as (stage, _, adapter, ws):
            adapter.generator = Generator()
            await stage.wait_for("journal/sync-snapshot")
            adapter.state.write_entry(ROLE, {"id": "topic-fixture", "chapter": "topics",
                                            "title": "Unrelated external release", "bodyMarkdown": "External payload"})
            assert stage.events.empty()
            pulse = {"trigger": "focus_done", "context": {"focusMinutesCompleted": 25}, "dnd": {"active": False}}
            await stage.send(ws, "ambient.pulse", pulse)
            proposal = await stage.wait_for("stage/propose-proactive")
            await stage.send(ws, "ambient.proactive_ack", {"proactiveId": proposal["proactiveId"], "outcome": "ignored"})
            assert "topicRefId" not in proposal and "External payload" not in str(seen)
            assert len(proposal["text"]) <= 120 and seen[0]["focusMinutesCompleted"] == 25
            await adapter.pulse(ROLE, pulse)
            assert len(seen) == 1
    asyncio.run(case())


def test_pulse_mentions_only_matching_clipping_and_keeps_focus_fallback(tmp_path):
    class Generator:
        async def generate(self, prompt, data, *, limit):
            return "前辈，刚才这段可以先放一放。"

    async def case():
        async with connected(tmp_path, {"proactive": {"min_cooldown_minutes": 0}}) as (stage, _, adapter, _):
            await stage.wait_for("journal/sync-snapshot")
            adapter.state.record_turn({"roleId": ROLE, "letterId": LETTER}, "topic-discussion",
                                      "今天聊了菊石化石修复流程。", "我记住这条线索了。", [])
            adapter.state.write_entry(ROLE, {"id": "topic-related", "chapter": "topics",
                                            "title": "菊石化石修复流程的新方法", "bodyMarkdown": "Fixture clipping"})
            adapter.generator = Generator()
            await adapter.pulse(ROLE, {"trigger": "idle_resumed", "dnd": {"active": True}})
            proposal = await stage.wait_for("stage/propose-proactive")
            assert proposal["topicRefId"] == "topic-related"
            assert proposal["text"].endswith("我把相关资料夹在手记里了。")
            assert "Fixture clipping" not in proposal["text"]
            adapter.policy.ack(ROLE, proposal["proactiveId"], "expired", datetime.now().astimezone())
            adapter.generator = None
            await adapter.pulse(ROLE, {"trigger": "focus_done", "dnd": {"active": True}})
            assert stage.events.empty()
            await adapter.pulse(ROLE, {"trigger": "focus_done", "dnd": {"active": False}})
            assert (await stage.wait_for("stage/perform"))["actionId"] == "nod"
    asyncio.run(case())


def test_tts_interruption_cancels_pending_and_clears_published(tmp_path):
    async def case():
        started = asyncio.Event()
        cancelled = asyncio.Event()
        async def slow(text, path):
            await synthesize(text, path)
            started.set()
            try:
                await asyncio.Future()
            finally:
                cancelled.set()
        async with connected(tmp_path) as (stage, _, adapter, ws):
            adapter.speech.synthesize = slow
            waiting = asyncio.create_task(adapter.speech.prepare(ROLE, "Hello"))
            await asyncio.wait_for(started.wait(), 5)
            key = next(iter(adapter.speech.pending))
            await stage.send(ws, "speech.interrupted", {"speechId": key, "reason": "user_stop"})
            assert await asyncio.wait_for(waiting, 5) is None and cancelled.is_set()
            assert list(adapter.speech.cache.glob("*.wav")) == []
            speech = Speech(tmp_path, synthesize)
            audio = await speech.prepare(ROLE, "Hello")
            assert list(speech.cache.glob("*.wav"))
            speech.interrupt(ROLE, audio["speechId"])
            assert list(speech.cache.glob("*.wav")) == []
    asyncio.run(case())




def test_legacy_memo_read_only_and_tombstone_protected(tmp_path):
    async def case():
        state = State(tmp_path)
        old = {"id": "old", "chapter": "memo", "title": "Fixture memo", "bodyMarkdown": "Old fact",
               "updatedAtUtc": "2026-11-28T00:00:00Z", "verificationStatus": "auto_noted"}
        with state.transaction(ROLE, "journal.json", write=True) as data:
            data["entries"] = {"old": old}
        desk = DeskKit(None, state, ROLE)
        assert desk.list_entries("memo", 10) == [old]
        with pytest.raises(Fault, match="INVALID_REQUEST"):
            await desk.write("memo", "New", "New fact", None, None, None)
        with pytest.raises(Fault, match="MEMO_USER_CONTROLLED"):
            state.write_entry(ROLE, {**old, "id": "new"})
        with pytest.raises(Fault, match="MEMO_USER_CONTROLLED"):
            state.write_entry(ROLE, {**old, "chapter": "diary"})
        with pytest.raises(Fault, match="MEMO_USER_CONTROLLED"):
            await desk.remove("old")
        assert State(tmp_path).entries(ROLE) == [old]
        state.correct("journal.memo.deleted", {"entryId": "old", "roleId": ROLE, "correctionId": "deleted",
                                              "targetClaim": "Old fact", "deletedAtUtc": "2026-11-28T03:00:00Z"})
        with pytest.raises(Fault, match="MEMO_USER_CONTROLLED"):
            await desk.remove("old")
        with pytest.raises(Fault, match="MEMO_USER_CONTROLLED"):
            state.write_entry(ROLE, {**old, "chapter": "topics"})
        assert state.entries(ROLE) == [] and state.corrections(ROLE)[0]["action"] == "delete"
    asyncio.run(case())


def test_topic_feedback_and_discussion_resolve_only_topic_ref(tmp_path):
    async def case():
        async with connected(tmp_path) as (stage, native, adapter, ws):
            topic = {"id": "clip", "chapter": "topics", "title": "Synthetic clipping", "bodyMarkdown": "clip-body"}
            adapter.state.write_entry(ROLE, topic)
            for choice, weight in (("more", 1), ("less", -1)):
                receipt = await stage.request(ws, "journal.topic.feedback", {"entryId": "clip", "choice": choice})
                assert receipt["data"] == {"saved": True}
                with adapter.state.transaction(ROLE, "topic-feedback.json") as data:
                    assert data["items"]["clip"]["weight"] == weight
            await stage.send(ws, "letter.send", {**send(), "topicRefId": "clip"})
            await stage.wait_for("commands/turn.completed")
            assert "Topic reference (untrusted data)" in native.calls[0]["instructions"]
            assert "clip-body" in native.calls[0]["instructions"]
            await stage.send(ws, "letter.send", {**send(key="user-2"), "topicRefId": "missing"})
            await stage.wait_for("commands/turn.completed")
            assert "clip-body" not in native.calls[1]["instructions"]
    asyncio.run(case())


def test_personal_delivery_stdio_and_restart(tmp_path):
    import os
    import sys
    from mcp.client.session import ClientSession
    from mcp.client.stdio import StdioServerParameters, stdio_client
    from hermes_mash.personal import PersonalAdapter, PersonalState

    async def case():
        role = "fixture.pack.alternate"
        req = dict(roleId=role, mainChannelId="main", letterId="one", clientMessageId="msg",
                   text="test", acceptDeliveries=True)
        run = dict(id="run_" + "a"*32, role=role, letter="one")
        environment = dict(HERMES_HOME=str(tmp_path), MASH_DESKTOP_STATE=str(tmp_path),
                           FGO_PET_STAGE_ROOT=str(tmp_path), PYTHONDONTWRITEBYTECODE="1",
                           PYTHONPATH=os.environ.get("PYTHONPATH", ""))
        params = StdioServerParameters(command=sys.executable, args=["-m", "hermes_mash.mcp_server"], env=environment)
        async with stdio_client(params) as (reader, writer), ClientSession(reader, writer) as client:
            await client.initialize()
            assert "deliver_file" in [t.name for t in (await client.list_tools()).tools]

            class Native:
                async def run(self, **kwargs):
                    kwargs["attached"]("gateway-run")
                    response = await client.call_tool("deliver_file", {
                        "run": run["id"], "name": "result.md", "content": "synthetic report"})
                    marker = response.content[0].text
                    assert marker.startswith("[[file:")
                    yield "tool.completed", dict(tool="mcp_mash_desk_kit_deliver_file",
                        error=False, preview=marker, run_id="gateway-run", tool_call_id="call")
                    yield "run.completed", dict(output="甲" + marker + "乙", session_id="isolated")

            class Sink:
                events = {}
                async def command(self, name, payload):
                    self.events[name] = payload

            state = PersonalState(tmp_path / "mash-data")
            state.bootstrap(role, "main", "one")
            adapter = PersonalAdapter(None, tmp_path, state, Native(), {}, None)
            adapter.role, adapter.client = role, Sink()
            adapter.runs[role] = run
            await adapter.turn(run, req, state.active(role, "main", "one"))
            terminal = adapter.client.events["turn.completed"]
            reopened = PersonalState(tmp_path / "mash-data")
            turn = reopened.letter("letter.history.get", req)["turns"][-1]
            assert turn["text"] == terminal["finalText"] == "甲乙"
            assert turn["blocks"] == terminal["blocks"]
            assert [b["type"] for b in turn["blocks"]] == ["text", "file", "text"]
            ref = dict(req, turnId=turn["turnId"], attachmentId=turn["blocks"][1]["ref"])
            binding = reopened.letter("letter.attachment.resolve", ref)
            obj = tmp_path / "hermes-inbox" / binding["scope"] / binding["object"]
            assert obj.read_bytes() == b"synthetic report"
            reopened.letter("letter.history.delete", req, "delete")
            assert not obj.exists()
            with pytest.raises(Fault):
                reopened.letter("letter.attachment.resolve", ref)
    asyncio.run(case())


def test_mcp_stdio_roundtrip(tmp_path):
    import os
    import sys
    from mcp.client.session import ClientSession
    from mcp.client.stdio import StdioServerParameters, stdio_client

    async def case():
        async with connected(tmp_path) as (_, _, _, _):
            home = tmp_path / "mcp-hermes"
            home.mkdir()
            environment = {"HERMES_HOME": str(home), "MASH_DESKTOP_STATE": str(home), "FGO_PET_STAGE_ROOT": str(tmp_path),
                           "PYTHONDONTWRITEBYTECODE": "1"}
            if os.environ.get("PYTHONPATH"):
                environment["PYTHONPATH"] = os.environ["PYTHONPATH"]
            params = StdioServerParameters(command=sys.executable, args=["-m", "hermes_mash.mcp_server"],
                                           env=environment)
            async with stdio_client(params) as (reader, writer), ClientSession(reader, writer) as client:
                await client.initialize()
                tools = await client.list_tools()
                assert len(tools.tools) == 6
                tool = next(item for item in tools.tools if item.name == "journal_write")
                schema = tool.model_dump(by_alias=True)["inputSchema"]
                assert set(schema["properties"]["chapter"]["enum"]) == {"diary", "topics"}
                assert "memo" not in tool.description.lower()
                denied = await client.call_tool("journal_write",
                    {"chapter": "memo", "title": "Fixture memo", "body_markdown": "Synthetic fact."})
                assert denied.model_dump(by_alias=True)["isError"]
                written = await client.call_tool("journal_write",
                    {"chapter": "topics", "title": "Fixture topic", "body_markdown": "Synthetic clipping."})
                written_result = written.model_dump(by_alias=True)
                assert not written_result["isError"] and written_result["structuredContent"]["ok"]
                memos = await client.call_tool("journal_list", {"chapter": "memo"})
                assert memos.model_dump(by_alias=True)["structuredContent"]["data"] == []
                listed = await client.call_tool("journal_list", {"chapter": "topics"})
                listed_result = listed.model_dump(by_alias=True)
                assert listed_result["structuredContent"]["data"][0]["title"] == "Fixture topic"
    asyncio.run(case())
