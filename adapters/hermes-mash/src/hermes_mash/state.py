"""Authoritative, atomic per-role letter and journal state."""

from contextlib import contextmanager
from copy import deepcopy
from datetime import datetime, timezone
from heapq import nlargest
import json
import os
from pathlib import Path
import re
import stat
from tempfile import NamedTemporaryFile
from uuid import uuid4


class Fault(Exception):
    def __init__(self, code, message=None, retryable=False):
        super().__init__(code)
        self.error = {"code": code, "message": message or code, "retryable": retryable}


def identifier(value):
    if not isinstance(value, str) or not re.fullmatch(r"[A-Za-z0-9_:.\-]{1,128}", value):
        raise Fault("INVALID_REQUEST", "Invalid identifier.")
    return value


def new_id(prefix):
    return prefix + "_" + uuid4().hex


def utcnow():
    return datetime.now(timezone.utc).isoformat()


def safe_path(path):
    for component in (*reversed(path.parents), path):
        try:
            info = component.lstat()
        except FileNotFoundError:
            continue
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & 1024:
            raise Fault("INVALID_REQUEST", "Reparse points are outside the adapter boundary.")
    return path


class State:
    def __init__(self, root):
        self.root = Path(root).absolute()

    @contextmanager
    def transaction(self, role, name, *, write=False):
        # The stdio MCP process and the adapter share the journal. A crash releases this lock.
        role = identifier(role)
        if role in {".", ".."} or ":" in role or role.endswith("."):
            raise Fault("INVALID_REQUEST", "Invalid role.")
        directory = safe_path(self.root / role)
        directory.mkdir(parents=True, exist_ok=True)
        path = safe_path(directory / name)
        with safe_path(directory / ".lock").open("a+b") as lock:
            if os.name == "nt":
                import msvcrt
                lock.seek(0)
                msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
            else:
                import fcntl
                fcntl.flock(lock, fcntl.LOCK_EX)
            data = json.loads(path.read_text(encoding="utf-8")) if path.exists() else {}
            yield data
            if write:
                with NamedTemporaryFile(dir=directory, delete=False) as temporary:
                    pending = Path(temporary.name)
                    try:
                        temporary.write(json.dumps(data, ensure_ascii=False).encode("utf-8"))
                        temporary.flush()
                        os.fsync(temporary.fileno())
                    except BaseException:
                        temporary.close()
                        pending.unlink(missing_ok=True)
                        raise
                try:
                    os.replace(pending, path)
                finally:
                    pending.unlink(missing_ok=True)

    @staticmethod
    def _new_letter(letter_id=None, **fields):
        return {"letterId": letter_id or new_id("ltr"), "title": "新信笺", "preview": "",
                "status": "active", "updatedAtUtc": utcnow(), "turnCount": 0, "turns": [], **fields}

    def bootstrap(self, role, channel, letter):
        identifier(channel)
        identifier(letter)
        with self.transaction(role, "letters.json", write=True) as data:
            if not data:
                data.update(mainChannelId=channel, active=letter, indexRevision=1,
                            letters={letter: self._new_letter(letter)}, receipts={})
            if data["mainChannelId"] != channel:
                raise Fault("INVALID_REQUEST", "Main Channel does not match.")

    def active(self, role, channel, letter):
        with self.transaction(role, "letters.json") as data:
            if data.get("mainChannelId") != channel or data.get("active") != letter:
                raise Fault("LETTER_STALE", "Refresh the active letter.")
            item = data["letters"][letter]
            return dict(item)

    @staticmethod
    def _index(item):
        return {key: value for key, value in item.items() if key not in {"turns", "context", "contextSource", "sessionId"}}

    @staticmethod
    def _continuity(item):
        turns = item["turns"]
        earlier = turns[:-8]
        sample = earlier[:2] + earlier[max(2, len(earlier) - 8):]
        summary = "\n".join(f"{turn['role']}: " + " ".join(turn["text"].split())[:200] for turn in sample)
        return {"summary": summary or item["preview"], "recent": [
            {"role": turn["role"], "content": turn["text"][:4000]} for turn in turns[-8:]
        ]}

    def letter(self, action, request, receipt_id=None):
        write = action in {"letter.tear", "letter.history.continue", "letter.history.delete"}
        role, letter_id = request["roleId"], request.get("letterId")
        with self.transaction(role, "letters.json", write=write) as data:
            if not data:
                raise Fault("LETTER_STALE")
            letters = data["letters"]
            channel = data["mainChannelId"]
            if request.get("mainChannelId") not in {None, channel}:
                raise Fault("INVALID_REQUEST")
            receipts = data["receipts"]
            if write and receipt_id in receipts:
                return receipts[receipt_id]
            revision = data["indexRevision"]
            if action == "letter.history.list":
                query = (request.get("query") or "").strip().casefold()
                limit = max(1, min(50, request.get("limit") or 20))
                items = sorted(letters.values(), key=lambda item: (item["status"] == "active",
                               item["updatedAtUtc"], item["letterId"]), reverse=True)
                items = [item for item in items if not query or any(query in value.casefold() for value in
                         [item["title"], item["preview"], *(turn["text"] for turn in item["turns"])])]
                cursor = request.get("cursor")
                if cursor:
                    position = next((i + 1 for i, item in enumerate(items) if item["letterId"] == cursor), len(items))
                    items = items[position:]
                return {"indexRevision": revision, "items": [self._index(item) for item in items[:limit]],
                        "nextCursor": items[limit - 1]["letterId"] if len(items) > limit else None}
            item = letters.get(identifier(letter_id))
            if not item:
                raise Fault("LETTER_STALE")
            if action == "letter.history.get":
                return {**self._index(item), "turns": item["turns"]}
            if request.get("expectedRevision") not in {None, revision}:
                raise Fault("LETTER_REVISION_CONFLICT")
            active = letters[data["active"]]
            if action == "letter.history.delete":
                del letters[letter_id]
                result = {"deletedLetterId": letter_id}
                if item is active:
                    replacement = self._new_letter()
                    result["newActiveLetter"] = self._index(replacement)
                    data["active"] = replacement["letterId"]
                    letters[data["active"]] = replacement
                # Do not retain deleted dialogue in pending branch context.
                for other in letters.values():
                    if other.get("contextSource") == letter_id:
                        other.pop("context", None)
                        other.pop("contextSource", None)
                receipts.clear()
            else:
                mode = request.get("mode") or "branch_new"
                if action == "letter.tear" and item is not active:
                    raise Fault("LETTER_STALE")
                if mode not in {"branch_new", "reopen"}:
                    raise Fault("INVALID_REQUEST")
                if action == "letter.history.continue" and item is active:
                    raise Fault("LETTER_STALE", "Choose a sealed source letter.")
                result = {"mainChannelId": channel}
                if active["turns"] or action == "letter.tear":
                    active["status"] = "sealed"
                    active["updatedAtUtc"] = utcnow()
                    result["sealedLetter" if action == "letter.tear" else "previouslySealedLetter"] = {
                        **self._index(active), "turns": active["turns"]
                    }
                else:
                    del letters[active["letterId"]]
                context = self._continuity(item)
                if action == "letter.tear":
                    replacement = self._new_letter(context=context, contextSource=letter_id)
                elif mode == "reopen":
                    replacement = item
                    replacement.update(status="active", updatedAtUtc=utcnow(), context=context, contextSource=letter_id)
                    replacement.pop("sessionId", None)
                else:
                    replacement = self._new_letter(resumedFromLetterId=letter_id,
                                                   resumedFromTitle=item["title"], context=context, contextSource=letter_id)
                letters[replacement["letterId"]] = replacement
                data["active"] = replacement["letterId"]
                result["activeLetter"] = self._index(replacement)
                if action == "letter.history.continue":
                    result["sourceTurnsPreview"] = item["turns"][-4:]
            data["indexRevision"] = revision + 1
            result["indexRevision"] = data["indexRevision"]
            if receipt_id:
                # Store identifiers/revisions without duplicated conversation text.
                cached = deepcopy(result)
                cached.pop("sourceTurnsPreview", None)
                for field in ("sealedLetter", "previouslySealedLetter"):
                    cached.get(field, {}).pop("turns", None)
                receipts[receipt_id] = cached
                if len(receipts) > 100:
                    del receipts[next(iter(receipts))]
            return result

    def record_turn(self, request, message_id, user, reply, tools, session_id=None, *, sticker=None, reply_id=None):
        role = request["roleId"]
        with self.transaction(role, "letters.json", write=True) as data:
            if data["active"] != request["letterId"]:
                raise Fault("LETTER_STALE")
            letter = data["letters"][data["active"]]
            if any(turn["turnId"] == message_id for turn in letter["turns"]):
                return
            if sticker:
                recent = nlargest(10, (turn for item in data["letters"].values() for turn in item["turns"]
                                      if turn["role"] == "assistant"), key=lambda turn: turn["createdAtUtc"])
                if any(turn.get("stickerId") for turn in recent[:4]) or any(
                    turn.get("stickerId") == sticker for turn in recent
                ):
                    sticker = None
            timestamp = utcnow()
            letter["turns"].extend([
                {"turnId": message_id, "role": "user", "text": user, "modality": "text", "createdAtUtc": timestamp},
                {"turnId": reply_id or new_id("msg"), "role": "assistant", "text": reply, "modality": "text",
                 "toolReceipts": tools, "createdAtUtc": timestamp, **({"stickerId": sticker} if sticker else {})},
            ])
            if session_id:
                letter["sessionId"] = session_id
                letter.pop("context", None)
                letter.pop("contextSource", None)
            if letter["turnCount"] == 0:
                letter["title"] = " ".join(user.split())[:70] or "新信笺"
            letter.update(preview=" ".join(reply.split())[:300], updatedAtUtc=timestamp, turnCount=len(letter["turns"]))
            data["indexRevision"] += 1
            return sticker

    def daily_turn_count(self, role, now):
        with self.transaction(role, "letters.json") as data:
            return sum(1 for letter in data.get("letters", {}).values() for turn in letter["turns"]
                       if turn["role"] == "user" and
                       datetime.fromisoformat(turn["createdAtUtc"]).astimezone(now.tzinfo).date() == now.date())

    def save_persona(self, role, persona):
        # Desk Kit needs the semantic allowlist only.
        with self.transaction(role, "persona.json", write=True) as data:
            data.clear()
            data.update({key: persona.get(key, []) for key in ("actions", "emotions", "stickers")})

    def persona(self, role):
        with self.transaction(role, "persona.json") as data:
            return data

    def corrections(self, role):
        with self.transaction(role, "journal.json") as data:
            return list(data.get("corrections", {}).values())

    def entries(self, role):
        with self.transaction(role, "journal.json") as data:
            return list(data.get("entries", {}).values())

    def write_entry(self, role, entry):
        with self.transaction(role, "journal.json", write=True) as data:
            entries = data.setdefault("entries", {})
            if any(c["entryId"] == entry["id"] for c in data.get("corrections", {}).values()):
                raise Fault("MEMO_USER_CONTROLLED", "This memo is managed by the user.")
            entries[entry["id"]] = entry

    def remove_entry(self, role, entry_id):
        with self.transaction(role, "journal.json", write=True) as data:
            entry = data.setdefault("entries", {}).get(entry_id)
            if entry and entry.get("verificationStatus") == "user_corrected":
                raise Fault("MEMO_USER_CONTROLLED", "This memo is managed by the user.")
            return data["entries"].pop(entry_id, None)

    def correct(self, action, payload):
        role = payload["roleId"]
        key = identifier(payload["correctionId"])
        entry_id = identifier(payload["entryId"])
        deleted = action == "journal.memo.deleted"
        fact = payload.get("correctedFact")
        if not deleted and (not isinstance(fact, str) or not fact.strip()):
            raise Fault("INVALID_REQUEST")
        wrong = payload.get("targetClaim" if deleted else "wrongClaim")
        stamp = payload.get("deletedAtUtc" if deleted else "updatedAtUtc") or utcnow()
        time = datetime.fromisoformat(stamp)
        if time.tzinfo is None:
            raise Fault("INVALID_REQUEST")
        correction = {"correctionId": key, "entryId": entry_id, "action": "delete" if deleted else "correct",
                      "wrongClaim": wrong, "correctedFact": fact, "updatedAtUtc": stamp}
        with self.transaction(role, "journal.json", write=True) as data:
            corrections = data.setdefault("corrections", {})
            entries = data.setdefault("entries", {})
            if key in corrections and corrections[key] != correction:
                raise Fault("INVALID_REQUEST", "Correction ID has already been used.")
            corrections[key] = correction
            if any(other["entryId"] == entry_id and datetime.fromisoformat(other["updatedAtUtc"]) > time
                   for other in corrections.values()):
                return {"correctionId": key, "persisted": True}
            existing = entries.get(entry_id, {})
            if existing.get("chapter", "memo") != "memo":
                raise Fault("INVALID_REQUEST", "Corrections apply only to memos.")
            if deleted:
                entries.pop(entry_id, None)
            else:
                entries[entry_id] = {**existing, "id": entry_id, "roleId": role, "chapter": "memo",
                                     "title": existing.get("title", "已纠正的备忘"), "bodyMarkdown": fact,
                                     "originalClaim": wrong, "verificationStatus": "user_corrected",
                                     "createdAtUtc": existing.get("createdAtUtc", stamp), "updatedAtUtc": stamp}
        return {"correctionId": key, "persisted": True}
