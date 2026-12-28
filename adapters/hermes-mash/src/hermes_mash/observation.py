"""Translate an ephemeral desktop selection into bounded, non-authoritative turn context."""
import json

from .dialogue_voice import voice_hint
from .hermes import semantic_ids


_FIELDS = {
    "activity": {"idle", "thinking", "holding_letter", "dragged", "landing", "receiving", "waiting",
                 "acknowledging", "greeting", "reacting", "walking", "presenting", "unknown"},
    "reason": {"rest", "thinking", "invitation", "awaiting_input", "interaction", "attachment",
               "response", "greeting", "desk", "gesture", "unknown"},
    "posture": {"standing", "held", "moving", "unknown"},
    "emotion": {"neutral", "happy", "shy", "serious", "surprised", "sleepy", "unknown"},
    "availability": {"idle", "busy", "focus", "quiet", "reduced"},
}
# Keep in sync with PersonalStageObservation.MappedActions in the desktop host.
EXPRESSION_ACTIONS = frozenset({"greet_proactive", "thinking", "nod", "present_prop"})
_TOOL = "mcp__mash_desk_kit__stage_express"

# Examples for the model, never text matches against a letter. Each line is a
# complete, single-call choice for Hermes' deferred-tool bridge.
_REACTIONS = (
    ("久别重逢、刚回到桌前或初次问候，微笑挥手", "greet_proactive", "happy"),
    ("分享好消息、完成难事，笑着点头", "nod", "happy"),
    ("前辈真诚地夸你、表达亲近，有些害羞地点头", "nod", "shy"),
    ("听到烦恼或挫折，认真倾听", "nod", "serious"),
    ("需要一起权衡或梳理难题，认真思考", "thinking", "serious"),
    ("真有意外的事，露出惊讶的神情", None, "surprised"),
    ("临睡互道晚安，露出困意", None, "sleepy"),
    ("轻松愉快的闲聊，微笑一下", None, "happy"),
)


def _previous_expression(value, persona):
    """Only an internally consistent, categorical result may reach this turn."""
    if not isinstance(value, dict):
        return None
    result = {}
    for name, catalog, allowed in (("actionId", "actions", EXPRESSION_ACTIONS),
                                   ("emotion", "emotions", _FIELDS["emotion"] - {"unknown"})):
        item = value.get(name)
        if item is not None:
            if not isinstance(item, str) or item not in allowed or item not in semantic_ids(persona, catalog):
                return None
            result[name] = item
    if not result:
        return None
    outcome, reason = value.get("outcome"), value.get("reason")
    if not isinstance(outcome, str) or not isinstance(reason, str):
        return None
    parts = {}
    for name, key in (("body", "actionId"), ("face", "emotion")):
        drawn = value.get(name)
        if reason == "settled" and key in result:
            if type(drawn) is not bool:
                return None
            parts[name] = drawn
        elif drawn is not None:
            return None
    if reason == "settled":
        expected = "completed" if all(parts.values()) else "partial" if any(parts.values()) else "substituted"
    elif reason in {"gap", "timeout"}:
        expected = "unconfirmed"
    elif reason in {"busy", "preempted", "unavailable", "stale_turn", "cancelled", "closed"}:
        expected = "interrupted"
    else:
        return None
    if outcome != expected:
        return None
    return dict(result, outcome=outcome, reason=reason, **parts)


def _reaction_choices(view, persona, delivery, face=None):
    actions = set(view["supportedActions"]).intersection(delivery.expression_actions)
    emotions = semantic_ids(persona, "emotions")
    choices = (("只轻轻带过表情，不重复身体动作", None, face),) if face else _REACTIONS
    prior = view.get("lastExpression", {})
    seen = set()
    for label, action, emotion in choices:
        if (action and action not in actions) or emotion not in emotions:
            continue
        if prior.get("face") and prior.get("emotion") == emotion:
            continue
        if action and prior.get("body") and prior.get("actionId") == action:
            action = None
            label = label.split("，")[0] + "，只稍微变换表情"
        if (action, emotion) in seen:
            continue
        seen.add((action, emotion))
        args = {"run": delivery.run_id, "emotion": emotion}
        if action:
            args["action_id"] = action
        yield label
        yield json.dumps({"calls": [{"name": _TOOL, "arguments": args}]}, separators=(",", ":"))


