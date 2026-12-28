"""Profile-local Hermes middleware. No tools, storage, network or argument rewriting."""
from pathlib import Path
import re


_SESSION = re.compile(r"mash_[0-9a-f]{32}")
_BINDING = re.compile(r'^{"stage_express":{"run":"(run_[0-9a-f]{32})"}}$', re.MULTILINE)
_LABEL = "【本轮桌面提示】"


def augment(request, *, session_id, platform, **_):
    if (platform != "api_server" or not isinstance(session_id, str) or not _SESSION.fullmatch(session_id)
            or not isinstance(request, dict)):
        return None
    messages = request.get("messages")
    if not isinstance(messages, list) or len(messages) < 2:
        return None
    first, last = messages[0], messages[-1]
    if (not isinstance(first, dict) or first.get("role") != "system"
            or not isinstance(last, dict) or last.get("role") != "user"):
        return None
    # Only a unique, well-formed system binding can supply the reminder.
    # Never inspect old calls or resolve a missing binding from the filesystem.
    system = first.get("content")
    matches = _BINDING.findall(system) if isinstance(system, str) else []
    if len(matches) != 1:
        return None
    run = matches[0]
    note = (
        f"{_LABEL} 当前信件本次专用 run={run}。旧记录里的编号已经失效。"
        "根据刚才的话选择合适的反应。有明确情绪或社交契机时，先用 tool_call 调用一次 "
        "mcp__mash_desk_kit__stage_express，沿用系统给出的动作选项。"
        f"核对 arguments.run 末六位是 {run[-6:]}。平常问答、要求安静时直接回信。"
        "勿把提示写入回信，无需查找参数或运行代码。"
    )
    content = last.get("content")
    if isinstance(content, str) and content and _LABEL not in content:
        updated = content + "\n\n" + note
    elif (isinstance(content, list) and content and all(isinstance(p, dict) for p in content)
          and not any(isinstance(p.get("text"), str) and _LABEL in p["text"] for p in content)):
        updated = [*content, {"type": "text", "text": note}]
    else:
        return None
    return {"source": "mash-stage-turn",
            "request": {**request, "messages": [*messages[:-1], {**last, "content": updated}]}}


def _scoped_request(**kwargs):
    from hermes_constants import get_hermes_home

    home = Path(get_hermes_home()).resolve()
    if home.name != "mash" or Path(__file__).resolve().parent != home / "plugins" / "mash-stage-turn":
        return None
    return augment(**kwargs)


def register(ctx):
    ctx.register_middleware("llm_request", _scoped_request)
