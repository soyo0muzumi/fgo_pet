"""Local-clock jobs for the connected personal desktop. No shared cron registration."""
from dataclasses import dataclass
from datetime import date, timedelta
import json

from .state import Fault, local_date, safe_path
from .topic_research import INTERESTS, WORK


@dataclass(frozen=True)
class Options:
    search: bool = False
    paused: bool = False
    daily: bool = True
    weekly: bool = True
    limit: int = 4
    search_since: int = 0
    diary_since: int = 0
    weekly_since: int = 0


def read_options(root):
    closed = Options(paused=True, limit=0)
    try:
        path = safe_path(root / "stage-r4-preferences.json")
        if not path.exists():
            return Options()
        if path.stat().st_size > 16384:
            return closed
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        if not isinstance(data, dict):
            return closed
        flags = [data.get(key, default) for key, default in (
            ("topicSearch", False), ("routinePaused", False), ("dailyNotes", True), ("weeklyReview", True))]
        times = [data.get(key, 0) for key in ("searchSince", "diarySince", "weeklySince")]
        limit = data.get("invitationLimit", 4)
        if (any(type(v) is not bool for v in flags) or type(limit) is not int or limit not in (0, 2, 4, 8)
                or any(type(t) is not int or t < 0 for t in times)):
            return closed
        return Options(*flags, limit, *times)
    except (Fault, OSError, ValueError, RecursionError):
        return closed


@dataclass(frozen=True)
class Task:
    kind: str
    day: date

    @property
    def key(self):
        return self.day.isoformat() + "_" + self.kind


def claim(state, role, now, options):
    if now.hour < 8 or (now.hour, now.minute) >= (23, 30):
        return None
    due = []
    for hour, kind in ((9, "morning"), (15, "followup"), (20, "interest")):
        at = now.replace(hour=hour, minute=30, second=0, microsecond=0)
        if at <= now:
            due.append((Task(kind, now.date()), at))
    slots = [(task, i == len(due) - 1 and options.search and at.timestamp() >= options.search_since)
             for i, (task, at) in enumerate(due)]
    if now.weekday() == 6:
        at = now.replace(hour=21, minute=30, second=0, microsecond=0)
        if now >= at:
            slots.insert(0, (Task("week", now.date()), options.weekly and at.timestamp() >= options.weekly_since))
    at = now.replace(hour=22, minute=30, second=0, microsecond=0)
    if now >= at:
        slots.insert(0, (Task("diary", now.date()), options.daily and at.timestamp() >= options.diary_since))
    previous = at - timedelta(days=1)
    yesterday = Task("diary", previous.date())
    with state.transaction(role, "routine.json") as ledger:
        check_previous = ledger.get(yesterday.key, {}).get("status") in (None, "failed")
    if check_previous:
        slots.append((yesterday, options.daily and previous.timestamp() >= options.diary_since
                      and bool(state.daily_turn_count(role, previous))))

    def ready(rows, task):
        row = rows.get(task.key)
        return not row or (row["status"] == "failed" and row["attempts"] < 2 and now.timestamp() >= row["next"])

    if not any(ready(ledger, task) for task, _ in slots):
        return None
    selected = None
    with state.transaction(role, "routine.json", write=True) as rows:
        cutoff = (now.date() - timedelta(days=8)).isoformat()
        for key in list(rows):
            if key[:10] < cutoff:
                del rows[key]
        for task, enabled in slots:
            if not ready(rows, task):
                continue
            if options.paused or not enabled:
                rows[task.key] = {"status": "skipped"}
            elif selected is None:
                selected = task
                row = rows.setdefault(task.key, {})
                row.update(status="running", attempts=row.get("attempts", 0) + 1, at=now.timestamp())
    return selected


def finish(state, role, task, now, status, code=None, calls=0):
    with state.transaction(role, "routine.json", write=True) as rows:
        row = rows.get(task.key)
        if row and row["status"] == "running":
            row.update(status=status, code=code, calls=row.get("calls", 0) + calls,
                       next=now.timestamp() + 300 if status == "failed" and row["attempts"] < 2 else None)


def recent(state, role, now):
    for item in state.entries(role):
        day = local_date(item.get("createdAtUtc"), now)
        if item["id"].startswith("diary_"):
            try:
                day = date.fromisoformat(item["id"][6:])
            except ValueError:
                pass
        if day and 0 <= (now.date() - day).days < 7:
            yield item


def pick(state, role, kind, now):
    pool = INTERESTS if kind == "interest" else WORK
    seen = [row["title"] for row in recent(state, role, now) if row["chapter"] == "topics"]
    turns = [] if kind == "interest" else state.proactive_turns(role, now)
    text = " ".join(t["excerpt"] for t in turns if t["role"] == "user").lower()
    with state.transaction(role, "topic-feedback.json") as data:
        feedback = list(data.get("items", {}).values())
    ranked = []
    for i, (query, (label, words)) in enumerate(pool.items()):
        tags = (label.lower(), *words)
        weight = next((item["weight"] for item in reversed(feedback)
                       if any(tag in item["title"].lower() for tag in tags)), 0)
        if weight < 0 or any(label in title for title in seen):
            continue
        match = max((text.rfind(word) for word in words), default=-1)
        offset = now.toordinal() + (3 if kind == "followup" else 0)
        ranked.append((weight, match, (offset + i) % len(pool), query))
    return max(ranked)[-1] if ranked else None


def summary(state, role, now):
    items = list(recent(state, role, now))
    notes = [r for r in items if r["id"].startswith("diary_")]
    topics = list(dict.fromkeys(r["title"] for r in items if r["chapter"] == "topics"))
    if not notes and not topics:
        return None
    body = [f"这七天，留下了 {len(notes)} 篇每日手记和 {len(topics)} 条不同的剪贴。"]
    if topics:
        body.append("想接着看哪一页呢？\n" + "\n".join("· " + title for title in topics[-5:]))
    return "\n\n".join(body)


def opportunity(kind, now):
    if kind == "lunch" and now.hour == 12:
        return "前辈，要不要先把手边的事放一放，去吃点东西？"
    if kind == "evening" and now.hour == 18:
        return "前辈，傍晚了。要一起看看今天还有哪些事想收尾吗？"
    if kind == "day_started":
        return "前辈，早上好。今天想从哪件小事开始呢？" if now.hour < 12 else "前辈，我在这里。要一起理一理接下来的安排吗？"
    if kind == "focus_done":
        return "这一段专注结束了，前辈。稍微活动一下肩膀吧。"
    if kind == "idle_resumed":
        return "欢迎回来，前辈。要接着刚才的事，还是先歇一会儿？"
    return None
