"""Local generated file delivery. No caller-supplied source paths or directory discovery."""
from hashlib import sha256
import json
import os
import re
import shutil
import time
from uuid import uuid4

from .dialogue_voice import valid_replies
from .documents import MAX_SOURCE
from .generated import PNG_LIMIT, check_binary, read_output
from .observation import EXPRESSION_ACTIONS
from .state import Fault, identifier, safe_path

PROOF = re.compile(r"\[\[file:([0-9a-f]{32})\]\]")
TOOLS = {"mcp__mash_desk_kit__deliver_file", "mcp_mash_desk_kit_deliver_file",
         "mcp_mash-desk-kit_deliver_file"}
LIMIT = 128 * 1024
SOURCE_SUFFIXES = (".js", ".py", ".cs")


def directory(root, run):
    if not isinstance(run, str) or not re.fullmatch(r"run_[0-9a-f]{32}", run):
        raise Fault("INVALID_DELIVERY")
    return safe_path(root / "runtime" / "deliveries" / sha256(run.encode()).hexdigest())


def active_binding(folder, run, *, expression=False, voice_id=None):
    lease = safe_path(folder / "active")
    if not lease.is_file() or not 0 <= time.time() - lease.stat().st_mtime <= 900:
        raise Fault("INVALID_DELIVERY")
    with lease.open("rb") as source:
        raw = source.read(513)
    if len(raw) > 512:
        raise Fault("INVALID_DELIVERY")
    try:
        binding = json.loads(raw)
    except ValueError as error:
        raise Fault("INVALID_DELIVERY") from error
    if not isinstance(binding, dict) or binding.get("run") != run:
        raise Fault("INVALID_DELIVERY")
    info = safe_path(folder / "out").stat()
    if binding.get("outbox") != [info.st_dev, info.st_ino]:
        raise Fault("INVALID_DELIVERY")
    role, letter = identifier(binding.get("role")), identifier(binding.get("letter"))
    if expression:
        actions = binding.get("expressionActions")
        if not isinstance(actions, list) or len(actions) > len(EXPRESSION_ACTIONS) or any(
                not isinstance(a, str) or a not in EXPRESSION_ACTIONS for a in actions):
            raise Fault("STALE_TURN")
        if voice_id is not None:
            voices = binding.get("dialogueVoices")
            if (role != "official.mash.paladin" or not valid_replies(voices) or
                    not isinstance(voice_id, str) or voice_id not in voices):
                raise Fault("STALE_TURN")
        return role, letter, actions
    return role, letter


def validate(name, content):
    if not isinstance(name, str) or re.match(r"(?i)^(?:con|prn|aux|nul|com[1-9¹²³]|lpt[1-9¹²³]) *\.", name):
        raise Fault("INVALID_DELIVERY")
    if re.fullmatch(r"[\w-][\w .()-]{0,57}\.(pdf|png)", name) and content == "":
        return True
    if (not re.fullmatch(r"[\w-][\w .()-]{0,57}\.(txt|md|csv|js|py|cs)", name)
            or not isinstance(content, str) or not content.strip() or len(content.encode()) > LIMIT
            or any(ord(c) < 32 and c not in "\r\n\t" for c in content)
            or re.search(r"(?i)-----BEGIN [\w ]*PRIVATE KEY|(?:api[_-]?key|password|token)\s*[:=]\s*\S+", content)):
        raise Fault("INVALID_DELIVERY")
    return False


def register(root, run, name, content=""):
    binary = validate(name, content)
    folder = directory(root, run)
    role, letter = active_binding(folder, run)
    raw = read_output(folder / "out", name) if binary else b""
    if binary and active_binding(folder, run) != (role, letter):
        raise Fault("INVALID_DELIVERY")
    for i in range(8):
        try:
            with safe_path(folder / str(i)).open("xb") as output:
                ref = uuid4().hex
                output.write(json.dumps([run, role, letter, ref, name, content], ensure_ascii=False).encode() + b"\n")
                output.write(raw)
            return f"[[file:{ref}]]"
        except FileExistsError:
            continue
    raise Fault("INVALID_DELIVERY")


