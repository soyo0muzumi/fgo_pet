"""Follow one user-approved patrol brief in its owning Hermes Bot Chat."""
from contextlib import closing
from dataclasses import dataclass
from datetime import datetime
from hashlib import sha256
import json
from urllib.parse import quote
import re
import sqlite3

from .hermes import Gateway
from .state import Fault, safe_path

ID = re.compile(r"[A-Za-z0-9][A-Za-z0-9_:.\-]{0,127}")
DIGEST = re.compile(r"[a-f0-9]{64}")


@dataclass(frozen=True)
class BriefRoute:
    role: str
    topic: str
    session: str
    message: str
    digest: str
    gateway: Gateway

    def __post_init__(self):
        if not all(isinstance(x, str) and ID.fullmatch(x) for x in (self.role, self.topic, self.session)):
            raise Fault("HERMES_BRIEF_BINDING_INVALID")
        if not isinstance(self.message, str) or not re.fullmatch(r"[1-9][0-9]{0,18}", self.message):
            raise Fault("HERMES_BRIEF_BINDING_INVALID")
        if not isinstance(self.digest, str) or not DIGEST.fullmatch(self.digest):
            raise Fault("HERMES_BRIEF_BINDING_INVALID")

    async def verify(self):
        # Read only the user-approved message, including after transcript compaction.
        response = await self.gateway.json("GET", f"/api/sessions/{self.session}/messages/{self.message}")
        if not isinstance(response, dict) or response.get("session_id") != self.session:
            raise Fault("HERMES_BRIEF_SESSION_MISMATCH")
        row = response.get("data")
        if (not isinstance(row, dict) or row.get("role") not in {"user", "assistant"}
                or str(row.get("id")) != self.message or not isinstance(row.get("content"), str)
                or sha256(row["content"].encode()).hexdigest() != self.digest):
            raise Fault("HERMES_BRIEF_NOT_FOUND")


def load_brief_route(http, state_root, hermes_home):
    # Opt in manually from a verified receipt; never select a session from UX input.
    binding = safe_path(state_root / "dialogue-brief-route.json")
    if not binding.is_file():
        return None
    if binding.stat().st_size > 4096:
        raise Fault("HERMES_BRIEF_BINDING_INVALID")
    try:
        data = json.loads(binding.read_text(encoding="utf-8-sig"))
    except (ValueError, OSError) as error:
        raise Fault("HERMES_BRIEF_BINDING_INVALID") from error
    if not isinstance(data, dict) or set(data) != {"role", "topic", "session", "message", "digest"}:
        raise Fault("HERMES_BRIEF_BINDING_INVALID")
    env = safe_path(hermes_home / ".env")
    if not env.is_file() or env.stat().st_size > 1024 * 1024:
        raise Fault("HERMES_BRIEF_PROFILE_UNAVAILABLE")
    keys = re.findall(r"^API_SERVER_KEY[ \t]*=[ \t]*['\"]?([A-Za-z0-9_./+=-]{12,256})['\"]?[ \t]*$",
                      env.read_text(encoding="utf-8-sig"), re.M)
    if len(keys) != 1:
        raise Fault("HERMES_BRIEF_PROFILE_UNAVAILABLE")
    return BriefRoute(**data, gateway=Gateway(http, "http://127.0.0.1:8642", keys[0]))


CRON_BRIEF_NAME = "AI 工具更新"
CRON_ROLES = {"official.mash", "official.mash.paladin"}


@dataclass(frozen=True)
class CronBrief:
    route: BriefRoute
    text: str
    stamp: str


def read_bounded_json(path, max_bytes):
    with safe_path(path).open("rb") as stream:
        raw = stream.read(max_bytes + 1)
    if len(raw) > max_bytes:
        raise ValueError("Oversized native record")
    return json.loads(raw.decode("utf-8-sig"))


