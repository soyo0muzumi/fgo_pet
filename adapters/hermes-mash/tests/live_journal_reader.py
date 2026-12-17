"""Opt-in Windows test driver. Only a new synthetic TestState may receive writes."""
import asyncio
import hashlib
import json
import logging
import re
import os
from pathlib import Path
import sys
import tempfile

import aiohttp

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from hermes_mash.adapter import Adapter
from hermes_mash.generation import Generator, activity
from hermes_mash.patrol import save_diary
from hermes_mash.settings import gateway_config, native_config
from hermes_mash.stage import LOG, stage_root
from hermes_mash.state import State


class JournalTrace(logging.Handler):
    """Keep only safe failure codes from structured audit records."""
    def __init__(self):
        super().__init__()
        self.codes = []

    def emit(self, record):
        try:
            row = json.loads(record.getMessage())
        except (TypeError, ValueError):
            return
        if isinstance(row, dict) and row.get("stage") in ("diary.write", "diary.supplement", "proactive.generation"):
            code = row.get("code")
            if isinstance(code, str) and re.fullmatch(r"[A-Z_]{1,48}", code):
                self.codes.append(code)

    def outcome(self, phase):
        code = self.codes[0] if self.codes else "NO_CHANGE"
        return RuntimeError(phase + "_" + code)


async def exercise():
    trace = JournalTrace()
    LOG.setLevel(logging.INFO)
    LOG.addHandler(trace)
    root = stage_root().resolve()
    if (root.parent != Path(tempfile.gettempdir()).resolve() or not root.name.startswith("fgopet-stage-r4-test-")
            or (root / "mash-data").exists() or not os.environ.get("FGOPET_LIVE_JOURNAL_PROFILE")):
        raise RuntimeError("ISOLATION_REQUIRED")
    role = "official.mash"
    state = State(root / "mash-data")
    async with aiohttp.ClientSession(trust_env=False, timeout=aiohttp.ClientTimeout(total=30)) as http:
        writer = Generator(http, os.environ["FGOPET_LIVE_JOURNAL_PROFILE"], gateway_config(native_config()))
        adapter = Adapter(http, root, state, None, {"patrol": {"enabled": False}}, None, generator=writer)
        connection = asyncio.create_task(adapter.connect())
        try:
            async with asyncio.timeout(12):
                while not adapter.role or not adapter.tasks:
                    if connection.done():
                        await connection
                        raise RuntimeError("CONNECTION_CLOSED")
                    await asyncio.sleep(.05)
            if adapter.role != role:
                raise RuntimeError("ROLE_MISMATCH")
            # Do not send any installed persona or user profile to the model.
            state.save_persona(role, {"roleName": "玛修", "userNickname": "前辈"})
            if state.corrections(role) or state.profile(role).get("memoryCorrections"):
                raise RuntimeError("FIXTURE_NOT_EMPTY")
            request = {"roleId": role, "letterId": "ltr_initial:" + role}
            state.record_turn(request, "fixture_one", "我们亲手种下的第一株薄荷今天发芽了，终于等到了。", "我也看见那两片小叶子了。", [])
            now = adapter.diary_now()
            facts = await activity(adapter.client, now)
            if not await save_diary(state, role, now, facts, writer):
                raise trace.outcome("FIRST")
            await adapter.sync_journal(role)
            first, = state.diary_entries(role)
            trace.codes.clear()
            state.record_turn(request, "fixture_two", "晚上突然下了冰雹，我把薄荷搬到屋里，还一起给它画了张保护小牌。", "还好赶上了，小牌上的叶子画得真像。", [])
            await adapter.supplement_diary(role, now)
            page, = state.diary_entries(role)
            if page["id"] != first["id"] or not page["bodyMarkdown"].startswith(first["bodyMarkdown"] + "\n\n"):
                raise trace.outcome("SUPPLEMENT")
            await adapter.supplement_diary(role, now)
            if state.entries(role) != [page]:
                raise RuntimeError("DUPLICATE_WRITE")
            print(hashlib.sha256(page["bodyMarkdown"].encode()).hexdigest(), flush=True)
        finally:
            connection.cancel()
            await asyncio.gather(connection, return_exceptions=True)


if __name__ == "__main__":
    try:
        asyncio.run(exercise())
    except Exception as error:
        code = str(error) if type(error) is RuntimeError and re.fullmatch(r"[A-Z_]{1,64}", str(error)) else type(error).__name__
        print(json.dumps({"stage":"journal.live", "result":"failed", "code":code[:48]}), flush=True)
        sys.exit(1)
