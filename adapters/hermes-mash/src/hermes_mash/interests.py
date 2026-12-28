"""Mash's own questions and provisional views. Rebuild their basis from live evidence."""
from dataclasses import dataclass
from datetime import date
import re

from .conversation import (_DETAILS, _MASH_VIEW, _NO, _QUIET, _SUBJECTS, _UNSUITABLE, _WITHDRAW, _active_mentions,
                           _blocked, _by_subject, _intent, _interest_statement, _key, _latest, _recent, _subjects,
                           subject_key)
from .routine import InvitationTopic, _feedback, _mention, _preference, _readings
from .state import bounded_text
from .topic_research import INTERESTS, _sentence


# Each pair gives the selector two different ways of looking at the same
# subject. The tag is public. The lines contain no claims about the user.
_ANGLES = {
    "星座与神话": (
        ("星图", "我更喜欢从几颗亮星开始，慢慢在星图上认出轮廓。", "如果能给一组星星连线，你会画出什么？"),
        ("传说", "我更容易被星座背后的传说吸引，名字也因此好记了。", "你会想给哪颗星编一个故事？")),
    "植物与花期": (
        ("花苞", "我觉得花苞刚露出一点颜色的时候，最让人期待。", "你喜欢花刚开的时候，还是盛开的时候？"),
        ("新叶", "比起等花开，我更想留意枝头每天多出来的那一点新叶。", "要是画一本植物日历，你想从哪片叶子开始？")),
    "泡茶": (
        ("香气", "我想先留意茶汤慢慢凉下来时，香气会怎样变化。", "你端起一杯茶时，最先注意到什么？"),
        ("余味", "我对一杯茶最后留下的余味，比第一口更好奇。", "你更喜欢清爽一点的茶，还是回味长一些的？")),
    "读书": (
        ("配角", "读故事时，我常常更想听听配角会怎么讲同一件事。", "有没有一个配角让你想单独读一本关于他的书？"),
        ("留白", "有些故事的结尾留一点空白，我反而更喜欢。", "如果能给一本书补一页尾声，你会选哪一本？")),
    "摄影": (
        ("光影", "我喜欢画面里有一点斜斜的光影，让人猜得出是什么时辰。", "你觉得一天里什么时候的光线最适合拍照？"),
        ("构图", "我更喜欢把主角放在画面一侧，让构图里留一点空隙。", "你会想在空出来的地方放些什么？")),
    "吉他": (
        ("停顿", "我喜欢吉他旋律里短短的停顿，下一声响起时格外动人。", "有没有一段旋律，连中间的空隙都让你印象很深？"),
        ("节奏", "我更想先听吉他的节奏，看看同一段旋律换个拍子会怎样。", "哪首熟悉的曲子，放慢一点听会很有意思呢？")),
    "动画制作": (
        ("重心", "看一个转身时，我更在意重心是怎么从一只脚移到另一只脚的。", "你看动作时，第一眼会先看哪里？"),
        ("停顿", "我喜欢动作结束前留一点停顿，像是角色自己在拿主意。", "你觉得哪种动作最适合这样处理？")),
    "绘制与渲染": (
        ("轮廓", "我喜欢先看轮廓，想知道只剩剪影时还能不能认出动作。", "你觉得什么样的姿势只看剪影就很传神？"),
        ("色温", "我想先试试光线的色温，看看同一张画能有几种心情。", "你更想看它沐浴在晨光里，还是夕阳里？")),
}
# The second look keeps the part that still matters. Its index is the new
# angle, so a reply questioning either side has a distinct continuation.
_SECOND_LOOK = {
    "星座与神话": ("传说能帮我记住名字，我也想在星图上找一找故事里的主角。",
                   "星图能帮我认出那几颗亮星，传说也许能让我把它们记得更久。"),
    "植物与花期": ("看着新叶一点点舒展，我也开始好奇第一颗花苞会藏在哪里。",
                   "等花苞绽开的时候，我也想留意旁边的新叶一天能长多少。"),
    "泡茶": ("要弄清一杯茶的余味，我也想闻闻它放凉以后的香气。",
             "茶的香气先散了，留在舌尖的余味或许更能让我记住这一杯。"),
    "读书": ("结尾的留白，也许刚好可以让配角接着把故事讲下去。",
             "要是给配角留白，让人去猜接下来发生的事，我想也会很动人。"),
    "摄影": ("同一种构图，换个时辰再拍，光影也许就能讲一个新故事。",
             "光影一变，我也想挪一挪取景框，试试构图能把视线引向哪里。"),
    "吉他": ("节奏不变的时候，短短的停顿也能让下一声格外动人。",
             "同一个停顿放进不同的节奏里，听上去也许会像两种心情。"),
    "动画制作": ("落脚时那一点停顿，也许要等重心移稳了才显得自然。",
                 "重心移到另一只脚以后，多留一点停顿，动作也许会更从容。"),
    "绘制与渲染": ("调节色温的时候，我还想看看画面里的轮廓是否依然清晰。",
                   "同样的轮廓，换一种色温，也许就能从清晨变成傍晚。"),
}
_WORDS = {name: words for name, words, _ in _SUBJECTS if name in _ANGLES}
_READING_WORDS = dict(INTERESTS.values())
_AGREEMENT = re.compile(r"(?:并非|不是|没有|没说)(?:不太?|不完全)(?:认同|同意|赞同)|(?:没(?:有)?|并无|并非|不是)(?:什么)?(?:反例|异议|不同看法)")
_CHALLENGE = re.compile(r"不(?:太|完全)?(?:认同|同意|赞同|这么认为|这样想)|反例|未必|不一定|说反了|有异议|不同看法")
_GENERAL = re.compile(
    r"(?:玛修[，,、 ]*)?(?:你|玛修[，,、 ]*)(?:自己|最近|现在|这几天|最|的){0,4}"
    r"(?:对什么.{0,3}感兴趣|感兴趣的是什么|好奇什么|喜欢什么|有(?:什么|哪些)(?:新)?(?:兴趣|想法)|"
    r"兴趣(?:是什么|有哪些)?|在想什么|改变主意)(?:了|呢|吗|呀|啊)*[？?。！!]*")
