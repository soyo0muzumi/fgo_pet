"""Non-production teaching probe. Scripted model, synthetic data, no SDK/API."""

import argparse
import json
import os
from pathlib import Path
import tempfile
from datetime import datetime, timezone


TASKS = [
    {"id": "sample-1", "title": "准备项目演示", "minutes": 60},
    {"id": "sample-2", "title": "整理会议记录", "minutes": 30},
]
MEMORY = {"preferred_first": "整理会议记录"}
SKILL = "先查询任务和可用时间；任务总耗时超过可用时间时，不强行全部安排。"


def emit(stage, **fields):
    print(json.dumps({"time": datetime.now(timezone.utc).isoformat(),
                      "run": "synthetic-demo", "stage": stage, **fields},
                     ensure_ascii=False))


def mock_model(messages, memory):
    """Replace this boundary with a real model later; decisions here are scripted."""
    observations = {m["name"]: m["content"] for m in messages if m["role"] == "tool"}
    if "list_tasks" not in observations:
        return {"type": "tool_call", "id": "call-1", "name": "list_tasks", "args": {}}
    if "get_available_minutes" not in observations:
        return {"type": "tool_call", "id": "call-2", "name": "get_available_minutes", "args": {}}
    tasks = observations["list_tasks"]
    available = observations["get_available_minutes"]
    if memory:
        tasks = sorted(tasks, key=lambda t: t["title"] != memory["preferred_first"])
    selected, used = [], 0
    for task in tasks:
        if used + task["minutes"] <= available:
            selected.append(task["id"])
            used += task["minutes"]
    return {"type": "final", "proposal": {"task_ids": selected, "used_minutes": used}}


def run_loop(personalized=False, fail_tool=False, max_steps=4):
    messages = [{"role": "user", "content": "整理今天的任务，先给提案"}]
    emit("context_prepared", model="scripted_mock", memory_loaded=personalized,
         skill_loaded=personalized)
    if personalized:
        messages.insert(0, {"role": "system", "content": SKILL})
    for step in range(1, max_steps + 1):
        emit("model_request", step=step, message_count=len(messages))
        action = mock_model(messages, MEMORY if personalized else None)
        if action["type"] == "final":
            emit("proposal_ready", **action["proposal"])
            return action["proposal"]
        messages.append({"role": "assistant", "tool_call": action})
        emit("tool_started", step=step, name=action["name"], call_id=action["id"])
        if fail_tool:
            # Fail-stop policy for this probe; not a claim about all agent runtimes.
            emit("run_failed", error_code="SIMULATED_TOOL_UNAVAILABLE")
            return None
        result = {"list_tasks": TASKS, "get_available_minutes": 60}[action["name"]]
        messages.append({"role": "tool", "name": action["name"],
                         "tool_call_id": action["id"], "content": result})
        emit("tool_result_appended", call_id=action["id"], next="model_request")
    emit("run_failed", error_code="STEP_LIMIT")
    return None


def save_state(path, state):
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_suffix(".tmp")
    temp.write_text(json.dumps(state, ensure_ascii=False, indent=2), encoding="utf-8")
    os.replace(temp, path)


def workflow(path, decision, fail_tool, max_steps):
    if decision is None:
        if path.exists():
            emit("existing_workflow", status=json.loads(path.read_text(encoding="utf-8"))["status"])
            return
        proposal = run_loop(fail_tool=fail_tool, max_steps=max_steps)
        if proposal is None:
            return
        save_state(path, {"status": "awaiting_approval", "proposal": proposal, "scheduled": []})
        emit("workflow_paused", next="resume_with_approve_or_reject")
        return
    if not path.exists():
        emit("resume_failed", error_code="CHECKPOINT_MISSING")
        return
    state = json.loads(path.read_text(encoding="utf-8"))
    if state["status"] != "awaiting_approval":
        emit("resume_noop", status=state["status"], reason="already_terminal")
        return
    if decision == "approve":
        # The fake business data and checkpoint share ONE atomic file replacement.
        # An external DB/API requires its own idempotency or reconciliation design.
        state["scheduled"] = state["proposal"]["task_ids"]
        state["status"] = "completed"
    else:
        state["status"] = "rejected"
    save_state(path, state)
    emit("workflow_resumed", status=state["status"], scheduled=state["scheduled"])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=["loop", "memory", "workflow"])
    parser.add_argument("--state", type=Path,
                        default=Path(tempfile.gettempdir()) / "fgo-agent-learning" / "checkpoint.json")
    parser.add_argument("--decision", choices=["approve", "reject"])
    parser.add_argument("--fail-tool", action="store_true")
    parser.add_argument("--max-steps", type=int, default=4)
    args = parser.parse_args()
    if args.max_steps < 1:
        parser.error("--max-steps must be positive")
    if args.mode != "workflow" and args.decision:
        parser.error("--decision requires workflow mode")
    if args.mode == "workflow":
        workflow(args.state, args.decision, args.fail_tool, args.max_steps)
    else:
        run_loop(args.mode == "memory", args.fail_tool, args.max_steps)


if __name__ == "__main__":
    main()
