"""Patrol admission and per-role proactive cooldown and budget."""

from dataclasses import dataclass
from datetime import datetime, timedelta

from croniter import croniter

from .state import utcnow


def eligible_slot(expression, now, catch_up):
    minute = now.replace(second=0, microsecond=0)
    slot = croniter(expression, minute + timedelta(seconds=1)).get_prev(type(now))
    if slot.date() == now.date() and (catch_up or slot == minute):
        return slot
    return None


@dataclass(frozen=True)
class TopicResponse:
    subject: str
    turn: str
    kind: str
    at: datetime


class Policy:
    def __init__(self, state, config):
        self.state = state
        self.config = config

    @staticmethod
    def _excluded(data, today):
        delivered = (topic for topic, day in data.get("delivered", {}).items() if day == today)
        return set(data.get("discussed", ())).union(delivered, data.get("askedOnce", {}))

    def excluded_topics(self, role, now):
        with self.state.transaction(role, "proactive.json") as data:
            return self._excluded(data, now.date().isoformat())

    def personal_topics(self, role, now):
        """Deprioritize a shown and dismissed invitation, never the user's whole interest."""
        today = now.date().isoformat()
        cutoff = (now.date() - timedelta(days=6)).isoformat()
        with self.state.transaction(role, "proactive.json") as data:
            excluded = self._excluded(data, today)
            shown = {}
            for row in data.get("proposals", {}).values():
                key, day = row.get("topic"), row.get("sharedOn")
                if (row.get("status") == "ignored" and isinstance(key, str)
                        and isinstance(day, str) and cutoff <= day <= today):
                    shown.setdefault(key, set()).add(day)
        limit = self.config.get("ignore_limit")
        # Count dates across dismissed topics. Rotating two stale questions
        # should not bypass backoff. A fresh signal has a different key.
        if limit and len({day for dates in shown.values() for day in dates}) >= limit:
            excluded.update(shown)
        return excluded, {key: (len(dates), max(dates)) for key, dates in shown.items()}

    def mark_discussed(self, role, topic):
        with self.state.transaction(role, "proactive.json", write=True) as data:
            self._discussed(data, topic)

    @staticmethod
    def _discussed(data, topic):
        discussed = data.setdefault("discussed", [])
        if topic not in discussed:
            discussed.append(topic)

    def record_response(self, role, topic, response):
        # Only the last explicit reply for each fixed subject is needed. Both
        # references are opaque. No question, letter excerpt or task is copied.
        with self.state.transaction(role, "proactive.json", write=True) as data:
            reactions = data.setdefault("responses", {})
            if response.kind == "resume":
                reactions.pop(response.subject, None)
                return "resumed"
            if response.subject:
                reactions[response.subject] = {"turn": response.turn, "kind": response.kind,
                                               "day": response.at.date().isoformat()}
            if response.kind == "later":
                base = self.config.get("min_cooldown_minutes", 30)
                delay = timedelta(minutes=min(180, max(60, base * 2)))
                data["until"] = max(data.get("until", 0), (response.at + delay).timestamp())
            if response.kind in {"later", "switch", "decline"}:
                return response.kind
            for row in reversed(data.get("proposals", {}).values()):
                if row.get("topic") == topic and row.get("viewRef") and row.get("status") == "spoken":
                    row["replyRef"] = response.turn
                    break
            self._discussed(data, topic)
            return "recorded"

    def _allows(self, data, now, window):
        today = data if data.get("day") == now.date().isoformat() else {}
        limit = self.config.get("ignore_limit")
        if (self.config.get("mode") == "off" or (window and window in today.get("windows", ()))
                or (limit and today.get("ignored", 0) >= limit)
                or today.get("count", 0) >= self.config.get("daily_budget", 8)
                or now.timestamp() < data.get("until", 0)):
            return False
        return not any(row["status"] in {"offered", "queued_cue"} and row["expires"] > now.timestamp()
                       for row in data.get("proposals", {}).values())

    def can_invite(self, role, now, window=None):
        # Generation may decline. Don't consume a slot until reserve rechecks under the writer lock.
        with self.state.transaction(role, "proactive.json") as data:
            return self._allows(data, now, window)

    def reserve(self, role, proposal, topic, now, *, morning=False, window=None, once=False, view=None):
        with self.state.transaction(role, "proactive.json", write=True) as data:
            today = now.date().isoformat()
            if not self._allows(data, now, window) or (topic is not None and topic in self._excluded(data, today)):
                return False
            if morning and data.get("morning_note_local_date") == today:
                return False
            if data.get("day") != today:
                data.update(day=today, count=0)
                # A queued cue may have been delivered after midnight, before today's first reservation.
                if "delivered" in data:
                    data["delivered"] = {key: day for key, day in data["delivered"].items() if day == today}
                if self.config.get("ignore_limit"):
                    data.update(ignored=0, windows=[])
            pending = data.setdefault("proposals", {})
            data["count"] += 1
            if morning:
                data["morning_note_local_date"] = today
            pending[proposal] = {"topic": topic, "status": "offered", "expires": now.timestamp() + 1800}
            if once and topic:
                pending[proposal]["once"] = True
            if view and topic:
                pending[proposal]["viewRef"] = view
            if window:
                data.setdefault("windows", []).append(window)
            if self.config.get("ignore_limit"):
                pending[proposal]["priorIgnored"] = data.get("ignored", 0)
            if len(pending) > 64:
                del pending[next(iter(pending))]
            self._cooldown(data, now, data.get("ignored", 0))
            return True

    def _cooldown(self, data, now, ignored):
        base = self.config.get("min_cooldown_minutes", 30)
        data["until"] = (now + timedelta(minutes=min(180, base * 2 ** min(ignored, 8)))).timestamp()

    def attach_topic(self, role, proposal, topic):
        with self.state.transaction(role, "proactive.json", write=True) as data:
            row = data.get("proposals", {}).get(proposal)
            if row and row["status"] == "offered" and topic not in self._excluded(data, data["day"]):
                row["topic"] = topic
                return True
        return False

    def ack(self, role, proposal, status, now):
        with self.state.transaction(role, "proactive.json", write=True) as data:
            row = data.get("proposals", {}).get(proposal)
            if not row or row["status"] == status or row["status"] in {"ignored", "expired"}:
                return
            if row["status"] == "spoken" and status != "ignored":
                return
            row["status"] = status
            if status == "spoken":
                if row["topic"] is not None:
                    data.setdefault("delivered", {})[row["topic"]] = now.date().isoformat()
                    if row.get("viewRef") or self.config.get("ignore_limit"):
                        row["sharedOn"] = now.date().isoformat()
                    if row.get("once"):
                        # A follow-up counts only once it has been shown. It is
                        # still not a discussion, even if subsequently dismissed.
                        cutoff = (now.date() - timedelta(days=6)).isoformat()
                        data["askedOnce"] = {key: day for key, day in data.get("askedOnce", {}).items()
                                             if day >= cutoff}
                        data["askedOnce"][row["topic"]] = now.date().isoformat()
                data["ignored"] = 0
                self._cooldown(data, now, 0)
            elif status == "ignored":
                data["ignored"] = row.get("priorIgnored", data.get("ignored", 0)) + 1
                self._cooldown(data, now, data["ignored"])

    def claim_patrol(self, role, now, slot):
        with self.state.transaction(role, "proactive.json", write=True) as data:
            key = now.date().isoformat()
            if key in {data.get("last_patrol_local_date"), data.get("lastPatrolSlot")}:
                return False
            data.update(lastPatrolSlot=slot.isoformat(), last_patrol_local_date=key,
                        lastPatrolAttemptUtc=utcnow())
            return True
