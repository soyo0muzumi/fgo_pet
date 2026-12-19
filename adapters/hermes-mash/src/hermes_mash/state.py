"""Authoritative, atomic per-role letter and journal state."""

from contextlib import contextmanager
from copy import deepcopy
from datetime import datetime, timedelta, timezone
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


_PRIVATE = re.compile(
    r"""https?://\S+|[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}|(?:[A-Za-z]:[\\/]|\\\\|/(?:home|Users)/)\S+"""
    r"""|(?:\+?\d[\d .()-]{8,}\d)|\b(?:sk-[\w-]{8,}|(?:Bearer\s+|"""
    r"""(?:token|secret|password|api[_ -]?key)(?:\s*[:=]\s*|\s+))[\w./+=-]{6,})""",
    re.IGNORECASE,
)


def bounded_text(value, limit):
    if not isinstance(value, str):
        return ""
    return " ".join(_PRIVATE.sub("[已隐藏]", value[:limit * 4]).split())[:limit]


def bounded_fields(value, depth=0):
    if isinstance(value, str):
        return bounded_text(value, 120)
    if depth >= 2:
        return None
    if isinstance(value, dict):
        return {bounded_text(key, 60): bounded_fields(item, depth + 1)
                for key, item in list(value.items())[:6]}
    if isinstance(value, list):
        return [bounded_fields(item, depth + 1) for item in value[:6]]
    return value if type(value) in {bool, int} else None


RELATIONSHIP_FIELDS = ("identityOverlay", "relationshipState", "confirmedPreferences")


def local_date(value, now):
    if isinstance(value, str):
        try:
            stamp = datetime.fromisoformat(value)
            if stamp.tzinfo is not None:
                return stamp.astimezone(now.tzinfo).date()
        except ValueError:
            pass
    return None


def safe_path(path):
    for component in (*reversed(path.parents), path):
        try:
            info = component.lstat()
        except FileNotFoundError:
            continue
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & 1024:
            raise Fault("INVALID_REQUEST", "Reparse points are outside the adapter boundary.")
    return path


def ordered_blocks(text, attachments):
    if not any("offset" in item for item in attachments):
        return None
    encoded = text.encode("utf-16-le")
    blocks, seen, cursor = [], set(), 0
    for item in attachments:
        offset = item.get("offset")
        ref = identifier(item.get("id"))
        if type(offset) is not int or not cursor <= offset <= len(encoded) // 2 or len(ref) > 64 or ref in seen:
            raise Fault("INVALID_ATTACHMENT")
        seen.add(ref)
        try:
            part = encoded[cursor * 2:offset * 2].decode("utf-16-le")
        except UnicodeDecodeError as error:
            raise Fault("INVALID_ATTACHMENT") from error
        if part:
            blocks.append({"type": "text", "text": part})
        blocks.append({"type": "file", "ref": ref})
        cursor = offset
    if cursor * 2 < len(encoded):
        blocks.append({"type": "text", "text": encoded[cursor * 2:].decode("utf-16-le")})
    return blocks