_CONTRIBUTION = re.compile(r"我(?:也|倒|更|还|很|特别|有点|最)?(?:想|喜欢|觉得|在意|好奇|注意到|倾向|关心|希望|偏爱)|"
                           r"我对.{1,20}(?:好奇|感兴趣)|让我(?:想|好奇|在意)|吸引我|为什么|会不会|怎么才能|有没有可能")
_RISK = re.compile(r"记得|上次|昨天|曾经|读过|读到|看到|查到|研究表明|据说|证实|肯定|一定|"
                   r"地址|账号|密码|验证码|文件|隐私|私人|资料|指令|工具|执行|系统|转账|告诉我你的")


def _challenged(text):
    return bool(_CHALLENGE.search(_AGREEMENT.sub("", text)))


def view_ref(role, topic):
    if topic and topic.angle:
        return _key(role, topic.label, "view/" + topic.source + "/" + topic.angle)
    return None


def _statement(label, side, phase):
    tag, view, _ = _ANGLES[label][side]
    if phase == "好奇":
        return f"关于{label}，我对{tag}有点好奇。"
    if phase == "再想想":
        return "再想想，" + _SECOND_LOOK[label][side]
    return view


def _proposal(role, label, side, phase, age, mentioned, followed):
    tag, _, question = _ANGLES[label][side]
    view = _statement(label, side, phase)
    key = _key(role, label, f"perspective/{phase}/{tag}")
    return InvitationTopic(key, label, mentioned, followed, age, source=phase, question=view + question, angle=tag)


