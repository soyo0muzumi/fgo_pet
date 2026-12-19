"""Mash Desk Kit tools, exposed over standard MCP stdio."""

import asyncio
from hashlib import sha256
from typing import Any, Literal
from urllib.parse import urlsplit

import aiohttp
try:
    from mcp.server.mcpserver import MCPServer
except ImportError:  # MCP SDK 1.x exposes FastMCP instead of MCPServer.
    from mcp.server.fastmcp import FastMCP as MCPServer
from pydantic import BaseModel

from .hermes import MICRO_ACTIONS, semantic_ids
from .stage import StageClient, stage_root
from .state import Fault, State, identifier, new_id, utcnow


class ToolResult(BaseModel):
    ok: bool
    data: Any = None
    error: dict | None = None


class DeskKit:
    def __init__(self, client, state, role, persona=None):
        self.client, self.state, self.role, self.persona = client, state, role, persona or {}

    async def express(self, action_id, emotion, look_at, posture):
        if not any((action_id, emotion, look_at, posture)):
            raise Fault("INVALID_REQUEST", "Supply a semantic intent.")
        for value in (action_id, emotion, look_at, posture):
            if value is not None:
                identifier(value)
        if not self.persona:
            raise Fault("STAGE_OFFLINE", "The semantic catalog has not been synchronized.", True)
        if action_id in MICRO_ACTIONS or (action_id and self.persona
                                        and action_id not in semantic_ids(self.persona, "actions")):
            raise Fault("INVALID_REQUEST", "Choose a published semantic action.")
        if emotion and self.persona and emotion not in semantic_ids(self.persona, "emotions"):
            raise Fault("INVALID_REQUEST", "Choose a published emotion.")
        if look_at not in {None, "user", "journal", "todo", "focus", "letter", "drawer", "desktop"}:
            raise Fault("INVALID_REQUEST", "Choose a Desk Kit object.")
        payload = {"correlationId": new_id("perf"), "roleId": self.role, "actionId": action_id,
                   "emotion": emotion, "lookAt": look_at, "posture": posture}
        return await self.client.request("POST", "/v1/stage/perform",
                                         {key: value for key, value in payload.items() if value is not None})

    async def write(self, chapter, title, body_markdown, mood, sticker_id, source_url, *, patrol=False):
        if chapter not in {"diary", "topics"} or not title.strip() or not body_markdown.strip():
            raise Fault("INVALID_REQUEST")
        if len(title) > 200 or len(body_markdown) > 16000:
            raise Fault("PAYLOAD_TOO_LARGE")
        if sticker_id and (chapter == "diary" or sticker_id not in semantic_ids(self.persona, "stickers")):
            raise Fault("INVALID_REQUEST", "Only clippings may use a published sticker.")
        stamp = utcnow()
        source = None
        if source_url:
            parsed = urlsplit(source_url)
            if parsed.scheme not in {"http", "https"} or not parsed.hostname or parsed.username or len(source_url) > 2048:
                raise Fault("INVALID_REQUEST", "Supply a public HTTP source URL.")
            source = {"platform": "web", "url": source_url, "capturedAtUtc": stamp}
        entry = {"id": new_id("entry"), "roleId": self.role, "chapter": chapter, "title": title,
                 "bodyMarkdown": body_markdown, "mood": mood, "stickerId": sticker_id,
                 "source": source, "verificationStatus": "auto_noted",
                 "createdAtUtc": stamp, "updatedAtUtc": stamp}
        if patrol:
            entry["id"] = "top_" + sha256(source_url.encode()).hexdigest()[:32]
            with self.state.transaction(self.role, "journal.json", write=True) as data:
                entries = data.setdefault("entries", {})
                if entry["id"] in entries or any(row["entryId"] == entry["id"]
                                                  for row in data.get("corrections", {}).values()):
                    return {"stageSync": "duplicate"}
                if any(row["chapter"] == "topics" and
                       (row["title"].casefold() == title.casefold() or (row.get("source") or {}).get("url") == source_url)
                       for row in entries.values()):
                    return {"stageSync": "duplicate"}
                entries[entry["id"]] = entry
        else:
            self.state.write_entry(self.role, entry)
        try:
            await self.client.request("POST", "/v1/journal/entries", entry)
        except Fault:
            return {"entry": entry, "stageSync": "pending"}
        return {"entry": entry, "stageSync": "synced"}

    def list_entries(self, chapter, limit):
        if chapter is not None and chapter not in {"diary", "memo", "topics"}:
            raise Fault("INVALID_REQUEST")
        entries = (item for item in self.state.entries(self.role) if not chapter or chapter == item["chapter"])
        return sorted(entries, key=lambda item: item["updatedAtUtc"], reverse=True)[:max(1, min(50, limit))]

    async def remove(self, entry_id):
        entry_id = identifier(entry_id)
        self.state.remove_entry(self.role, entry_id)
        try:
            await self.client.request("DELETE", f"/v1/journal/entries/{entry_id}", params={"roleId": self.role})
        except Fault:
            return {"entryId": entry_id, "stageSync": "pending"}
        return {"entryId": entry_id, "stageSync": "synced"}

    async def focus(self, command, minutes):
        if command == "state":
            return await self.client.request("GET", "/v1/focus/state")
        if command not in {"start", "pause", "resume", "stop"}:
            raise Fault("INVALID_REQUEST")
        payload = {"command": command}
        if minutes is not None:
            payload["minutes"] = minutes
        return await self.client.request("POST", "/v1/focus/command", payload)

    async def todo(self, action, item_id, filter, expected_etag, completed, confirm, fields):
        path = "/v1/todo/items"
        payload = fields
        if action == "list":
            if filter not in {"today", "deadline", "done", "all"}:
                raise Fault("INVALID_REQUEST")
            return await self.client.request("GET", path, params={"filter": filter})
        if action == "create":
            if not payload.get("title"):
                raise Fault("INVALID_REQUEST")
            return await self.client.request("POST", path, payload)
        path += "/" + identifier(item_id)
        if not isinstance(expected_etag, str) or not expected_etag:
            raise Fault("TODO_ETAG_REQUIRED")
        if action == "update":
            return await self.client.request("PATCH", path, {**payload, "expectedEtag": expected_etag})
        if action == "completion" and type(completed) is bool:
            return await self.client.request("POST", path + "/completion",
                                             {"expectedEtag": expected_etag, "completed": completed,
                                              "confirmIncompleteSteps": confirm})
        raise Fault("INVALID_REQUEST")


