"""Bounded companion generation using a dedicated zero-tool Hermes Gateway."""

import asyncio
from contextlib import suppress
from io import StringIO
import json
import re

import aiohttp
from ruamel.yaml import YAML, YAMLError

from .hermes import split_sticker_header, sticker_catalog
from .settings import generation_profile_name, hermes_home
from .stage import audit
from .state import RELATIONSHIP_FIELDS, Fault, bounded_fields, bounded_text, local_date, safe_path


_CARE_PRESSURE = re.compile(
    r"连胜|连续打卡|惩罚|好感(?:度|等级)|别(?:偷懒|放弃|拖延)|"
    r"(?:应该|必须|还得|抓紧|赶紧|务必|快去|继续|记得)(?:再|把|去|完成|做|努力|开始|工作|加油|坚持)|"
    r"(?:你|前辈)(?:必须|应该|还得|得赶快)|辜负|让我失望|落后[了啦]?|白费"
)
_LINK_OR_MARKUP = re.compile(r"https?://|www\.|[\[\]<>`#]|\b(?:file|ftp):", re.IGNORECASE)
_GENERATION_TIMEOUT_SECONDS = 25


def generation_endpoint(name, primary, *, home=None):
    """Bind the client to a separate listener with an explicit empty server-side toolset."""
    if not generation_profile_name(name):
        raise Fault("GENERATION_PROFILE_UNAVAILABLE")
    home = home or hermes_home()
    if home.parent.name == "profiles":
        home = home.parent.parent
    folder = safe_path(home / "profiles" / name)
    path = safe_path(folder / "config.yaml")
    try:
        with path.open("rb") as stream:
            raw = stream.read(65537)
        if len(raw) > 65536:
            raise ValueError()
        config = YAML(typ="safe").load(raw)
        extra = config["platforms"]["api_server"]["extra"]
        memory = config["memory"]
        port, key = extra["port"], extra.get("key")
        if key is None:
            from dotenv import dotenv_values
            with safe_path(folder / ".env").open(encoding="utf-8-sig") as stream:
                dotenv = stream.read(16385)
            if len(dotenv) > 16384:
                raise ValueError()
            key = dotenv_values(stream=StringIO(dotenv), interpolate=False).get("API_SERVER_KEY")
        base = f"http://127.0.0.1:{port}"
        if (type(port) is not int or not 1 <= port <= 65535 or extra.get("host") != "127.0.0.1"
                or base == primary[0] or extra.get("model_name") != name
                or not isinstance(key, str) or not 32 <= len(key) <= 256 or not key.isascii()
                or not all(char.isalnum() or char in "-_=" for char in key) or key == primary[1]
                or config["platform_toolsets"]["api_server"] != []
                or config.get("gateway", {}).get("standalone") is not True
                or config.get("gateway", {}).get("multiplex_profiles") is not False
                or config.get("multiplex_profiles") is True
                or type(config.get("agent", {}).get("max_turns")) is not int
                or config["agent"]["max_turns"] != 1
                or config.get("mcp_servers") or memory.get("provider") not in {None, "", "builtin"}
                or memory.get("memory_enabled") is not False or memory.get("user_profile_enabled") is not False):
            raise ValueError()
    except (OSError, ValueError, KeyError, TypeError, AttributeError, YAMLError) as error:
        raise Fault("GENERATION_PROFILE_UNAVAILABLE") from error
    return base, key


