"""Native Hermes Cron scheduling, patrol supervision, and evening journal."""

from contextlib import suppress
from datetime import datetime
from hashlib import sha256
import json
from pathlib import Path
import re
import sys

from .generation import Generator, activity, grounded_context, select_diary_visual, write_diary
from .hermes import semantic_ids, worker
from .proactive import Policy, eligible_slot
from .settings import patrol_profile
from .stage import StageClient, audit, stage_root
from .state import Fault, State, bounded_text, new_id, safe_path, utcnow


PATROL_TIMEOUT = 75
_DAILY_DIARY_LIMIT = 4800


def cron_now():
    try:
        from hermes_time import now
    except ImportError:
        return datetime.now().astimezone()
    return now()


async def run_patrol(state, role, config, now, *, scheduled=False):
    patrol = config.get("patrol", {})
    if (not patrol_profile(config) or not patrol.get("enabled", True)
            or role != config.get("role_id", "official.mash")):
        return False
    slot = eligible_slot(patrol.get("cron", "0 9 * * *"), now, scheduled or patrol.get("catch_up_on_startup", True))
    if not slot or not Policy(state, {}).claim_patrol(role, now, slot):
        return False
    run_id = new_id("patrol")
    audit("patrol", "started", request_id=run_id)
    try:
        await worker(sys.executable, "-m", "hermes_mash.patrol_worker", role, timeout=PATROL_TIMEOUT)
    except (Fault, OSError, TimeoutError) as error:
        code = "PATROL_TIMEOUT" if isinstance(error, TimeoutError) else "PATROL_WORKER_FAILED"
        audit("patrol", "skipped", code=code, request_id=run_id)
        return False
    audit("patrol", "finished", request_id=run_id)
    return True


async def scheduled(kind="patrol"):
    import aiohttp
    from .settings import data_root, gateway_config, native_config, settings

    native = native_config()
    config = settings(native)
    role = config.get("role_id", "official.mash")
    state = State(data_root())
    now = cron_now()
    if kind == "patrol":
        await run_patrol(state, role, config, now, scheduled=True)
        return
    if kind != "diary" or not config.get("diary", {}).get("enabled", True):
        return
    async with aiohttp.ClientSession(timeout=aiohttp.ClientTimeout(total=8), trust_env=False) as http:
        client = StageClient(stage_root(), http)
        facts = await activity(client, now)
        generator = Generator(http, config["generation_profile"], gateway_config(native)) if config.get("generation_profile") else None
        if await save_diary(state, role, now, facts, generator):
            await sync_diary(client, state, role)


async def sync_diary(client, state, role):
    with suppress(OSError, Fault, KeyError):
        await client.request("POST", "/v1/journal/sync-snapshot", {"roleId": role, "entries": state.entries(role)})
        if "write_journal" in semantic_ids(state.persona(role), "actions"):
            await client.request("POST", "/v1/stage/perform",
                                 {"roleId": role, "correlationId": new_id("perf"), "actionId": "write_journal"})


async def save_diary(state, role, now, facts, generator=None, *, supplement=False, still_current=None):
    if generator is None:
        audit("diary", "skipped", code="DIARY_GENERATOR_UNCONFIGURED")
        return False
    turns = state.daily_turn_count(role, now)
    focus_minutes = facts["todayMinutes"]
    if turns == 0 and not focus_minutes and not facts["completedToday"]:
        return False
    date = now.date().isoformat()
    key = "diary_" + date
    persona = state.persona(role)
    with state.transaction(role, "journal.json", write=not supplement) as data:
        entries = data.setdefault("entries", {})
        previous = entries.get(key)
        if any(item["entryId"] == key for item in data.get("corrections", {}).values()):
            return False
        if supplement:
            last_input = data.get("supplementInputs", {}).get(key)
            # Supplements are explicit and apply only to an existing automatic page for this date.
            if (not previous or previous.get("roleId") != role or previous.get("id") != key or previous.get("chapter") != "diary"
                    or previous.get("verificationStatus") != "auto_noted"):
                return False
        else:
            if previous or data.get("lastDiaryAttempt") == date:
                return False
            data["lastDiaryAttempt"] = date

    profile = state.profile(role)
    season = "冬春夏秋"[(now.month % 12) // 3]
    context = {**grounded_context(state, role, persona, profile), **facts, "date": date,
               "weekday": "一二三四五六日"[now.weekday()], "season": season,
               "letters": state.proactive_turns(role, now, today_only=True)}
    if previous:
        # A retried request can yield different prose. Compare the evidence before
        # adding the mutable page, and commit only the digest with a successful append.
        digest = sha256(json.dumps(context, sort_keys=True, separators=(",", ":")).encode()).hexdigest()
        if digest == last_input:
            return False
        context["todayDiary"] = bounded_text(previous["bodyMarkdown"], _DAILY_DIARY_LIMIT)
    body = await write_diary(generator, context)
    if not body or (still_current and not still_current()):
        return False
    if previous:
        # Only append novel paragraphs. Avoid duplicating exact text across retries.
        existing = previous["bodyMarkdown"]
        seen = {" ".join(paragraph.split()) for paragraph in re.split(r"\n\s*\n", existing)}
        novel = []
        for paragraph in re.split(r"\n\s*\n", body):
            normalized = " ".join(paragraph.split())
            if normalized and normalized not in seen:
                seen.add(normalized)
                novel.append(paragraph.strip())
        merged = "\n\n".join([existing, *novel])
        if not novel or len(merged) > _DAILY_DIARY_LIMIT:
            return False
        entry = {**previous, "bodyMarkdown": merged, "updatedAtUtc": utcnow()}
    else:
        stamp = utcnow()
        entry = {"id": key, "roleId": role, "chapter": "diary", "title": f"{date} 的手记",
                 "bodyMarkdown": body, "verificationStatus": "auto_noted", "stickerId": None,
                 "createdAtUtc": stamp, "updatedAtUtc": stamp}
    if persona.get("roleId") == role and not entry.get("stickerId") and not entry.get("visualId"):
        entry.update(await select_diary_visual(generator, persona, entry["bodyMarkdown"]))
    if still_current and not still_current():
        return False

    with state.transaction(role, "journal.json", write=True) as data:
        entries = data.setdefault("entries", {})
        if any(item["entryId"] == key for item in data.get("corrections", {}).values()):
            return False
        if entries.get(key) != previous or (not supplement and data.get("lastDiaryAttempt") != date):
            return False
        entries[key] = entry
        if supplement:
            data.setdefault("supplementInputs", {})[key] = digest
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
