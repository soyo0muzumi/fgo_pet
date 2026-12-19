import asyncio

import aiohttp
import pytest
from aiohttp import web

from fixtures import CHANNEL, LETTER, ROLE, HermesMock, StageMock, host
from hermes_mash.adapter import Adapter
from hermes_mash.hermes import Gateway
from hermes_mash.state import State

TOPIC = "brief-1"
SESSION = "default-original-1"
ROW = "Released in beta: Custom blocks. https://example.test/release"



@pytest.mark.parametrize("behavior", ["valid", "wrong-session", "wrong-row", "missing", "existing-letter", "retargeted-run"])
def test_brief_letter_native_route(tmp_path, behavior):
    async def case():
        from hashlib import sha256
        from hermes_mash.brief import BriefRoute
        class BoundHermes(HermesMock):
            async def status(self, request):
                return web.json_response({"session_id": "wrong-run-session" if behavior == "retargeted-run" else SESSION})
        stage, ordinary, brief = StageMock(tmp_path), HermesMock(), BoundHermes()
        async def messages(request):
            assert request.headers["Authorization"] == "Bearer synthetic-key"
            assert request.match_info["sid"] == SESSION
            assert request.match_info["mid"] == "17" and not request.query
            if behavior == "missing":
                return web.json_response({}, status=404)
            return web.json_response({"session_id": "other" if behavior == "wrong-session" else SESSION,
                                      "data": {"id": 17, "role": "user", "content": ROW if behavior != "wrong-row" else "unrelated"}})
        brief.app.router.add_get("/api/sessions/{sid}/messages/{mid}", messages)
        async with host(stage.app) as base, host(ordinary.app) as normal_api, host(brief.app) as brief_api, aiohttp.ClientSession(trust_env=False) as http:
            stage.endpoint(base)
            state = State(tmp_path / "state")
            state.write_entry(ROLE, {"id": TOPIC, "title": "Brief", "chapter": "topics"})
            route = BriefRoute(ROLE, TOPIC, SESSION, "17", sha256(ROW.encode()).hexdigest(), Gateway(http, brief_api, "synthetic-key"))
            adapter = Adapter(http, tmp_path, state, Gateway(http, normal_api, "synthetic-key"), {}, None, brief_route=route)
            task = asyncio.create_task(adapter.run())
            def send(letter, key, topic=None):
                return {"mainChannelId": CHANNEL, "letterId": letter, "clientMessageId": key, "modality": "text",
                        "text": "Which feature is in beta?", "attachments": [], "topicRefId": topic}
            try:
                ws = await asyncio.wait_for(stage.connections.get(), 5)
                if behavior == "existing-letter":
                    await stage.send(ws, "letter.send", send(LETTER, "normal"))
                    await stage.wait_for("commands/turn.completed")
                await stage.send(ws, "letter.send", send(LETTER, "first", TOPIC))
                if behavior != "valid":
                    await stage.wait_for("commands/turn.failed")
                    assert len(brief.calls) == (behavior == "retargeted-run")
                    assert len(ordinary.calls) == (behavior == "existing-letter")
                    return
                await stage.wait_for("commands/turn.completed")
                assert not ordinary.calls
                assert brief.calls == [{"input": "Which feature is in beta?", "session_id": SESSION}]
                assert state.active(ROLE, CHANNEL, LETTER)["briefTopicId"] == TOPIC
                torn = await stage.request(ws, "letter.tear", {"mainChannelId": CHANNEL, "letterId": LETTER})
                blank = torn["data"]["activeLetter"]["letterId"]
                await stage.send(ws, "letter.send", send(blank, "ordinary-next"))
                await stage.wait_for("commands/turn.completed")
                assert len(ordinary.calls) == 1
                assert "conversation_history" not in ordinary.calls[0]
                await stage.request(ws, "letter.history.continue",
                                    {"mainChannelId": CHANNEL, "letterId": LETTER, "mode": "reopen"})
                adapter.state = State(state.root)
                await stage.send(ws, "letter.send", send(LETTER, "follow-up"))
                await stage.wait_for("commands/turn.completed")
                assert len(brief.calls) == 2 and brief.calls[1] == brief.calls[0]
                assert len(ordinary.calls) == 1
                adapter.brief_route = None
                await stage.send(ws, "letter.send", send(LETTER, "route-disabled"))
                failed = await stage.wait_for("commands/turn.failed")
                assert failed["errorCode"] == "HERMES_BRIEF_SESSION_MISMATCH"
                assert len(ordinary.calls) == 1 and len(brief.calls) == 2
            finally:
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)
    asyncio.run(case())
