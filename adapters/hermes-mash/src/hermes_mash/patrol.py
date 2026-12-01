"""Native Hermes Cron jobs and silent journal collection."""

from contextlib import suppress
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
import sys
from urllib.parse import urlsplit

from .proactive import Policy, eligible_slot
from .stage import audit
from .state import Fault, State, safe_path, utcnow


def cron_now():
    try:
        from hermes_time import now
    except ImportError:
        return datetime.now().astimezone()
    return now()


async def native_search(topic, tool):
    if tool != "web_search":
        raise Fault("PATROL_SEARCH_TOOL_UNSUPPORTED", "Select the provider for the native Hermes web_search tool.")
    from .hermes import worker

    output = await worker(sys.executable, "-m", "hermes_mash.native_search",
                          input_data=topic.encode(), capture=True, timeout=60)
    return json.loads(output)


async def collect_topics(state, role, config, now, *, search=None, scheduled=False):
    if not config.get("enabled", True) or not config.get("topics"):
        return False
    expression = config.get("cron", "0 9 * * *")
    slot = eligible_slot(expression, now, scheduled or config.get("catch_up_on_startup", True))
    fields = expression.split()
    daily = fields[2:] == ["*", "*", "*"] and all(part.isdigit() for part in fields[:2])
    if not slot or not Policy(state, {}).claim_patrol(role, now, slot, daily=daily):
        return False
    wrote = False
    search = search or native_search
    audit("patrol", "started")
    for topic in config["topics"]:
        try:
            rows = await search(topic, config.get("search_tool", "web_search"))
            for row in rows[:3]:
                wrote |= save_topic(state, role, row)
        except (Fault, OSError, ValueError, TypeError, KeyError, TimeoutError):
            audit("patrol", "failed", code="HERMES_PATROL_SEARCH_FAILED")
    audit("patrol", "finished")
    return wrote


def save_topic(state, role, row):
    title = " ".join(row["title"].split())[:200]
    url = row["url"][:2048]
    excerpt = " ".join(row["body"].split())[:1000]
    parsed = urlsplit(url)
    if not title or not excerpt or parsed.scheme not in {"http", "https"} or not parsed.hostname or parsed.username:
        return False
    stamp = utcnow()
    key = "top_" + sha256(url.encode()).hexdigest()[:32]
    with state.transaction(role, "journal.json", write=True) as data:
        entries = data.setdefault("entries", {})
        if any(entry["chapter"] == "topics" and
               (entry["title"].casefold() == title.casefold() or (entry.get("source") or {}).get("url") == url)
               for entry in entries.values()):
            return False
        entries[key] = {"id": key, "roleId": role, "chapter": "topics", "title": title,
                        "bodyMarkdown": excerpt + "\n\n前辈，这条资料我先夹在手记里。",
                        "verificationStatus": "auto_noted",
                        "source": {"platform": "web", "title": title, "url": url, "capturedAtUtc": stamp},
                        "createdAtUtc": stamp, "updatedAtUtc": stamp}
    return True


async def scheduled(kind="patrol"):
    import aiohttp
    from .hermes import semantic_ids
    from .settings import hermes_home, settings
    from .stage import StageClient, stage_root
    from .state import new_id

    config = settings()
    role = config.get("role_id", "official.mash")
    state = State(hermes_home() / "mash-data")
    now = cron_now()
    if kind == "patrol" and not await collect_topics(state, role, config.get("patrol", {}), now, scheduled=True):
        return
    with suppress(OSError, Fault, KeyError):
        async with aiohttp.ClientSession(timeout=aiohttp.ClientTimeout(total=8), trust_env=False) as http:
            client = StageClient(stage_root(), http)
            if kind == "diary":
                if not config.get("diary", {}).get("enabled", True):
                    return
                focus_minutes = None
                with suppress(OSError, Fault, KeyError):
                    focus = await client.request("GET", "/v1/focus/state")
                    if isinstance(focus, dict) and type(focus.get("todayMinutes")) is int:
                        focus_minutes = focus["todayMinutes"]
                if not save_diary(state, role, now, focus_minutes):
                    return
            await client.request("POST", "/v1/journal/sync-snapshot", {"roleId": role, "entries": state.entries(role)})
            if "write_journal" in semantic_ids(state.persona(role), "actions"):
                await client.request("POST", "/v1/stage/perform",
                                     {"roleId": role, "correlationId": new_id("perf"), "actionId": "write_journal"})


def save_diary(state, role, now, focus_minutes):
    turns = state.daily_turn_count(role, now)
    if turns == 0 and not focus_minutes:
        return False
    key = "diary_" + now.date().isoformat()
    notes = [f"今天交换了 {turns} 轮信笺。"]
    if focus_minutes is not None:
        notes.append(f"完成了 {focus_minutes} 分钟专注。")
    stickers = {item.get("id") for item in state.persona(role).get("stickers", []) if isinstance(item, dict)}
    stamp = utcnow()
    with state.transaction(role, "journal.json", write=True) as data:
        entries = data.setdefault("entries", {})
        if key in entries:
            return False
        entries[key] = {"id": key, "roleId": role, "chapter": "diary", "title": f"{now.date()} 的手记",
                        "bodyMarkdown": "\n\n".join(notes), "verificationStatus": "auto_noted",
                        "stickerId": "mash_notebook" if "mash_notebook" in stickers else None,
                        "createdAtUtc": stamp, "updatedAtUtc": stamp}
    return True


def install_cron(home, config):
    patrol = config.get("patrol", {})
    diary = config.get("diary", {})
    ensure_job(home, "patrol", patrol.get("cron", "0 9 * * *"), patrol.get("catch_up_on_startup", True))
    ensure_job(home, "diary", diary.get("daily_summary_cron", "30 22 * * *"), False)


def ensure_job(home, kind, schedule, catch_up):
    from cron import jobs

    name = "mash-desk-kit-" + kind
    filename = name + ".py"
    folder = safe_path(Path(home) / "scripts")
    folder.mkdir(parents=True, exist_ok=True)
    script = safe_path(folder / filename)
    source = f"import asyncio\nfrom hermes_mash.patrol import scheduled\n\nasyncio.run(scheduled({kind!r}))\n"
    if script.exists():
        if script.read_text(encoding="utf-8") != source:
            raise Fault("HERMES_CRON_SCRIPT_CONFLICT")
    else:
        with script.open("x", encoding="utf-8") as stream:
            stream.write(source)
    matches = [job for job in jobs.list_jobs(include_disabled=True) if job.get("name") == name]
    if len(matches) > 1 or any(job.get("script") != filename or job.get("no_agent") is not True for job in matches):
        raise Fault("HERMES_CRON_JOB_CONFLICT")
    if matches:
        current = matches[0]
        if (current["schedule"].get("expr"), current["catch_up"], current["interpreter"]) != (schedule, catch_up, sys.executable):
            jobs.update_job(current["id"], {"schedule": schedule, "catch_up": catch_up, "interpreter": sys.executable})
    else:
        jobs.create_job(prompt=None, schedule=schedule, name=name, deliver="local", script=filename,
                        no_agent=True, catch_up=catch_up, interpreter=sys.executable)