class Delivery:
    def __init__(self, root, run, payload, *, expression_actions=None, dialogue_voices=()):
        self.root, self.run = root, run
        self.expression_actions = expression_actions
        self.dialogue_voices = tuple(dialogue_voices) if valid_replies(dialogue_voices) else ()
        self.role = identifier(run["role"])
        self.letter = identifier(run["letter"])
        if (self.role, self.letter) != (payload.get("roleId"), payload.get("letterId")):
            raise Fault("INVALID_DELIVERY")
        self.run_id = run["id"]
        self.folder = directory(root, self.run_id)
        self.outbox = self.folder / "out"
        self.accepted = {}
        self.started = {}
        self.completed = set()
        self.awaiting_echo = {}

    def __enter__(self):
        self.folder.mkdir(parents=True)
        self.outbox.mkdir()
        self.outbox_info = self.outbox.stat()
        with safe_path(self.folder / "active").open("xb") as lease:
            binding = dict(run=self.run_id, role=self.role, letter=self.letter,
                           outbox=[self.outbox_info.st_dev, self.outbox_info.st_ino])
            if self.expression_actions is not None:
                binding["expressionActions"] = self.expression_actions
                if len(json.dumps(binding).encode()) > 512:
                    del binding["expressionActions"]
                    self.expression_actions = None
            if self.dialogue_voices and self.expression_actions is not None and self.role == "official.mash.paladin":
                binding["dialogueVoices"] = self.dialogue_voices
                if len(json.dumps(binding).encode()) > 512:
                    del binding["dialogueVoices"]
            if "dialogueVoices" not in binding:
                self.dialogue_voices = ()
            lease.write(json.dumps(binding).encode())
        return self

    def __exit__(self, *exc):
        from .stage import audit
        try:
            for name in ["active", *map(str, range(8))]:
                safe_path(self.folder / name).unlink(missing_ok=True)
            if not os.path.samestat(self.outbox_info, safe_path(self.outbox).stat()):
                raise Fault("INVALID_DELIVERY")
            shutil.rmtree(self.outbox)
            self.folder.rmdir()
        except (OSError, Fault):
            audit("delivery.cleanup", "failed", code="CLEANUP_FAILED", request_id=self.run["id"])

    def registrations(self):
        if active_binding(self.folder, self.run_id) != (self.role, self.letter):
            raise Fault("INVALID_DELIVERY")
        for i in range(8):
            path = safe_path(self.folder / str(i))
            if not path.is_file() or path.stat().st_size > MAX_SOURCE + 512:
                continue
            try:
                with path.open("rb") as source:
                    run, role, letter, ref, name, content = json.loads(source.readline(2 * LIMIT + 513))
                    raw = source.read(MAX_SOURCE + 1)
            except (ValueError, TypeError):
                continue
            if (run, role, letter) != (self.run_id, self.role, self.letter):
                continue
            if isinstance(ref, str) and re.fullmatch(r"[0-9a-f]{32}", ref):
                if validate(name, content):
                    if raw:
                        yield ref, (name, raw)
                elif not raw:
                    yield ref, (name, content.encode())

    def observe(self, kind, event):
        call = event.get("tool_call_id")
        tool = event.get("tool")
        if (kind not in {"tool.started", "tool.completed", "tool.failed"} or tool not in TOOLS
                or not self.run.get("native") or event.get("run_id") != self.run["native"]
                or not isinstance(call, str) or not call or call in self.completed):
            return
        key = (tool, call)
        if kind == "tool.started":
            self.started.setdefault(key, set(dict(self.registrations())))
            return
        self.completed.add(call)
        before = self.started.pop(key, None)
        if kind != "tool.completed" or event.get("error") is not False:
            return
        preview = event.get("preview")
        if not isinstance(preview, str):
            return
        records = dict(self.registrations())
        if not preview and before is not None:
            # Session-backed runs omit the result. Require one unambiguous new
            # registration during this call and its exact marker in the reply.
            fresh = records.keys() - before
            if len(fresh) == 1:
                ref = fresh.pop()
                self.awaiting_echo[ref] = records[ref]
            return
        matches = PROOF.findall(preview[:500])
        if len(matches) == 1 and matches[0] in records:
            self.accepted.setdefault(matches[0], records[matches[0]])

    def finish(self, text, turn):
        from .personal import persist, scope
        for ref in PROOF.findall(text):
            if ref in self.awaiting_echo:
                self.accepted.setdefault(ref, self.awaiting_echo[ref])
        if not self.accepted:
            return text, []
        pending = dict(self.accepted)
        parts, sources, files = [], [], []

        def attach(ref):
            name, raw = pending.pop(ref)
            if name.endswith((".pdf", ".png")):
                check_binary(name, raw)
            # Keep source names for display only. Neither the inbox nor Save As creates executable files.
            ext = ".txt" if name.endswith(SOURCE_SUFFIXES) else "." + name.rsplit(".", 1)[1]
            sources.append((ref, ext, raw))
            files.append(dict(id=ref, title=name, kind="polaroid" if name.endswith(".png") else "file", managed=True,
                              offset=len("".join(parts).encode("utf-16-le")) // 2))

        cursor = 0
        for match in PROOF.finditer(text):
            ref = match[1]
            if ref in self.accepted:
                parts.append(text[cursor:match.start()])
                cursor = match.end()
                if ref in pending:
                    attach(ref)
        parts.append(text[cursor:])
        for ref in list(pending):
            attach(ref)
        if active_binding(self.folder, self.run_id) != (self.role, self.letter):
            raise Fault("INVALID_DELIVERY")
        if sum(len(raw) for _, ext, raw in sources if ext == ".png") > PNG_LIMIT:
            raise Fault("INVALID_DELIVERY")
        persist(scope(self.root, self.role, self.letter), turn, sources)
        return "".join(parts), files