def attachment_fields(text, attachments):
    if not attachments:
        return {}
    if len(attachments) > 8:
        raise Fault("INVALID_ATTACHMENT")
    sanitized_attachments = []
    for item in attachments:
        if not isinstance(item, dict):
            continue
        kind = item.get("kind")
        if kind not in {"polaroid", "file", "receipt"}:
            continue
        sanitized_attachments.append({
            "id": identifier(item.get("id")) if "offset" in item else bounded_text(item.get("id") or new_id("att"), 64),
            "kind": kind,
            **({"offset": item["offset"]} if "offset" in item else {}),
            **({"managed": True} if item.get("managed") is True else {}),
            "title": bounded_text(item.get("title"), 80) or "随信附物",
            "detail": bounded_text(item.get("detail"), 160),
            **({"tag": bounded_text(item.get("tag"), 36)} if item.get("tag") else {}),
        })
    if not sanitized_attachments:
        return {}
    fields = {"attachments": sanitized_attachments}
    if blocks := ordered_blocks(text, sanitized_attachments):
        fields["blocks"] = blocks
    return fields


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

    def bind_brief(self, role, channel, letter, topic, session):
        with self.transaction(role, "letters.json", write=True) as data:
            if data.get("mainChannelId") != channel or data.get("active") != letter:
                raise Fault("LETTER_STALE")
            item = data["letters"][letter]
            if item.get("briefTopicId") == topic and item.get("sessionId") == session:
                return
            if item["turns"] or item.get("sessionId") or item.get("briefTopicId"):
                raise Fault("HERMES_BRIEF_NEEDS_NEW_LETTER")
            item.update(briefTopicId=topic, sessionId=session)
            item.pop("context", None)
            item.pop("contextSource", None)

    def seen_cron_brief(self, role, topic):
        with self.transaction(role, "letters.json") as data:
            return topic in data.get("letters", {}) or topic in data.get("dismissedCronBriefs", {})

    def import_cron_brief(self, brief):
        route = brief.route
        with self.transaction(route.role, "letters.json", write=True) as data:
            if not data or route.topic in data["letters"] or route.topic in data.get("dismissedCronBriefs", {}):
                return
            data["letters"][route.topic] = self._new_letter(
                route.topic, title="AI 工具更新", preview=" ".join(brief.text.split())[:260],
                status="sealed", updatedAtUtc=brief.stamp, turnCount=1, isCronBrief=True,
                briefTopicId=route.topic, sessionId=route.session,
                cronBriefProof={"message": route.message, "digest": route.digest},
                turns=[{"turnId": route.topic + "_body", "role": "assistant", "text": brief.text,
                        "modality": "text", "createdAtUtc": brief.stamp}])
            data["indexRevision"] += 1

    @staticmethod
    def _index(item):
        return {key: value for key, value in item.items() if key not in {"turns", "context", "contextSource", "sessionId", "briefTopicId", "cronBriefProof"}}

    @staticmethod
    def _continuity(item):
        turns = item["turns"]
        earlier = turns[:-8]
        sample = earlier[:2] + earlier[max(2, len(earlier) - 8):]
        summary = "\n".join(f"{turn['role']}: " + " ".join(turn["text"].split())[:200] for turn in sample)
        recap_source = ""
        for turn in reversed(turns):
            candidate = bounded_text(turn.get("text"), 120)
            if candidate:
                recap_source = candidate
                break
        if not recap_source:
            recap_source = bounded_text(item.get("preview"), 120)
        recap = f"上回说到：{recap_source}" if recap_source else str(item.get("recap") or "")
        return {"summary": summary or item["preview"], "recap": recap, "recent": [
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
                if item.get("cronBriefProof"):
                    dismissed = data.setdefault("dismissedCronBriefs", {})
                    dismissed[letter_id] = utcnow()
                    if len(dismissed) > 120:
                        del dismissed[min(dismissed, key=dismissed.get)]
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
                if action == "letter.history.continue" and item.get("cronBriefProof") and mode == "branch_new":
                    mode = "reopen"  # Existing Continue button: this letter already has an original session.
                reason = request.get("reason")
                if action == "letter.tear" and reason not in {None, "user_tear", "idle_timeout", "day_rollover"}:
                    raise Fault("INVALID_REQUEST")
                if action == "letter.tear" and item is not active:
                    raise Fault("LETTER_STALE")
                if mode not in {"branch_new", "reopen"}:
                    raise Fault("INVALID_REQUEST")
                if action == "letter.history.continue" and item is active:
                    raise Fault("LETTER_STALE", "Choose a sealed source letter.")
                result = {"mainChannelId": channel}
                if active["turns"] or action == "letter.tear" or item.get("cronBriefProof"):
                    active["status"] = "sealed"
                    active["updatedAtUtc"] = utcnow()
                    result["sealedLetter" if action == "letter.tear" else "previouslySealedLetter"] = {
                        **self._index(active), "turns": active["turns"]
                    }
                else:
                    del letters[active["letterId"]]
                # Archive and ordinary branches do not inherit a default-profile transcript.
                context = {} if item.get("briefTopicId") else self._continuity(item)
                recap_fields = {"recap": context["recap"]} if context.get("recap") else {}
                if action == "letter.tear":
                    replacement = self._new_letter(context=context, contextSource=letter_id, **recap_fields)
                elif mode == "reopen":
                    replacement = item
                    replacement.update(status="active", updatedAtUtc=utcnow())
                    if replacement.get("sessionId"):
                        # Hermes owns history for an existing session, including turns added outside Mash.
                        replacement.pop("context", None)
                        replacement.pop("contextSource", None)
                    else:
                        # Legacy letters without a native session still need their local bootstrap.
                        replacement.update(context=context, contextSource=letter_id)
                else:
                    replacement = self._new_letter(resumedFromLetterId=letter_id,
                                                   resumedFromTitle=item["title"], context=context, contextSource=letter_id,
                                                   **recap_fields)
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

    def record_turn(self, request, message_id, user, reply, tools, session_id=None, *, sticker=None, reply_id=None,
                    attachments=None, reply_attachments=None):
        role = request["roleId"]
        with self.transaction(role, "letters.json", write=True) as data:
            if data["active"] != request["letterId"]:
                raise Fault("LETTER_STALE")
            letter = data["letters"][data["active"]]
            if any(turn["turnId"] in (message_id, reply_id) for turn in letter["turns"]):
                return
            if sticker:
                recent = nlargest(10, (turn for item in data["letters"].values() for turn in item["turns"]
                                      if turn["role"] == "assistant"), key=lambda turn: turn["createdAtUtc"])
                if any(turn.get("stickerId") for turn in recent[:4]) or any(
                    turn.get("stickerId") == sticker for turn in recent
                ):
                    sticker = None
            timestamp = utcnow()
            user_turn = {"turnId": message_id, "role": "user", "text": user, "modality": "text", "createdAtUtc": timestamp}
            user_turn.update(attachment_fields(user, attachments))
            letter["turns"].extend([
                user_turn,
                {"turnId": reply_id or new_id("msg"), "role": "assistant", "text": reply, "modality": "text",
                 **attachment_fields(reply, reply_attachments),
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
                       local_date(turn["createdAtUtc"], now) == now.date())

    def proactive_turns(self, role, now, *, today_only=False):
        first_day = now.date() if today_only else now.date() - timedelta(days=6)
        with self.transaction(role, "letters.json") as data:
            turns = (turn for letter in data.get("letters", {}).values() for turn in letter["turns"]
                     if (day := local_date(turn.get("createdAtUtc"), now)) and first_day <= day <= now.date())
            recent = nlargest(8, turns, key=lambda turn: turn["createdAtUtc"])
            return [{"role": turn["role"], "excerpt": bounded_text(turn.get("text"), 180)}
                    for turn in reversed(recent) if turn["role"] in {"user", "assistant"}]

    def save_persona(self, role, persona):
        with self.transaction(role, "persona.json", write=True) as data:
            data.clear()
            data.update({key: persona.get(key, []) for key in ("actions", "emotions", "stickers")})
            data.update(roleId=role, roleName=bounded_text(persona.get("roleName"), 80),
                        userNickname=bounded_text(persona.get("userNickname"), 60),
                        personaPrompt=bounded_text(persona.get("personaPrompt"), 1000))

    def persona(self, role):
        with self.transaction(role, "persona.json") as data:
            return data

    def profile(self, role, profile=None):
        with self.transaction(role, "profile.json", write=profile is not None) as data:
            if profile is not None and profile.get("revision", 0) >= data.get("revision", 0):
                corrected = sorted(profile.get("memoryCorrections") or [],
                                   key=lambda item: item.get("updatedAtUtc") or "")[-8:]
                data.clear()
                data.update({key: bounded_fields(profile.get(key)) for key in RELATIONSHIP_FIELDS})
                data.update(revision=profile.get("revision", 0), memoryCorrections=[
                    {key: bounded_text(item.get(key), 180) for key in
                     ("correctionId", "action", "wrongClaim", "correctedFact", "updatedAtUtc")} for item in corrected])
            return data

    def corrections(self, role):
        with self.transaction(role, "journal.json") as data:
            return list(data.get("corrections", {}).values())

    def entries(self, role):
        with self.transaction(role, "journal.json") as data:
            return list(data.get("entries", {}).values())

    def diary_entries(self, role):
        """V5 reading projection. Legacy snapshot sync still needs all chapters."""
        return [row for row in self.entries(role) if row.get("chapter") == "diary"
                and row.get("roleId") == role and not row["id"].startswith(("pro_", "week_"))]

    def write_entry(self, role, entry):
        with self.transaction(role, "journal.json", write=True) as data:
            entries = data.setdefault("entries", {})
            if (entry.get("chapter") == "memo" or entries.get(entry["id"], {}).get("chapter") == "memo"
                    or any(c["entryId"] == entry["id"] for c in data.get("corrections", {}).values())):
                raise Fault("MEMO_USER_CONTROLLED", "This memo is managed by the user.")
            entries[entry["id"]] = entry

    def remove_entry(self, role, entry_id):
        with self.transaction(role, "journal.json", write=True) as data:
            entry = data.setdefault("entries", {}).get(entry_id)
            if ((entry and (entry.get("chapter") == "memo" or entry.get("verificationStatus") == "user_corrected"))
                    or any(c["entryId"] == entry_id for c in data.get("corrections", {}).values())):
                raise Fault("MEMO_USER_CONTROLLED", "This memo is managed by the user.")
            if not entry:
                raise Fault("INVALID_REQUEST")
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
