"""Exercise the personal stdio entry with an isolated profile and a simulated Stage."""
import asyncio
from contextlib import asynccontextmanager
import json
import os
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

from aiohttp import web
from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client

from fixtures import TOKEN, host
from hermes_mash.delivery import Delivery
from hermes_mash.state import State


ROLE = "official.mash.paladin"
RUN = "run_" + "b" * 32
ENTRY = "import sys,runpy;sys.path.insert(0,sys.argv[1]);runpy.run_module('hermes_mash.mcp_server',run_name='__main__')"


@asynccontextmanager
async def personal_stage(dialogue=False):
    calls = []

    async def perform(request):
        if request.headers.get("Authorization") != "Bearer " + TOKEN:
            raise web.HTTPUnauthorized()
        data = await request.json()
        calls.append(data)
        return web.json_response({"ok": True, "data": {"accepted": True, "outcome": "rendered",
                                  "body": True, "face": True, "symbol": False}})

    app = web.Application()
    app.router.add_post("/v1/stage/perform", perform)
    async with host(app) as base:
        with TemporaryDirectory() as temp:
            root = Path(temp)
            profile = root / "profiles" / "mash"
            profile.mkdir(parents=True)
            (root / "runtime").mkdir()
            (root / "runtime" / "stage-endpoint.json").write_text(json.dumps({
                "protocolVersion": "1.0", "baseUrl": base, "wsUrl": "ws" + base[4:] + "/v1/events",
                "token": TOKEN}), encoding="utf-8")
            State(root / "mash-data").save_persona(ROLE, {"actions": ["nod"], "emotions": ["happy"]})
            env = {"MASH_DESKTOP_STATE": temp, "FGO_PET_STAGE_ROOT": temp,
                   "HERMES_HOME": str(profile), "HERMES_DATA_DIR": str(profile)}
            if dialogue:
                env["MASH_DIALOGUE_VOICE"] = "1"
            lease = Delivery(root, dict(id=RUN, role=ROLE, letter="letter"),
                             dict(roleId=ROLE, letterId="letter"), expression_actions=["nod"],
                             dialogue_voices=("D02",) if dialogue else ())
            yield env, lease, calls


async def check_server(python, source, dialogue=False):
    async with personal_stage(dialogue) as (env, lease, calls):
        server = StdioServerParameters(command=str(python), args=["-IB", "-c", ENTRY, str(source)], env=env)
        with open(os.devnull, "w") as diagnostics:
            async with stdio_client(server, errlog=diagnostics) as (reader, writer):
                async with ClientSession(reader, writer) as client:
                    await client.initialize()
                    tools = {tool.name: tool for tool in (await client.list_tools()).tools}
                    assert {"deliver_file", "stage_express"} <= tools.keys()
                    schema = tools["stage_express"].model_dump(by_alias=True)["inputSchema"]
                    assert schema["required"] == ["run"]
                    assert ("voice_id" in schema["properties"]) is dialogue
                    args = dict(run=RUN, action_id="nod", emotion="happy")
                    if dialogue:
                        args["voice_id"] = "D02"
                    with lease:
                        if dialogue:
                            denied = await client.call_tool("stage_express", {**args, "voice_id": "D05"})
                            assert not denied.model_dump(by_alias=True)["structuredContent"]["ok"]
                        result = await client.call_tool("stage_express", args)
                        assert result.model_dump(by_alias=True)["structuredContent"]["data"] == {
                            "accepted": True, "outcome": "rendered", "body": True, "face": True, "symbol": False}
                    stale = await client.call_tool("stage_express", args)
                    assert stale.model_dump(by_alias=True)["structuredContent"]["error"]["code"] == "STALE_TURN"
                    assert len(calls) == 1
                    assert calls[0].get("dialogueVoice") == ("D02" if dialogue else None)
                    assert [calls[0][k] for k in ("roleId", "expressionRun", "expressionLetter",
                                                   "actionId", "emotion")] == [ROLE, RUN, "letter", "nod", "happy"]


def test_personal_server_can_start_and_run_a_bound_expression():
    source = Path(__file__).resolve().parents[1] / "src"
    asyncio.run(asyncio.wait_for(check_server(sys.executable, source), timeout=30))


def test_personal_server_can_request_a_local_clip_without_speech_or_a_new_tool():
    source = Path(__file__).resolve().parents[1] / "src"
    asyncio.run(asyncio.wait_for(check_server(sys.executable, source, dialogue=True), timeout=30))
