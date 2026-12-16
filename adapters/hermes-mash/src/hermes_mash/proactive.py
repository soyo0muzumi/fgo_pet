"""Patrol admission and per-role proactive cooldown and budget."""

from datetime import timedelta

from croniter import croniter

from .state import utcnow


def eligible_slot(expression, now, catch_up):
    minute = now.replace(second=0, microsecond=0)
    slot = croniter(expression, minute + timedelta(seconds=1)).get_prev(type(now))
    if slot.date() == now.date() and (catch_up or slot == minute):
        return slot
    return None


class Policy:
    def __init__(self, state, config):
        self.state = state
        self.config = config

    def reserve(self, role, proposal, topic, now, *, morning=False, window=None):
        with self.state.transaction(role, "proactive.json", write=True) as data:
            mode = self.config.get("mode", "gentle")
            if mode == "off" or topic in data.get("discussed", []):
                return False
            today = now.date().isoformat()
            if morning and data.get("morning_note_local_date") == today:
                return False
            if data.get("day") != today:
                data.update(day=today, count=0)
                if self.config.get("ignore_limit"):
                    data.update(ignored=0, windows=[])
            if window and window in data.get("windows", []):
                return False
            if self.config.get("ignore_limit") and data.get("ignored", 0) >= self.config["ignore_limit"]:
                return False
            if (data["count"] >= self.config.get("daily_budget", 8)
                    or now.timestamp() < data.get("until", 0)):
                return False
            pending = data.setdefault("proposals", {})
            if any(row["status"] in {"offered", "queued_cue"} and row["expires"] > now.timestamp()
                   for row in pending.values()):
                return False
            data["count"] += 1
            if morning:
                data["morning_note_local_date"] = today
            pending[proposal] = {"topic": topic, "status": "offered", "expires": now.timestamp() + 1800}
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
            if row and row["status"] == "offered" and topic not in data.get("discussed", []):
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
                discussed = data.setdefault("discussed", [])
                if row["topic"] is not None and row["topic"] not in discussed:
                    discussed.append(row["topic"])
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
