"""Read adapter settings from the active Hermes profile."""

import os
from pathlib import Path
import re

from croniter import croniter
from ruamel.yaml import YAML

from .state import Fault, safe_path


def hermes_home():
    try:
        from hermes_constants import get_hermes_home
    except ImportError:
        return Path(os.environ.get("HERMES_HOME") or Path.home() / ".hermes")
    return get_hermes_home()


def data_root():
    desktop = os.environ.get("MASH_DESKTOP_STATE")
    if desktop is None:
        return hermes_home() / "mash-data"
    root = Path(desktop)
    if not root.is_absolute() or ".." in root.parts:
        raise Fault("INVALID_STAGE_ROOT")
    return safe_path(root / "mash-data")


def native_config():
    path = hermes_home() / "config.yaml"
    if not path.is_file():
        return {}
    return YAML(typ="safe").load(path.read_text(encoding="utf-8-sig")) or {}


def generation_profile_name(value):
    return (isinstance(value, str) and re.fullmatch(r"[a-z][a-z0-9-]{0,39}", value) is not None
            and value not in {"default", "hermes"})


def settings(config=None):
    config = native_config() if config is None else config
    data = (config.get("plugins", {}).get("entries", {}).get("hermes-mash", {}).get("config") or {}).copy()
    proactive = data.get("proactive", {})
    patrol = data.get("patrol", {})
    if "generation_profile" in data and not generation_profile_name(data["generation_profile"]):
        raise Fault("INVALID_HERMES_MASH_CONFIG")
    if data.get("tts_mode", "off") not in {"off", "proactive_only", "all_replies"}:
        raise Fault("INVALID_HERMES_MASH_CONFIG")
    if proactive.get("mode", "gentle") not in {"off", "gentle", "active"}:
        raise Fault("INVALID_HERMES_MASH_CONFIG")
    for key, default, upper in (("min_cooldown_minutes", 30, 180), ("daily_budget", 8, 100)):
        value = proactive.get(key, default)
        if type(value) is not int or not 0 <= value <= upper:
            raise Fault("INVALID_HERMES_MASH_CONFIG")
    expressions = (patrol.get("cron", "0 9 * * *"),
                   data.get("diary", {}).get("daily_summary_cron", "30 22 * * *"))
    topics = patrol.get("topics", [])
    if (any(not isinstance(expr, str) or len(expr.split()) != 5 or not croniter.is_valid(expr) for expr in expressions)
            or not isinstance(topics, list) or len(topics) > 20
            or any(not isinstance(topic, str) or not 0 < len(topic) <= 300 for topic in topics)
            or patrol.get("search_tool", "web_search") != "web_search"):
        raise Fault("INVALID_HERMES_MASH_CONFIG")
    return data


def gateway_config(config):
    extra = config.get("platforms", {}).get("api_server", {}).get("extra", {})
    try:
        from hermes_cli.config import get_env_value_prefer_dotenv
    except ImportError:
        def get_env_value_prefer_dotenv(name):
            return os.environ.get(name)

    port = extra.get("port") or get_env_value_prefer_dotenv("API_SERVER_PORT") or 8642
    key = extra.get("key") or get_env_value_prefer_dotenv("API_SERVER_KEY")
    if key and (not isinstance(key, str) or any(char in key for char in "\r\n")):
        raise Fault("INVALID_HERMES_GATEWAY_KEY")
    return f"http://127.0.0.1:{int(port)}", key


async def correct_native_memory(payload, action):
    """Apply a user-confirmed change only to an exactly matched curated-memory entry."""
    import asyncio
    from .stage import audit

    def write():
        from tools.memory_tool import load_on_disk_store

        wrong = payload.get("targetClaim") if action == "journal.memo.deleted" else payload.get("wrongClaim")
        if not isinstance(wrong, str) or not wrong.strip():
            return False
        store = load_on_disk_store()
        if wrong not in store.memory_entries:
            return False
        if action == "journal.memo.deleted":
            result = store.remove("memory", wrong, matched_entry=wrong)
        else:
            result = store.replace("memory", wrong, payload["correctedFact"], matched_entry=wrong)
        return result.get("success") is True

    try:
        saved = await asyncio.to_thread(write)
        audit("memory.correction", "applied" if saved else "overlay", request_id=payload["correctionId"])
    except (ImportError, ValueError, OSError, RuntimeError):
        audit("memory.correction", "overlay", code="NATIVE_MEMORY_UNAVAILABLE",
              request_id=payload["correctionId"])
