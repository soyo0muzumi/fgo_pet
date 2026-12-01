"""Isolated Stage and Hermes wire fixtures with synthetic content."""

import asyncio
from contextlib import asynccontextmanager
import json

from aiohttp import web

ROLE = "official.mash"
CHANNEL = "main:official.mash"
LETTER = "letter_fixture"
TOKEN = "a" * 43
PERSONA = {"roleId": ROLE, "roleName": "Fixture", "personaPrompt": "Synthetic persona",
           "actions": [{"id": "nod"}, {"id": "write_journal"}], "emotions": ["neutral"],
           "stickers": [{"id": "verbena", "intent": "letter_accent"},
                        {"id": "mash_notebook", "intent": "memo_note"}]}
PROFILE = {"roleId": ROLE, "schemaVersion": "1.0", "revision": 2,
           "memoryCorrections": [{"correctionId": "c1", "action": "correct", "wrongClaim": "old fixture",
                                  "correctedFact": "new fixture", "updatedAtUtc": "2026-01-01T10:00:00Z"}]}


@asynccontextmanager
async def host(app):
    runner = web.AppRunner(app)
    await runner.setup()
    site = web.TCPSite(runner, "127.0.0.1", 0)
    await site.start()
    try:
        port = runner.addresses[0][1]
        yield f"http://127.0.0.1:{port}"
    finally:
        await runner.cleanup()


class HermesMock:
    def __init__(self):
        self.app = web.Application()
        self.calls = []
        self.control = None
        self.reply_chunks = ["Synthetic reply."]
        self.resolved = asyncio.Event()
        self.stops = []
        self.controls = []
        self.app.router.add_post("/v1/runs", self.launch)
        self.app.router.add_get("/v1/runs/{id}/events", self.stream)
        self.app.router.add_get("/v1/runs/{id}", self.status)
        self.app.router.add_post("/v1/runs/{id}/{action}", self.action)

    async def launch(self, request):
        assert request.headers["Authorization"] == "Bearer synthetic-key"
        self.calls.append(await request.json())
        return web.json_response({"run_id": f"native-{len(self.calls)}"}, status=202)

    async def status(self, request):
        return web.json_response({"session_id": "session-" + request.match_info["id"]})

    async def action(self, request):
        if request.match_info["action"] == "stop":
            self.stops.append(request.match_info["id"])
        else:
            self.controls.append(await request.json())
        self.resolved.set()
        return web.json_response({"accepted": True})

    async def stream(self, request):
        response = web.StreamResponse(headers={"Content-Type": "text/event-stream"})
        await response.prepare(request)

        async def emit(kind, **data):
            await response.write(f"event: {kind}\ndata: {json.dumps(data)}\n\n".encode())

        try:
            if self.control:
                await emit(**self.control)
                await asyncio.wait_for(self.resolved.wait(), 5)
            await emit("tool.completed", name="memory", stdout="PRIVATE_TEST_SENTINEL")
            await emit("tool.started", tool="mcp__mash_desk_kit__todo_board", tool_call_id="tool-todo")
            await emit("tool.started", tool="mcp__mash_desk_kit__journal_write", tool_call_id="tool-journal")
            await emit("tool.completed", tool="mcp__mash_desk_kit__journal_write", tool_call_id="tool-journal", error=True)
            await emit("tool.completed", tool="mcp__mash_desk_kit__todo_board", tool_call_id="tool-todo",
                       stdout="PRIVATE_TEST_SENTINEL")
            await emit("tool.completed", name="terminal", tool_call_id="tool-term", stdout="PRIVATE_TEST_SENTINEL")
            for delta in self.reply_chunks:
                await emit("message.delta", delta=delta)
            await emit("run.completed", output="".join(self.reply_chunks))
        except (ConnectionError, TimeoutError):
            pass
        return response


class StageMock:
    def __init__(self, root):
        self.app = web.Application()
        self.root = root
        self.connections = asyncio.Queue()
        self.receipts = asyncio.Queue()
        self.events = asyncio.Queue()
        self.sequence = 0
        self.hellos = []
        self.app.router.add_get("/v1/events", self.socket)
        self.app.router.add_route("*", "/v1/{path:.*}", self.http)

    def endpoint(self, base):
        runtime = self.root / "runtime"
        runtime.mkdir()
        (runtime / "stage-endpoint.json").write_text(json.dumps(
            {"protocolVersion": "1.0", "baseUrl": base, "wsUrl": base.replace("http:", "ws:") + "/v1/events",
             "token": TOKEN}), encoding="utf-8")

    async def socket(self, request):
        assert request.headers["Authorization"] == "Bearer " + TOKEN
        assert "Origin" not in request.headers
        ws = web.WebSocketResponse()
        await ws.prepare(request)
        await self.connections.put(ws)
        async for item in ws:
            await self.receipts.put(item.json())
        return ws

    async def http(self, request):
        assert request.headers["Authorization"] == "Bearer " + TOKEN
        body = await request.json() if request.can_read_body else {}
        path = request.path.removeprefix("/v1/")
        if path == "adapter/hello":
            self.hellos.append(body)
            data = {"grantedTier": "L3", "selectedProtocolVersion": "1.0", "activeSnapshot":
                    {"persona": PERSONA, "relationshipProfile": PROFILE, "mainChannelId": CHANNEL,
                     "activeLetterId": LETTER}}
        elif path == "stage/propose-proactive":
            data = {"outcome": "queued_cue"}
        elif path.startswith("todo/items/"):
            await self.events.put((path, body))
            code = "TODO_CONFIRM_INCOMPLETE_STEPS" if body.get("expectedEtag") == "current" else "TODO_CONFLICT"
            return web.json_response({"ok": False, "data": {"etag": "current"},
                                      "error": {"code": code, "message": code}}, status=409)
        else:
            data = {}
        await self.events.put((path, body))
        return web.json_response({"ok": True, "data": data, "error": None})

    async def send(self, socket, action, payload):
        self.sequence += 1
        key = f"from-stage-{self.sequence}"
        await socket.send_json({"id": key, "type": action, "protocolVersion": "1.0",
                               "timestampUtc": "2026-11-28T01:00:00Z", "seq": self.sequence,
                               "payload": {"roleId": ROLE, **payload}})
        return key

    async def request(self, socket, action, payload):
        key = await self.send(socket, action, payload)
        receipt = await asyncio.wait_for(self.receipts.get(), 5)
        assert (receipt["id"], receipt["type"]) == (key, action)
        return receipt["payload"]

    async def wait_for(self, path):
        while True:
            name, body = await asyncio.wait_for(self.events.get(), 5)
            if name == path:
                return body