class Generator:
    def __init__(self, http, name, primary):
        self.http, self.name, self.primary = http, name, primary

    async def generate(self, instructions, data, *, limit):
        audit("proactive.generation", "requested")
        try:
            base, key = generation_endpoint(self.name, self.primary)
            headers = {"Authorization": "Bearer " + key}
            timeout = aiohttp.ClientTimeout(total=_GENERATION_TIMEOUT_SECONDS)

            async def request(method, path, payload=None):
                async with self.http.request(method, base + path, headers=headers, json=payload,
                                             timeout=timeout, allow_redirects=False) as response:
                    if response.status != 200:
                        raise Fault("GENERATION_GATEWAY_UNAVAILABLE")
                    try:
                        await response.content.readexactly(65537)
                    except asyncio.IncompleteReadError as end:
                        return json.loads(end.partial)
                    raise Fault("GENERATION_OUTPUT_LIMIT")

            async with asyncio.timeout(_GENERATION_TIMEOUT_SECONDS):
                models = (await request("GET", "/v1/models"))["data"]
                tools = await request("GET", "/v1/toolsets")
                if (not isinstance(models, list) or not models or models[0]["id"] != self.name
                        or tools["platform"] != "api_server" or not tools["data"]
                        or any(item["enabled"] is not False for item in tools["data"])):
                    raise Fault("GENERATION_GATEWAY_UNSAFE")
                payload = {"model": self.name, "stream": False, "messages": [
                    {"role": "system", "content": instructions},
                    {"role": "user", "content": json.dumps(data, ensure_ascii=False)},
                ]}
                result = (await request("POST", "/v1/chat/completions", payload))["choices"][0]
            message = result["message"]
            text = message.get("content")
            if (result.get("finish_reason") != "stop" or message.get("tool_calls") or message.get("function_call")
                    or not isinstance(text, str) or not 0 < len(text.strip()) <= limit):
                raise Fault("GENERATION_OUTPUT_INVALID")
            audit("proactive.generation", "completed")
            return text.strip()
        except TimeoutError:
            audit("proactive.generation", "skipped", code="GENERATION_TIMEOUT")
            return None
        except (Fault, OSError, ValueError, KeyError, IndexError, TypeError, AttributeError,
                aiohttp.ClientError) as error:
            code = error.error["code"] if isinstance(error, Fault) else "GENERATION_GATEWAY_UNAVAILABLE"
            audit("proactive.generation", "skipped", code=code)
            return None


async def activity(client, now):
    async def read(path, params=None):
        with suppress(Fault, OSError, KeyError, ValueError):
            return await client.request("GET", path, params=params)
        return None

    focus, todo = await asyncio.gather(read("/v1/focus/state"), read("/v1/todo/items", {"filter": "done"}))
    minutes = focus.get("todayMinutes") if isinstance(focus, dict) else None
    completed = [bounded_text(row.get("title"), 80) for row in todo if isinstance(row, dict)
                 and local_date(row.get("completedAt"), now) == now.date()] if isinstance(todo, list) else []
    return {"todayMinutes": minutes if type(minutes) is int and 0 <= minutes <= 1440 else None,
            "completedToday": [title for title in completed if title][:5]}


def grounded_context(state, role, persona, profile):
    corrections = {item["correctionId"]: item for item in (*state.corrections(role), *(profile.get("memoryCorrections") or []))
                   if isinstance(item, dict) and isinstance(item.get("correctionId"), str)}
    latest = sorted(corrections.values(), key=lambda item: item.get("updatedAtUtc") or "")[-8:]
    return {
        "persona": {key: bounded_text(persona.get(key), limit) for key, limit in
                    (("roleName", 80), ("userNickname", 60), ("personaPrompt", 1000))},
        "relationship": {key: bounded_fields(profile.get(key)) for key in RELATIONSHIP_FIELDS},
        "memoryCorrections": [{key: bounded_text(item.get(key), 180)
                               for key in ("action", "wrongClaim", "correctedFact")} for item in latest],
    }


def diary_text(raw, persona):
    if not raw:
        return None
    sticker, body = split_sticker_header(raw) or (None, "")
    if sticker and sticker not in sticker_catalog(persona):
        sticker = None
    body = body.strip()
    if 150 <= len(re.sub(r"\s+", "", body)) <= 250 and not _LINK_OR_MARKUP.search(body):
        return body, sticker
    return None


def care_text(raw):
    if not raw:
        return None
    text = " ".join(raw.split())
    sentences = [part for part in re.split(r"[。！？!?]+", text) if part.strip()]
    if (len(text) <= 120 and 1 <= len(sentences) <= 2 and not _LINK_OR_MARKUP.search(text)
            and not _CARE_PRESSURE.search(text) and bounded_text(text, 120) == text):
        return text
    return None
