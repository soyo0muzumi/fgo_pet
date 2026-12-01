"""Synthetic adapter for exercising the conformance runner locally."""

import asyncio
import json
import os
import sys
from datetime import datetime, timezone
from pathlib import Path
from urllib.request import ProxyHandler, Request, build_opener

from websockets.asyncio.client import connect

DIRECT = build_opener(ProxyHandler({}))


def post(endpoint, path, payload):
    request = Request(
        endpoint["baseUrl"] + path,
        data=json.dumps(payload).encode("utf-8"),
        headers={
            "Authorization": "Bearer " + endpoint["token"],
            "Content-Type": "application/json",
        },
        method="POST",
    )
    with DIRECT.open(request, timeout=10) as response:
        result = json.load(response)
    assert result["ok"]
    return result["data"]


async def run(tier):
    root = Path(os.environ["FGO_PET_STAGE_ROOT"])
    endpoint = json.loads((root / "runtime" / "stage-endpoint.json").read_text(encoding="utf-8"))
    chat = tier != "L1"
    companion = tier == "L3"
    hello = post(endpoint, "/v1/adapter/hello", {
        "adapterId": "synthetic",
        "adapterName": "Synthetic fixture",
        "adapterVersion": "1.0",
        "harnessKind": "fixture",
        "supportedProtocolVersions": ["1.0"],
        "adapterTier": tier,
        "capabilities": {
            "stageControl": True,
            "streamingChat": chat,
            "attachments": chat,
            "approvalBridge": chat,
            "tearCompaction": companion,
            "letterHistory": {"search": companion, "continue": companion},
            "relationshipProfileSync": companion,
            "memoCorrection": companion,
            "proactiveSchedule": companion,
        },
    })
    assert hello["grantedTier"] == tier
    seq = 0
    headers = {"Authorization": "Bearer " + endpoint["token"]}
    async with connect(endpoint["wsUrl"], additional_headers=headers, proxy=None) as socket:
        async for raw in socket:
            frame = json.loads(raw)
            action = frame["type"]
            payload = frame["payload"]
            if action == "ambient.pulse":
                post(endpoint, "/v1/stage/perform", {
                    "correlationId": "conformance_performance", "roleId": payload["roleId"], "actionId": "nod",
                })
            elif action == "letter.send":
                common = {
                    "roleId": payload["roleId"], "letterId": payload["letterId"],
                    "runId": "run_fixture", "messageId": "message_reply",
                }
                post(endpoint, "/v1/commands/turn.started",
                    {**common, "mainChannelId": payload["mainChannelId"]})
                post(endpoint, "/v1/commands/turn.delta",
                    {**common, "channel": "text", "delta": "Synthetic reply."})
                post(endpoint, "/v1/commands/turn.completed",
                    {**common, "finalText": "Synthetic reply."})
            elif action in {"letter.tear", "letter.history.continue", "journal.memo.corrected"}:
                data = None
                if action == "letter.tear":
                    data = {
                        "mainChannelId": payload["mainChannelId"], "indexRevision": 2,
                        "sealedLetter": {"letterId": payload["letterId"]},
                        "activeLetter": {"letterId": "next_fixture"},
                    }
                elif action == "letter.history.continue":
                    assert payload.get("mode", "branch_new") == "branch_new"
                    data = {
                        "mainChannelId": payload["mainChannelId"], "indexRevision": 3,
                        "activeLetter": {"letterId": "branch_fixture", "resumedFromLetterId": payload["letterId"]},
                    }
                seq += 1
                await socket.send(json.dumps({
                    "id": frame["id"], "type": action, "protocolVersion": "1.0", "seq": seq,
                    "timestampUtc": datetime.now(timezone.utc).isoformat(),
                    "payload": {"ok": True, "data": data, "error": None},
                }))


if __name__ == "__main__":
    asyncio.run(run(sys.argv[1]))