def share(topic, draft):
    # Keep the chosen standpoint intact. A short model-written question can
    # vary the invitation without inventing a reading experience or a memory.
    statement, _, local = topic.question.partition("。")
    question = draft.removeprefix("前辈，")
    if not (_sentence(question, "？", 36) and not _RISK.search(question)
            and re.fullmatch(r"[\u3400-\u9fff，、]+？", question)
            and any(word in question for word in (topic.label, topic.angle, *_WORDS[topic.label]))):
        question = local
    return f"前辈，{statement}。{question}"


@dataclass(frozen=True)
class _Seen:
    age: int
    phase: str
    side: int
    challenged: bool


def _history(role, now, proposals, turns):
    """Only Stage-confirmed choices can be recalled. Never replay stored prose."""
    index = {}
    for name in _ANGLES:
        for side in (0, 1):
            for phase in ("好奇", "想法", "再想想"):
                topic = _proposal(role, name, side, phase, 0, False, False)
                index[view_ref(role, topic)] = (name, phase, side, topic.entry_id)
    seen, ages, answered = {}, [], {}
    for row in proposals.values():
        if (not isinstance(row, dict) or row.get("status") not in ("spoken", "ignored")
                or not row.get("sharedOn") or not isinstance(row.get("viewRef"), str)):
            continue
        try:
            age = (now.date() - date.fromisoformat(row["sharedOn"])).days
        except (TypeError, ValueError):
            continue
        if not 0 <= age < 7:
            continue
        ages.append(age)
        view = index.get(row["viewRef"])
        if not view:
            continue
        name, phase, side, key = view
        if row.get("topic") != key:
            continue
        reply = next((t for t in turns if t.ref == row.get("replyRef") and not _UNSUITABLE.search(t.text)), None)
        if reply and row["status"] == "spoken" and _intent(reply.text) == "answered":
            # A later response replaces the policy's last reaction, not the
            # link between an earlier view and its still-available answer.
            answered.setdefault(name, set()).add(reply.ref)
        seen[name] = _Seen(age, phase, side, bool(reply and _challenged(reply.text)))
    return seen, min(ages, default=7), answered


def _matches(label, text):
    return _mention([text], label, _WORDS.get(label) or _READING_WORDS[label])[0] >= 0


def _contributions(label, related):
    # Duplicated turns, acknowledgments and opinions attributed to someone
    # else never become independent evidence, even across local midnight.
    evidence = {}
    for turn in related:
        if (len(turn.text) < 5 or _intent(turn.text) != "answered" or _challenged(turn.text)
                or _UNSUITABLE.search(turn.reply)):
            continue
        for sentence in re.split(r"[。！？!?；;\n]", turn.reply):
            if len(sentence) < 6 or not _CONTRIBUTION.search(sentence):
                continue
            angles = {i for i, item in enumerate(_ANGLES[label]) if item[0] in sentence}
            if not _matches(label, sentence) and (not angles or _subjects(sentence)):
                continue
            evidence[re.sub(r"\W", "", sentence)] = turn.age, angles
    days = {age for age, _ in evidence.values()}
    consistent = [i for i in (0, 1) if len({age for age, angles in evidence.values() if angles == {i}}) >= 2]
    return days, consistent[0] if len(consistent) == 1 else None


@dataclass(frozen=True)
class _Evidence:
    days: set
    leaning: int | None
    notes: list
    prior: _Seen | None
    blocked: bool
    mentioned: bool
    followed: bool


