"""Authenticated loopback Stage RPC and reconnect lifecycle."""

import asyncio
from contextlib import asynccontextmanager, suppress
import json
import logging
import os
import re
from pathlib import Path
from urllib.parse import urlsplit

import aiohttp

from .state import Fault, identifier, safe_path, utcnow

LOG = logging.getLogger("hermes_mash")
MAX_FRAME = 1024 * 1024
VERSION = "1.0"


def audit(stage, result, *, code=None, request_id=None):
    import hashlib

    fields = {"timestampUtc": utcnow(), "stage": stage, "result": result}
    if code:
        fields["code"] = code if isinstance(code, str) and re.fullmatch(r"[A-Z][A-Z0-9_]{0,63}", code) else "RPC_ERROR"
    if request_id:
        fields["request"] = hashlib.sha256(request_id.encode()).hexdigest()[:16]
    LOG.info(json.dumps(fields, separators=(",", ":")))


def stage_root():
    override = os.environ.get("FGO_PET_STAGE_ROOT")
    root = Path(override) if override else Path(os.environ["LOCALAPPDATA"]) / "FgoPet"
    if not root.is_absolute() or ".." in root.parts:
        raise Fault("INVALID_STAGE_ROOT")
    return safe_path(root)


def loopback(url, scheme, path):
    parts = urlsplit(url)
    if (parts.scheme != scheme or parts.hostname != "127.0.0.1" or not parts.port or
            parts.netloc != f"127.0.0.1:{parts.port}" or parts.path != path or parts.query or parts.fragment):
        raise Fault("INVALID_LOCAL_ENDPOINT")
    return parts.port


def discover(root):
    path = safe_path(root / "runtime" / "stage-endpoint.json")
    if path.stat().st_size > 16384:
        raise Fault("INVALID_LOCAL_ENDPOINT")
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    if (data["protocolVersion"] != VERSION or
            loopback(data["baseUrl"], "http", "") != loopback(data["wsUrl"], "ws", "/v1/events") or
            not isinstance(data["token"], str) or not 32 <= len(data["token"]) <= 256 or
            not data["token"].isascii() or not all(c.isalnum() or c in "-_=" for c in data["token"])):
        raise Fault("INVALID_LOCAL_ENDPOINT")
    return data


class StageClient:
    def __init__(self, root, http, endpoint=None):
        self.root = root
        self.http = http
        self.endpoint = endpoint

    @property
    def headers(self):
        return {"Authorization": "Bearer " + self.endpoint["token"]}

    async def request(self, method, path, payload=None, *, params=None):
        endpoint = self.endpoint or discover(self.root)
        headers = {"Authorization": "Bearer " + endpoint["token"]}
        raw = json.dumps(payload, ensure_ascii=False).encode() if payload is not None else None
        if raw is not None and len(raw) > MAX_FRAME:
            raise Fault("PAYLOAD_TOO_LARGE")
        if raw is not None:
            headers["Content-Type"] = "application/json"
        try:
            async with self.http.request(method, endpoint["baseUrl"] + path, data=raw, params=params,
                                         headers=headers, allow_redirects=False) as response:
                content = await response.content.readexactly(MAX_FRAME + 1)
        except asyncio.IncompleteReadError as end:
            content = end.partial
        except (aiohttp.ClientError, TimeoutError) as error:
            raise Fault("STAGE_OFFLINE", retryable=True) from error
        if len(content) > MAX_FRAME:
            raise Fault("PAYLOAD_TOO_LARGE")
        try:
            result = json.loads(content)
            if result.get("ok") is True:
                return result.get("data")
            error = result.get("error") or {}
            fault = Fault(error.get("code", "STAGE_RPC_FAILED"), error.get("message"), error.get("retryable", False))
            fault.data = result.get("data")
            raise fault
        except (ValueError, AttributeError) as error:
            raise Fault("STAGE_RPC_FAILED", retryable=True) from error

    async def command(self, action, payload):
        return await self.request("POST", "/v1/commands/" + action, payload)

    @asynccontextmanager
    async def events(self):
        async def reject_redirect(*_):
            raise Fault("INVALID_LOCAL_ENDPOINT", "Stage WebSocket redirects are unavailable.")
        trace = aiohttp.TraceConfig()
        trace.on_request_redirect.append(reject_redirect)
        async with aiohttp.ClientSession(trust_env=False, trace_configs=[trace],
                                         timeout=aiohttp.ClientTimeout(total=12)) as websocket_http:
            async with websocket_http.ws_connect(self.endpoint["wsUrl"], headers=self.headers, heartbeat=15,
                                                 max_msg_size=MAX_FRAME, origin=None) as socket:
                yield socket


class Wire:
    def __init__(self, socket):
        self.socket = socket
        self.sequence = 0

    async def reply(self, frame, *, data=None, error=None):
        self.sequence += 1
        raw = json.dumps({"id": frame["id"], "type": frame["type"], "protocolVersion": VERSION,
                          "timestampUtc": utcnow(), "seq": self.sequence,
                          "payload": {"ok": error is None, "data": data, "error": error}}, ensure_ascii=False)
        if len(raw.encode()) > MAX_FRAME:
            await self.reply(frame, error=Fault("PAYLOAD_TOO_LARGE").error)
            return
        await self.socket.send_str(raw)


def parse_frame(raw):
    frame = json.loads(raw)
    if frame.get("protocolVersion") != VERSION or not isinstance(frame.get("payload"), dict):
        raise Fault("INVALID_REQUEST")
    identifier(frame["id"])
    identifier(frame["type"])
    return frame