class CronBriefInbox:
    """Project only settled AI-news deliveries in the named Mash profile."""
    def __init__(self, profile, gateway):
        self.home = safe_path(profile).resolve()
        self.gateway = gateway

    def receipt(self):
        try:
            jobs = read_bounded_json(self.home / "cron/jobs.json", 2_000_000)["jobs"]
            job, = [row for row in jobs if row.get("name") == CRON_BRIEF_NAME and row.get("enabled") is True
                    and row.get("deliver") == "bot-chat:mash" and row.get("no_agent") is False]
            job_id = job["id"]
            if not re.fullmatch(r"[a-f0-9]{12}", job_id):
                return None
            db = safe_path(self.home / "cron/executions.db")
            with closing(sqlite3.connect(db.as_uri() + "?mode=ro", uri=True, timeout=.75)) as conn:
                row = conn.execute(
                    "SELECT id, finished_at FROM executions WHERE job_id=? AND status='completed' "
                    "AND delivery_outcome='delivered' ORDER BY julianday(claimed_at) DESC, id DESC LIMIT 1",
                    (job_id,)).fetchone()
            if not row or not re.fullmatch(r"[a-f0-9]{32}", row[0]):
                return None
            run_id, stamp = row
            if datetime.fromisoformat(stamp).utcoffset() is None:
                return None
            home = str(self.home)
            # Hermes' delivery key ties this exact execution to its recipient profile.
            key = sha256(json.dumps([home, job_id, run_id, home], ensure_ascii=False,
                                    separators=(",", ":")).encode()).hexdigest()
            record = read_bounded_json(self.home / "runtime/bot_live_delivery" / f"{key}.json", 65536)
            sid, content = record["session_id"], record["message"]
            if (record.get("delivery_id") != key or record.get("status") != "settled"
                    or record.get("notification_category", "result") != "result"
                    or record.get("profile_home") != home or not ID.fullmatch(sid)
                    or not isinstance(content, str) or len(content) > 24000):
                return None
            heading, sep, text = content.partition("\n\n")
            if not sep or not heading.startswith(f'[Cronjob "{CRON_BRIEF_NAME}" output — ') or not text.strip():
                return None
            return key, sid, content, text.strip(), stamp
        except (OSError, ValueError, TypeError, KeyError, AttributeError, sqlite3.Error, Fault):
            return None

    async def latest(self, role, *, seen=lambda _: False):
        if role not in CRON_ROLES:
            return None
        import asyncio
        receipt = await asyncio.to_thread(self.receipt)
        if receipt is None:
            return None
        key, sid, content, text, stamp = receipt
        topic = "cron_brief_" + key[:32]
        if seen(topic):
            return None
        # A native Bot Chat may do many tool calls before settling its response.
        # Look only within this receipt's session, at most two bounded pages.
        path = f"/api/sessions/{sid}/messages?order=latest&limit=100&include_compacted=true&tool_preview_chars=32"
        cursor = None
        matches = []
        for _ in range(2):
            suffix = "&before_cursor=" + quote(cursor, safe="") if cursor else ""
            found = await self.gateway.json("GET", path + suffix)
            if not isinstance(found, dict) or found.get("session_id") != sid:
                return None
            rows = found.get("data")
            if not isinstance(rows, list) or len(rows) > 100:
                return None
            matches = [row for row in rows if isinstance(row, dict) and row.get("role") == "user"
                       and row.get("content") == content]
            if matches:
                break
            next_cursor = (found.get("pagination") or {}).get("next_cursor")
            if not isinstance(next_cursor, str) or not 0 < len(next_cursor) <= 256 or next_cursor == cursor:
                break
            cursor = next_cursor
        if len(matches) != 1:
            return None
        route = BriefRoute(role, topic, sid, str(matches[0].get("id")),
                           sha256(content.encode()).hexdigest(), self.gateway)
        await route.verify()
        return CronBrief(route, text, stamp)

    def route(self, role, letter):
        proof = letter.get("cronBriefProof")
        if not isinstance(proof, dict) or role not in CRON_ROLES:
            return None
        return BriefRoute(role, letter.get("briefTopicId"), letter.get("sessionId"),
                          proof.get("message"), proof.get("digest"), self.gateway)