def make_server(root, state, role, *, patrol=False, personal=False):
    server = MCPServer("mash-desk-kit")

    async def call(operation, *args, **kwargs):
        try:
            async with aiohttp.ClientSession(timeout=aiohttp.ClientTimeout(total=12), trust_env=False) as http:
                desk = DeskKit(StageClient(root, http), state, role, state.persona(role))
                result = getattr(desk, operation)(*args, **kwargs)
                if asyncio.iscoroutine(result):
                    result = await result
                return {"ok": True, "data": result, "error": None}
        except Fault as error:
            return {"ok": False, "data": getattr(error, "data", None), "error": error.error}
        except (OSError, ValueError, KeyError):
            return {"ok": False, "data": None, "error": Fault("STAGE_OFFLINE", retryable=True).error}

    if personal and not patrol:
        @server.tool()
        async def deliver_file(run: str, name: str, content: str = "") -> str:
            """Deliver .txt/.md/.csv/.js/.py/.cs with new text content (source stored as .txt) or generated .pdf/.png from this run’s outbox by basename only. Omit binary content. Echo each marker inline. Never pass paths or credentials."""
            from .delivery import register
            try:
                return await asyncio.to_thread(register, root, run, name, content)
            except (Fault, ValueError, OSError):
                return "DELIVERY_REJECTED"

    @server.tool()
    async def stage_express(action_id: str | None = None, emotion: str | None = None,
                            look_at: str | None = None, posture: str | None = None) -> ToolResult:
        """Request a published high-level semantic intent on Stage."""
        if patrol and (action_id != "write_journal" or any((emotion, look_at, posture))):
            return {"ok": False, "error": Fault("PATROL_TOOL_DENIED").error}
        return await call("express", action_id, emotion, look_at, posture)

    @server.tool()
    async def journal_write(chapter: Literal["diary", "topics"], title: str, body_markdown: str, mood: str | None = None,
                            sticker_id: str | None = None, source_url: str | None = None) -> ToolResult:
        """Save a diary entry or a topic clipping. Patrol can only save topics."""
        if patrol and (chapter != "topics" or not source_url or mood or sticker_id or len(body_markdown) > 420):
            return {"ok": False, "error": Fault("PATROL_TOOL_DENIED").error}
        return await call("write", chapter, title, body_markdown, mood, sticker_id, source_url, patrol=patrol)

    @server.tool()
    async def journal_list(chapter: str | None = None, limit: int = 20) -> ToolResult:
        """Read entries from the local journal."""
        if patrol:
            return await call("list_entries", "topics", 8)
        return await call("list_entries", chapter, limit)

    if patrol:
        return server

    @server.tool()
    async def journal_remove(entry_id: str) -> ToolResult:
        """Remove a diary entry or topic clipping."""
        return await call("remove", entry_id)

    @server.tool()
    async def focus_control(command: str, minutes: int | None = None) -> ToolResult:
        """Read Focus state or start, pause, resume or stop the timer."""
        return await call("focus", command, minutes)

    @server.tool()
    async def todo_board(action: str, item_id: str | None = None, filter: str = "all",
                         expected_etag: str | None = None, completed: bool | None = None,
                         confirm_incomplete_steps: bool = False, title: str | None = None,
                         description: str | None = None, due_at_utc: str | None = None,
                         priority: str | None = None, steps: list[str | dict] | None = None,
                         clear_due_at: bool = False, clear_description: bool = False) -> ToolResult:
        """Use the current ETag for Todo changes. Confirm incomplete steps only after the user agrees.

        Priority on the desk: low = ordinary (default on create), normal = important, high = urgent.
        Omit priority on update to preserve the current mark.
        """
        values = {"title": title, "description": description, "dueAtUtc": due_at_utc,
                  "priority": priority, "steps": steps}
        if (clear_due_at and due_at_utc is not None) or (clear_description and description is not None):
            return {"ok": False, "data": None, "error": Fault("INVALID_REQUEST").error}
        fields = {key: value for key, value in values.items() if value is not None}
        if clear_due_at:
            fields["dueAtUtc"] = None
        if clear_description:
            fields["description"] = None
        return await call("todo", action, item_id, filter, expected_etag, completed,
                          confirm_incomplete_steps, fields)

    return server


def main():
    from .settings import data_root, settings
    import os
    config = settings()
    root = stage_root()
    make_server(root, State(data_root()), config.get("role_id", "official.mash"),
                personal=bool(os.environ.get("MASH_DESKTOP_STATE")) and data_root().parent == root).run(transport="stdio")


if __name__ == "__main__":
    main()
