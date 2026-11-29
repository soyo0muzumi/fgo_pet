"""Minimal native Local Stage RPC adapter with an offline L2 echo."""
import asyncio
import json
import os
from pathlib import Path
import re
import sys
from uuid import uuid4

import aiohttp

MAX_FRAME = 1024 * 1024
VERSION = "1.0"


def discover():
    root = Path(os.environ.get("FGO_PET_STAGE_ROOT") or Path(os.environ["LOCALAPPDATA"]) / "FgoPet")
    path = root / "runtime" / "stage-endpoint.json"
    if not root.is_absolute() or ".." in root.parts or any(
        part.is_symlink() or part.is_junction() for part in (path, *path.parents)
    ):
        raise ValueError("INVALID_LOCAL_PATH")
    if path.stat().st_size > 16384:
        raise ValueError("INVALID_LOCAL_ENDPOINT")
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    match = re.fullmatch(r"http://127\.0\.0\.1:([1-9][0-9]{0,4})", data["baseUrl"])
    if (data["protocolVersion"] != VERSION or not match or int(match[1]) > 65535
            or data["wsUrl"] != f"ws://127.0.0.1:{match[1]}/v1/events"
            or not re.fullmatch(r"[A-Za-z0-9_=-]{32,256}", data["token"])):
        raise ValueError("INVALID_LOCAL_ENDPOINT")
    return data


class Adapter:
    def __init__(self, tier, http):
        self.tier = tier
        self.http = http
        self.active = None

    async def post(self, route, payload):
        async with self.http.post(self.endpoint["baseUrl"] + route, json=payload,
                                  headers=self.headers, allow_redirects=False) as response:
            response.raise_for_status()
            body = bytearray()
            async for chunk in response.content.iter_chunked(16384):
                body.extend(chunk)
                if len(body) > MAX_FRAME:
                    raise ValueError("PAYLOAD_TOO_LARGE")
            result = json.loads(body)
            if result.get("ok") is not True:
                raise ValueError("STAGE_COMMAND_FAILED")
            return result.get("data")

    async def run(self):
        self.endpoint = discover()
        self.headers = {"Authorization": "Bearer " + self.endpoint["token"]}
        hello = await self.post("/v1/adapter/hello", {
            "adapterId": "python-stage-template", "adapterName": "Python Stage template", "adapterVersion": "0.1.0",
            "harnessKind": "template", "supportedProtocolVersions": [VERSION], "adapterTier": self.tier,
            "capabilities": {"stageControl": True, "streamingChat": self.tier == "L2", "attachments": self.tier == "L2", "approvalBridge": self.tier == "L2"},
        })
        if hello["selectedProtocolVersion"] != VERSION or hello["grantedTier"] != self.tier:
            raise ValueError("NEGOTIATION_FAILED")
        try:
            async with self.http.ws_connect(self.endpoint["wsUrl"], headers=self.headers, heartbeat=15,
                                            max_msg_size=MAX_FRAME) as ws:
                async for message in ws:
                    if message.type != aiohttp.WSMsgType.TEXT:
                        continue
                    frame = json.loads(message.data)
                    if frame.get("protocolVersion") != VERSION or not isinstance(frame.get("payload"), dict):
                        continue
                    kind, data = frame["type"], frame["payload"]
                    if kind == "ambient.pulse" and data.get("trigger") == "focus_done":
                        await self.post("/v1/stage/perform", {
                            "roleId": data["roleId"], "correlationId": uuid4().hex, "actionId": "nod",
                        })
                    elif kind == "letter.send" and self.tier == "L2" and not self.active:
                        task = asyncio.create_task(self.echo(data))
                        self.active = (data["letterId"], task)
                    elif kind == "letter.stop" and self.active and self.active[0] == data.get("letterId"):
                        self.active[1].cancel()
                    # A production adapter uses proactive_ack to update its notification policy.
        finally:
            if self.active:
                self.active[1].cancel()
                await asyncio.gather(self.active[1], return_exceptions=True)

    async def echo(self, data):
        event = {key: data[key] for key in ("roleId", "letterId")}
        event.update(messageId=data["clientMessageId"], runId=uuid4().hex)
        content = [data["text"][:16000]]
        for item in (data.get("attachments") or [])[:8]:
            if not isinstance(item, dict):
                continue
            for key, size in (("title", 128), ("textExcerpt", 512)):
                value = item.get(key)
                if isinstance(value, str) and value:
                    content.append(value[:size])
        answer = "Echo: " + "\n".join(content)
        try:
            await self.post("/v1/commands/turn.started", {**event, "mainChannelId": data["mainChannelId"]})
            for start in range(0, len(answer), 32):
                await self.post("/v1/commands/turn.delta", {**event, "channel": "text", "delta": answer[start:start + 32]})
            await self.post("/v1/commands/turn.completed", {**event, "finalText": answer, "modality": "text"})
        except asyncio.CancelledError:
            try:
                await self.post("/v1/commands/turn.failed", {
                    **event, "errorCode": "TURN_CANCELLED", "userMessage": "Stopped.", "retryable": False,
                })
            except (ValueError, aiohttp.ClientError):
                pass
            raise
        except (ValueError, aiohttp.ClientError, TimeoutError):
            return
        finally:
            self.active = None


async def main(tier):
    async def reject_redirect(*_):
        raise ValueError("INVALID_LOCAL_ENDPOINT")

    trace = aiohttp.TraceConfig()
    trace.on_request_redirect.append(reject_redirect)
    async with aiohttp.ClientSession(trust_env=False, trace_configs=[trace],
                                     timeout=aiohttp.ClientTimeout(total=10)) as http:
        while True:
            try:
                await Adapter(tier, http).run()
            except (ValueError, KeyError, TypeError, OSError, TimeoutError, aiohttp.ClientError):
                pass
            await asyncio.sleep(1)


if __name__ == "__main__":
    if sys.argv[1:] not in (["L1"], ["L2"]):
        raise SystemExit("Usage: python adapter.py L1|L2")
    asyncio.run(main(sys.argv[1]))