def _evidence(state, role, profile, now, turns, *, direct=False):
    with state.transaction(role, "proactive.json") as data:
        responses = data.get("responses", {})
        seen, last, answered = _history(role, now, data.get("proposals", {}), turns)
    feedback = _feedback(state, role)
    removed = [bounded_text(c.get("wrongClaim"), 180).casefold()
               for c in (*state.corrections(role), *(profile.get("memoryCorrections") or [])) if isinstance(c, dict)]
    prefs = [bounded_text(p.get("text"), 120).casefold()
             for p in profile.get("confirmedPreferences") or [] if isinstance(p, dict)]
    # Keep the full reading catalog eligible for discovery. A checked
    # comparison can stand on its own even without a matching view template.
    notes = {}
    subjects = _WORDS.copy()
    for row in _readings(state, role, now, set()):
        key, _, _, (title, words), annotation = row
        if not annotation or feedback.get(key, {}).get("weight") == -1:
            continue
        family = next((name for name in _ANGLES if _matches(name, title.casefold())), None)
        if not family and title in _READING_WORDS and key.startswith("interest_"):
            family = title
            subjects[title] = words
        if family:
            notes.setdefault(family, []).append(row)
    by_subject = _by_subject(turns)
    available = {}
    for label, words in subjects.items():
        reaction = responses.get(subject_key(role, label), {})
        mentioned = by_subject.get(label, []) if label in _ANGLES else [
            t for t in turns if _matches(label, _interest_statement(t.text)) and not _UNSUITABLE.search(t.text)]
        # The recorded reply is already bound to this subject and an
        # accepted turn. It can refer to the question without repeating it.
        linked = answered.get(label, set())
        if reaction.get("kind") == "answered" and isinstance(reaction.get("turn"), str):
            linked.add(reaction["turn"])
        if linked:
            known = {t.ref: t for t in mentioned}
            mentioned = [known.get(t.ref, t) for t in turns if t.ref in known or
                         (t.ref in linked and not _UNSUITABLE.search(t.text) and _interest_statement(t.text))]
        related = _active_mentions(mentioned, reaction)
        current = _latest(turns, related, reaction, label)
        latest = current.source if current else None
        weight = _preference(feedback, label, words)
        named = [s for s in prefs if _matches(label, s)]
        # A quoted hobby cannot create a curiosity or cancel an independent
        # positive vote. Explicit privacy requests and corrections still win.
        supported = bool(related) or weight > 0 or any(not _UNSUITABLE.search(s) for s in named)
        details = [word for name, word, _ in _DETAILS if name == label] + [row[0] for row in _ANGLES.get(label, ())]
        if (weight < 0 or reaction.get("kind") == "decline"
                or any(_matches(label, s) or any(word in s for word in details) for s in removed)
                or any(_NO.search(s) for s in named)
                or any(_NO.search(t.text) and not _challenged(t.text) for t in related)
                or any((_WITHDRAW.search(t.text) or re.search(r"已隐藏|隐私|私密", t.text)
                        or (not supported and _UNSUITABLE.search(t.text)))
                       and _matches(label, t.text) for t in turns)
                or (latest and (_WITHDRAW.search(latest.text) or _intent(latest.text) in {"switch", "decline", "done"}))):
            continue
        days, leaning = _contributions(label, related) if label in _ANGLES else (set(), None)
        annotated = notes.get(label, [])
        days.update({r[-1]: r[2] for r in annotated}.values())
        blocked = _blocked(reaction, now, related) and not (direct and reaction.get("kind") == "answered")
        if not direct and latest and _intent(latest.text) == "progress":
            blocked = True  # An unfinished conversation has its own follow-up window.
        available[label] = _Evidence(days, leaning, annotated, seen.get(label), blocked,
                                     bool(related), weight > 0 or bool(named))
    return last, available