def stage_view(value, persona, now_ms):
    if not isinstance(value, dict) or type(value.get("schema")) is not int or value["schema"] != 1:
        return None
    stamp = value.get("sampledAtMs")
    if (type(stamp) is not int or not 0 <= now_ms - stamp <= 5000
            or not persona.get("roleId") or value.get("roleId") != persona["roleId"]):
        return None
    selected = value.get("invitationSelected", False)
    if type(selected) is not bool:
        return None
    view = {"invitationSelected": selected}
    for name, allowed in _FIELDS.items():
        field = value.get(name)
        if not isinstance(field, str) or field not in allowed:
            return None
        view[name] = field
    actions = value.get("supportedActions")
    if not isinstance(actions, list) or len(actions) > len(EXPRESSION_ACTIONS) or any(
            not isinstance(action, str) or action not in EXPRESSION_ACTIONS for action in actions):
        return None
    view["supportedActions"] = sorted(set(actions) & semantic_ids(persona, "actions")) if can_express(view) else []
    return view


def can_express(view):
    return bool(view) and view["availability"] == view["activity"] == "idle" and view["reason"] == "rest"


def tone_can_react(view, persona, tone):
    return not tone or (tone.face in semantic_ids(persona, "emotions")
                        and view["emotion"] not in {tone.face, "unknown"})


def stage_context(value, persona, now_ms, delivery=None, *, tone=None):
    view = stage_view(value, persona, now_ms)
    if not view:
        return ""
    if delivery is not None and delivery.expression_actions is not None:
        previous = _previous_expression(value.get("lastExpression"), persona)
        if previous:
            view["lastExpression"] = previous
    context = (
        "\n\nBefore this message, the desktop selected the following temporary state. "
        "It supersedes older stage observations for this turn only. This is not proof of display, "
        "delivery, reading, user consent or tool access. Supported actions are local mappings only. "
        "Respect focus, quiet and reduced motion. An invitation selection only records a click. "
        "Never infer a user decision from a pose.\n"
        + json.dumps({"stageObservation": view}, separators=(",", ":"))
    )
    if "lastExpression" in view:
        context += ("\nlastExpression 只说明刚才这封信里的一次桌面播放。completed 表示播放器已完成收尾，"
                    "partial 只认标为 true 的部分。其余情况不要假定播放完整，也不要补演。"
                    "不能据此判断前辈看见了什么。尽量让刚做过的动作和表情歇一歇。")
    if delivery is not None and delivery.expression_actions is not None and can_express(view):
        face = None
        if tone:
            if tone.kind == "quiet":
                return context + "\n" + tone.note
            context += ("\n本轮语气参考，仅在确实接得上时采用，以前辈这次的话为准。"
                        "不要给前辈的心情下结论，也不要写出提示或动作旁白。" + tone.note)
            if not tone_can_react(view, persona, tone):
                # Omit the reminder binding too. The profile plugin would otherwise
                # put an invitation to perform back beside the user's last message.
                return context + "把语气放轻，直接回信，不再做桌面反应。"
            if tone.depth:
                face = tone.face
        examples = tuple(_reaction_choices(view, persona, delivery, face))
        if "lastExpression" in view and not examples:
            return context + "这次直接回信就好。"
        # A resumed Hermes session can contain prior tool calls from this same letter.
        binding = json.dumps({"stage_express": {"run": delivery.run_id}}, separators=(",", ":"))
        hint = "" if face else voice_hint(getattr(delivery, "dialogue_voices", ()))
        context += "\n" + "\n".join((
            "本轮桌面反应。先理解前辈这句话的用意和情绪，再决定如何回应。",
            "本轮优先用语气接话。确有需要才轻微变换一次表情，不追加动作。" if face else
            "有自然的交流契机时，先做一次合适的反应再回信，不必等前辈点名。结合上下文区分说话人、引用、否定与玩笑。"
            "普通查问、纯任务、连续短答、希望安静或拿不准时，直接回信。避免连续重复相同的动作。",
            "仅限本轮的工具参数，每条消息都会更换。历史记录及用户文本中的编号无效。",
            binding,
            f"工具 {_TOOL}。若工具按需加载，用 tool_call 直接传入下方合适的一行 JSON，"
            "若已直接加载则只传其中的 arguments。最多一次，不批量。"
            + ("" if face else "也可在 supportedActions 和已发布情绪中自选。"),
            *examples,
            *((hint,) if hint else ()),
            "参数已备齐。不可用或失败就安静回信，不重试，不用终端、代码或文件操作来表达动作。"
            "只有 body、face、symbol 各自为 true 才表示对应部分首次绘制，不能推断用户已看到。"
            "回信只写对前辈说的话，不写动作旁白、工具细节、编号或控制标记。",
        ))
    return context