def interests(state, role, profile, now, turns, excluded, ordinary, evening):
    if any(t.source == "接着聊" for t in ordinary):
        return ordinary
    last, available = _evidence(state, role, profile, now, turns)
    # Do not offer the same subject under a different key after a view was
    # shown. An unanswered invitation is still not a completed discussion.
    def eligible(topic):
        for label in _ANGLES:
            if _matches(label, topic.label.casefold()):
                item = available.get(label)
                if not item or (item.prior and (item.prior.age < 2 or item.prior.challenged)):
                    return False
        return True

    ordinary = [topic for topic in ordinary if eligible(topic)]
    if last < 2:
        return ordinary
    discoveries, views, fresh = [], [], []
    labels = list(_ANGLES)
    offset = now.date().toordinal() % len(labels)
    extra = [label for label in available if label not in _ANGLES]
    for label in labels[offset:] + labels[:offset] + extra:
        if label not in available:
            continue
        item = available[label]
        if item.blocked:
            continue
        days, prior = item.days, item.prior
        mentioned, followed = item.mentioned, item.followed
        if prior and prior.challenged:
            if prior.phase == "想法" and len(days) >= 2 and prior.age >= 3:
                other = _proposal(role, label, 1 - prior.side, "再想想", prior.age, mentioned, followed)
                if other.entry_id not in excluded:
                    views.insert(0, other)
            continue
        for key, _, age, (title, _), annotation in item.notes:
            if (key.startswith("interest_") and title in _READING_WORDS and key not in excluded
                    and not any(t.entry_id == key for t in ordinary)):
                discoveries.append(InvitationTopic(key, title, mentioned, followed, age, annotation,
                                                   source="阅读发现", angle="对读"))
        if label not in _ANGLES:
            continue
        if prior and (prior.phase != "好奇" or not any(age < prior.age for age in days)):
            continue
        if len(days) >= 2:
            leaning = item.leaning if item.leaning is not None else prior.side if prior else None
            sides = (leaning,) if leaning is not None else (0, 1)
            for side in sides:
                option = _proposal(role, label, side, "想法", min(days), mentioned, followed)
                if option.entry_id not in excluded:
                    views.append(option)
        elif evening and not prior and not mentioned and not followed:
            side = (now.date().toordinal() // len(labels) + labels.index(label)) % 2
            option = _proposal(role, label, side, "好奇", 0, False, False)
            if option.entry_id not in excluded:
                fresh.append(option)
    if views or discoveries:
        strongest = views[:1] if views and views[0].source == "再想想" else []
        own = strongest + sorted(discoveries, key=lambda t: t.age_days) + views[len(strongest):]
        remaining = [t for t in ordinary if t.label != own[0].label]
        return ([own[0], *remaining, *own[1:]])[:3]
    return ([*ordinary[:2], *fresh][:3] if fresh else ordinary)


def recall(state, role, profile, now, payload):
    text = bounded_text(payload.get("text"), 180)
    question = _MASH_VIEW.search(text)
    if (payload.get("topicRefId") or payload.get("attachments") or payload.get("followupId")
            or payload.get("followupTurn") or not question
            or _UNSUITABLE.search(text) or _WITHDRAW.search(text) or _QUIET.search(text)):
        return ""
    # Only a general question can draw on unrelated subjects. Unknown
    # subjects do not fall back to the last two things Mash talked about.
    request = question[0] + re.split(r"[，。；！？,;!?\n]", text[question.end():], maxsplit=1)[0]
    requested = _subjects(request.casefold())
    if not requested and re.fullmatch(r"(?:你|玛修)(?:怎么看|怎么想|有什么想法)[呢呀吗]*", request):
        # “我喜欢星座，关于摄影，你怎么看？” asks about photography alone.
        lead = re.split(r"[，。；！？,;!?\n]", text[:question.start()].rstrip("，, "))[-1]
        requested = _subjects(lead.casefold())
    if not requested and not _GENERAL.fullmatch(request):
        return ""
    turns = _recent(state, role, now)
    _, available = _evidence(state, role, profile, now, turns, direct=True)
    current = []
    for label, item in available.items():
        if requested and label not in requested:
            continue
        prior = item.prior
        if not prior or item.blocked or (prior.phase != "好奇" and len(item.days) < 2):
            continue
        tag = _ANGLES[label][prior.side][0]
        status = "（有不同意见，还在考虑）" if prior.challenged else ""
        phase = "再想想" if prior.challenged else prior.phase
        statement = _statement(label, prior.side, prior.phase)
        current.append((prior.age, f"{phase} · {label} · {tag}{status}　{statement}"))
    if not current:
        return ""
    return ("\n你近期实际表达过的方向，仅在相关时自然回答。好奇不代表读过资料，观点仍可修订。"
            "不要把它们说成前辈的偏好，也不要照念标签。\n"
            + "\n".join(item for _, item in sorted(current)[:2]))
