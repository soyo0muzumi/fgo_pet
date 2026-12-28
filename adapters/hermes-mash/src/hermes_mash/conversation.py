"""Local evidence for personal invitations. Only catalog labels leave this module for selection."""
from dataclasses import dataclass, replace
from datetime import datetime, timedelta
from hashlib import sha256
from heapq import nlargest
import re

from .proactive import TopicResponse
from .routine import InvitationTopic, _feedback, _mention, _preference
from .state import bounded_text
from .topic_research import reading_topic


# Short local alternatives when a selector returns only its decision. No letter
# fragments, names, document contents or task titles are interpolated into them.
_SUBJECTS = (
    ("吉他", ("吉他",), "练吉他的时候，有没有哪一小段让你忍不住想再弹一遍？"),
    ("钢琴", ("钢琴",), "如果今晚能听你弹一小段钢琴，你会选哪一段呢？"),
    ("音乐", ("音乐", "听歌", "歌单"), "最近有没有一首歌，听完还会想从头再听一次？"),
    ("摄影", ("摄影", "拍照", "相机"), "如果今天只留一张照片，你会想拍下什么？"),
    ("画画", ("画画", "绘画", "插画", "素描"), "要是画一张今天的小插画，你会先画什么？"),
    ("读书", ("读书", "看书", "小说", "阅读"), "最近读到的故事里，有没有谁让你特别在意？"),
    ("电影", ("电影", "看剧", "追剧"), "最近看过的片子里，有没有一个镜头让你一直记着？"),
    ("游戏", ("玩游戏", "打游戏", "游戏设计"), "玩游戏时，你更喜欢慢慢探索，还是先跟着故事走呢？"),
    ("星座与神话", ("星座", "星空", "天文", "观星"), "如果今晚能看见满天星星，你最想先找到哪一颗？"),
    ("植物与花期", ("植物", "养花", "花期", "园艺"), "如果窗边能添一盆植物，你会选什么呢？"),
    ("旅行", ("旅行", "旅游", "出游"), "如果能腾出一个下午随意走走，你想去哪儿？"),
    ("咖啡", ("咖啡", "拿铁", "手冲"), "你喜欢的咖啡，最吸引你的是香气还是入口的味道？"),
    ("泡茶", ("泡茶", "茶汤", "喝茶"), "忙完以后，你最想给自己泡一杯什么茶？"),
    ("料理", ("做饭", "烘焙", "料理", "做菜"), "如果今天有空慢慢做一道菜，你想做什么？"),
    ("跑步", ("跑步", "慢跑", "夜跑"), "跑步时，你更喜欢听着歌，还是听周围的声音？"),
    ("散步", ("散步", "遛弯"), "散步时，有没有一段路让你总想走慢一点？"),
    ("猫", ("养猫", "我家猫", "小猫", "猫咪"), "小猫做什么动作时，你最容易忍不住笑出来？"),
    ("狗", ("养狗", "我家狗", "狗狗", "小狗"), "小狗最让你心软的瞬间是什么样的？"),
    ("动画制作", ("blender", "骨骼", "建模", "动画制作", "反向运动学", "转身动作", "角色转身", "角色的转身"), "做动画时，有没有哪个小动作是你特别想做自然的？"),
    ("绘制与渲染", ("渲染", "着色器", "光照"), "你最近更想试试什么样的光影效果？"),
    ("编程", ("编程", "写代码", "调试", "写程序"), "最近写代码时，有没有哪个小发现让你觉得很巧妙？"),
    ("智能体", ("智能体", "agent", "hermes"), "如果能让智能体替你记住一件小事，你希望是哪件事？"),
    ("无线通信", ("无蜂窝", "mimo", "信道估计", "无线通信"), "最近研究无线通信时，哪一点最值得再琢磨一下？"),
    ("学习与复习", ("复习", "备考", "做题", "考试"), "最近复习时，有没有哪一处终于想通了？"),
    ("一起解决难题", ("终于解决", "终于弄懂", "终于做完", "一起完成", "终于搞定"), "上次那件终于做成的事，最让你有成就感的是哪一步？"),
)
_NO = re.compile(r"不(?:再|太|想|爱|喜欢|感兴趣|要|用|聊|是|懂)|没兴趣|别(?:再|聊|提|问)|讨厌|反感|忘掉|取消关注|少聊|少提|不要")
_REPORTED = (r"转述|引用|翻译|测试用|模拟(?:情景|场景|对话|话题)|举个?例|比方说|假如|假设|如果我|"
             r"室友|同桌|同伴|弟弟|妹妹|哥哥|姐姐|(?<!吉)[他她](?:的|们|要|刚|明天|已经)|[「『“‘`\"]")
_UNSUITABLE = re.compile(_REPORTED + r"|已隐藏|不要记|别记|保密|隐私|私密|"
                         r"朋友|同事|同学|别人|听说|(?<!吉)[他她](?:说|最近|今天|还在)|"
                         r"(?:代|替|帮)[他她]问|(?:没有|没)说|https?://", re.I)
_QUIET = re.compile(r"(?:别|不要|不用)(?:再)?(?:来?打扰(?![他她]|别人|其他|朋友|同事)|主动|来找我聊|给我发(?:消息|信))|"
                    r"先别聊|不想聊天|(?<![不没])想安静|让我静静|让我安静|不想被打扰|请勿打扰|(?:今天|今日)勿扰")
_BUSY = re.compile(r"(?:我|我现在|我这会儿?|现在|这会儿?)(?:正|还)?(?:在(?:忙|开会)|有点忙|没空|不方便)(?:呢|呀|了)?")
_QUIET_DAY = re.compile(r"今天|今日|一整天|到明天")
_PAUSE_TOPIC = re.compile(r"(?:别|不要|不用|不想|先不)(?:再)?(?:主动)?(?:来?找我|跟我|和我)?(?:聊|问|提|谈|说)")
_WELCOME = re.compile(r"(?:可以|欢迎)(?:继续|再)?主动(?:找我|来找我|和我|跟我|聊|说|问)|"
                      r"恢复主动(?:邀请|聊天|提醒)|不用(?:再)?(?:保持安静|静音)了")
_QUOTED = re.compile(_REPORTED + r"|(?:朋友|同事|同学|别人|他|她)说")
_NOT_WELCOME = re.compile(r"(?:不[想用要能]?|没|别|禁止).{0,4}(?:可以|欢迎|恢复)")
_NOT_QUIET = re.compile(r"(?:不是|并非|没有说|没说).{0,4}(?:想安静|别打扰|不要打扰|不想聊天|不想被打扰|勿扰)")
_WITHDRAW = re.compile(r"不要记|别记|不用记|请忘掉|忘了刚才|保密")
_SIGNAL = re.compile(r"喜欢|感兴趣|最近|今天|这周|我也?在|我想|想学|打算|准备|一起|练习|正在|终于|上次|我家|爱好")
_OPT_OUT = re.compile(r"不想再聊|少聊|少提|取消关注|(?:别|不要|不用)再(?:问|提|聊|说)|"
                      r"以后.{0,5}(?:别|不要|不想|不用|不再)再?(?:问|提|聊|说)")
_NAMED_OPTOUT = re.compile(
    r"(?:玛修[，,]?)?(?:请)?(?:以后|今后|往后|从现在起)(?:请|我|都)?(?:别|不要|不用|不想|不再)再?"
    r"(?:主动)?(?:找我|跟我|和我)?(?:问|提|聊|谈|说)(?:我的?)?(?:关于)?(.{1,16}?)(?:的事情?|这个话题|的话题)?(?:了|啦|吧)?[。！!]*")
_DECLINE = re.compile(r"(?<!不是)(?:不太|不|没什么|没有|没)(?:感兴趣|兴趣|喜欢)|不感冒|讨厌这个话题")
_SPECIFIC_ITEM = re.compile(r"[这那](?:一)?(?:首|张|幅|本|部|个版本|个动作|个角色|个场景|段|道题)")
_LATER = re.compile(r"(?:晚一?[点些]|回头|下次|改天|明天|等会儿?|一会儿?|之后|有空|忙完|过会儿?|稍后)"
                    r"(?:我们)?(?:再)?(?:跟我)?(?:聊|说|谈|问|看|讨论|吧|好吗|[，。！]|$)|"
                    r"我(?:正|还|现在)?在(?:忙|开会)|现在(?:有点忙|不方便|没空)|等我忙完|"
                    r"(?:今天|现在|暂时|这会儿?)先?(?:不想|别|不|不太想|没)(?:说|聊|问|提|谈|兴趣|感兴趣)|"
                    r"先放(?:一)?放|先忙|别催我")
_SWITCH = re.compile(r"换(?:一|个|一个|下)?(?:话题|主题)|聊(?:点|些|个)?别的|先不说这个|"
                     r"(?:不想|别|不|先别|先不用)再?(?:说|聊|谈|提|问)(?:我)?(?:这个|这些|它|了)|"
                     r"跳过这个|到此为止|先这样|^换一?个(?:吧|[。！]|$)|^不用了")
_RESUME = re.compile(r"(?:又想|重新|愿意继续|可以再|可以继续|继续|还是想|想再|恢复|可以多|以后多)"
                     r"(?:说说|谈谈|聊聊?|讨论|提起|关注)")
# Shared activities can be muted and restored like other invitation topics.
# Keep them outside _SUBJECTS: only actual activity can create one.
_ACTIVITIES = {
    "今天的专注": ("专注", "专注时间", "专注记录", "专注计时"),
    "完成待办": ("待办", "待办事项", "待办任务", "完成的待办", "完成的待办事项"),
}
_DONE = re.compile(r"(?<!没)(?<!未)(?<!没有)(?:解决了|搞定了|做完了|调好了|修好了|弄好了|练会了|完成了|已经解决|"
                   r"已经搞定|已经完成|已经弄懂|没问题了|很顺了|很自然了|调顺了|对上了|就按这版|不再?卡了)(?!吗|没)")
_GREETING = re.compile(r"^玛修[，,！!、 ]\s*")
_EXAM_OVER = re.compile(r"我?(?:今天|刚刚|这次|刚才)?我?(?:已经|总算|终于|刚)?"
                        r"(?:(?:这场|那场|今天的)?考试(?:已经|终于)?结束|(?:考试)?考完试?)(?:了|啦)?[呀呢啊。！!]*")
_OPEN = re.compile(r"还(?:在(?:调|改|做|练|试|学|研究|努力)|卡|没|需要|得再)|没(?:有)?(?:解决|搞定|调好|弄懂|学会|做完)|"
                   r"不(?:太)?(?:顺|自然|熟练|会|稳定)|卡(?:在|住|了)|有点(?:卡|难|僵|生硬)|"
                   r"很难|生硬|遇到困难|明天(?:打算|想|准备|要|继续|再试|再调)|继续(?:练|学|做|改|试|调)")
_SHORT_PROGRESS = re.compile(r"(?:(?:又|再)试了几?[^，。]{0,4}[，,])?(?:我|这个|这件事|现在|暂时|目前|还是|仍然|又|也|有点|挺)*"
                             r"(?:还在(?:调|改|做|练|试|学)|还?没(?:有)?(?:解决|搞定|调好|练会|学会|做完|完成|对上|弄懂)|"
                             r"还?卡(?:住|着|了)?|难|生硬|不(?:太)?顺)(?:呢|了|啊|呀|哦)?[。！!]*")
_SHORT_DONE = re.compile(r"(?:我|这件事|那件事|这个|那个|问题|现在|刚才|上次|已经|终于|总算|后来|都|也|又|啦)*"
                         + _DONE.pattern + r"(?:了|啦|呢|啊|呀)?[。！!]*")
_DETAILS = (
    ("吉他", "换和弦", "上次练的换和弦，现在弹起来顺手些了吗？"),
    ("动画制作", "转身", "上次调整的转身动作，后来顺畅一些了吗？"),
    ("动画制作", "口型", "上次在调的口型，后来和声音对上了吗？"),
    ("动画制作", "骨骼", "上次那处骨骼的调整，后来有新思路了吗？"),
    ("绘制与渲染", "光照", "上次调的光照，后来更接近你想要的效果了吗？"),
    ("编程", "调试", "上次调试时卡住的地方，后来有眉目了吗？"),
)
_RECAP = re.compile(
    r"(?:玛修[，,]?)?(?:请|我想|能不能|可以)?(?:我们|咱们|我)?"
    r"(?:(?:上次|刚才|之前|昨天)?(?:我们|咱们|我)?(.{0,18}?)(?:聊|说|谈|讲|讨论)到哪(?:儿|里|一步)?(?:了|来着)?"
    r"|(?:接着|继续)(?:聊|说|谈)?(?:上次|刚才|之前|昨天)(?:的)?(.{0,18}?)(?:的话题|话题|聊|说|谈)?)"
    r"(?:吧|呢|吗)?[。！？!?]*")


_MASH_VIEW = re.compile(
    r"(?:你|玛修[，,、 ]?)(?:(?!前辈)[^我咱，。！？!?；;]){0,12}(?:喜欢|好奇|兴趣|在想什么|想法|怎么看|怎么想|改变主意)")
_PREFERENCE_CHECK = re.compile(
    r"(?:你|玛修).{0,6}(?:记得|知道|猜|觉得|认为).{0,4}(?:我|前辈).{0,8}(?:喜欢|兴趣|爱好|偏好)")
_ASK_MASH = re.compile(r"(?:你|玛修)(?:(?!前辈)[^我咱，。！？!?；;]){1,24}(?:吗|么|呢)")
_SUBJECT_NAMES = {name for label, words, _ in _SUBJECTS for name in (label, *words)}


def _interest_statement(text):
    # Keep “我在学摄影” but not “你喜欢读书吗？” in the same message.
    # Asking Mash to guess or recall a preference is not confirmation either.
    if "你" not in text and "玛修" not in text:
        return text
    kept, removed = [], False
    for sentence in re.split(r"[。；！？;!?\n]", text):
        # The comma in “玛修，最近喜欢读书吗？” belongs to the question.
        parts = re.split(r"[，,]", re.sub(r"玛修[，,、 ]\s*", "玛修", sentence))
        for i, part in enumerate(parts):
            if _MASH_VIEW.search(part) or _PREFERENCE_CHECK.search(part) or _ASK_MASH.fullmatch(part):
                removed = True
                parts[i] = ""
                # A bare subject introducing a question is not a statement.
                if i and re.sub(r"^(?:关于|对于|至于|说起)", "", parts[i - 1]) in _SUBJECT_NAMES:
                    parts[i - 1] = ""
        kept.extend(part for part in parts if part)
    return "，".join(kept) if removed else text


def _recap_request(text):
    """Return an optional catalog subject for an explicit request to pick up a conversation."""
    match = _RECAP.fullmatch(text)
    if not match or _UNSUITABLE.search(text) or _WITHDRAW.search(text) or _NO.search(text):
        return None
    topic = (match[1] or match[2] or "").strip()
    if topic in {"", "聊天", "的聊天"}:
        return ""
    names = _subjects(topic)
    names.update(label for label, word, _ in _DETAILS if word in topic)
    return next(iter(names)) if len(names) == 1 else None


def subject_key(role, label):
    # A related reading and an ordinary invitation share the same opt-out.
    family = next((name for name, words, _ in _SUBJECTS if name == label
                   or _mention([label.casefold()], name, words)[0] >= 0), label)
    return _key(role, family, "subject")


def _turn_key(role, letter, message):
    return _key(role, letter, message)


def wants_quiet(turns, now, cooldown_minutes):
    # Newest first, using only the same bounded completed turns as selection.
    # An unrelated question does not revoke an explicit request for the day.
    for i, turn in enumerate(turns):
        if turn.age:
            break
        if _QUOTED.search(turn.text):
            continue
        for clause in reversed(re.split(r"[，,。！？!?；;]", turn.text)):
            if _WELCOME.search(clause) and not _NOT_WELCOME.search(clause):
                return False
            if (i == 0 and _BUSY.fullmatch(clause.strip())
                    and now - turn.at < timedelta(minutes=cooldown_minutes)):
                return True
            if not _QUIET.search(clause) or _NOT_QUIET.search(clause):
                continue
            if _PAUSE_TOPIC.search(clause) and _invitation_subjects(clause):
                continue
            if i == 0 or _QUIET_DAY.search(turn.text):
                return True
    return False


def _work_updates(text):
    # Track the separate parts of a single update. Finishing one part need
    # not close another, even when both belong to the same catalog subject.
    states = {}
    detail = None
    for clause in re.split(r"[，,。；;！？!?\n]|但是|不过", text):
        detail = next((word for _, word, _ in _DETAILS if word in clause), detail)
        if _DONE.search(clause) or _EXAM_OVER.fullmatch(clause):
            states[detail] = "done"
        elif _OPEN.search(clause) or "有点慢" in clause:
            states[detail] = "progress"
    return states


def _intent(text):
    if re.search(r"(?:今天|现在|暂时|这会儿?)先?(?:别|不要|不想|不用)再(?:聊|说|提|问)", text):
        return "later"
    if _OPT_OUT.search(text):
        return "decline"
    if _LATER.search(text):
        return "later"
    if _DECLINE.search(_interest_statement(text)):
        return "switch" if _SPECIFIC_ITEM.search(text) else "decline"
    if _SWITCH.search(text):
        return "switch"
    if _QUIET.search(text):
        return "later"
    updates = _work_updates(text)
    if "progress" in updates.values():
        return "progress"
    return "done" if updates else "answered"


def topic_response(payload, topic, now):
    role = payload["roleId"]
    text = bounded_text(payload["text"], 180).casefold()
    if payload.get("attachments") or payload.get("followupId") or _UNSUITABLE.search(text):
        return None
    if topic:
        if topic.get("questionYouAsked") and topic["id"].startswith("chat_"):
            label = topic["subject"]
        elif topic.get("verificationStatus") == "auto_noted" and (reading := reading_topic(topic)):
            label = reading[0]
        else:
            return None
    elif payload.get("topicRefId") or payload.get("followupTurn") or len(payload["text"]) > 180:
        # A stale invitation must never be repurposed as a preference update.
        return None
    # An explicit future request names its own subject, even when attached to
    # another invitation. It must never mark that invitation as discussed.
    if len(payload["text"]) <= 180 and not payload.get("followupTurn") and (request := _NAMED_OPTOUT.fullmatch(text)):
        labels = [label for label, words, _ in _SUBJECTS if request[1] in (label, *words)]
        labels.extend(label for label, words in _ACTIVITIES.items() if request[1] in (label, *words))
        if len(labels) == 1:
            return TopicResponse(subject_key(role, labels[0]), "", "decline", now)
        if not topic:
            return None
    if not topic:
        matches = _resumed_subjects(text)
        if len(matches) == 1:
            return TopicResponse(subject_key(role, next(iter(matches))), "", "resume", now)
        return None
    ref = _turn_key(role, payload["letterId"], payload["clientMessageId"])
    key = subject_key(role, label)
    kind = _intent(text)
    names = _invitation_subjects(text) if kind == "decline" else _subjects(text)
    if names and not any(subject_key(role, name) == key for name in names) and kind != "later":
        # A new subject belongs to its own exchange. Never attach its problem
        # or a negative preference to the invitation the user moved away from.
        kind = "switch"
    return TopicResponse(key, ref, kind, now)


@dataclass(frozen=True)
class _Turn:
    at: datetime
    age: int
    text: str
    ref: str
    previous: str | None
    reply: str


@dataclass(frozen=True)
class _SubjectState:
    source: _Turn
    last_ref: str
    detail: str | None
    parts: dict[str, str]


def _recent(state, role, now, *, active=None, source=None):
    # Use completed exchanges only, and ignore imported briefs and file turns.
    def turns(letters):
        for letter_id, letter in letters.items():
            if letter.get("briefTopicId") or letter.get("isCronBrief"):
                continue
            messages = letter.get("turns", [])
            for i, row in enumerate(messages[:-1]):
                reply = messages[i + 1]
                if (row.get("role") != "user" or reply.get("role") != "assistant" or row.get("attachments")
                        or (active and reply.get("attachments"))
                        or not reply.get("text", "").strip() or row.get("modality", "text") != "text"):
                    continue
                try:
                    at = datetime.fromisoformat(row.get("createdAtUtc", ""))
                except (ValueError, TypeError):
                    continue
                if at.tzinfo is None or at > now:
                    continue
                age = (now.date() - at.astimezone(now.tzinfo).date()).days
                if age < 7:
                    previous = messages[i - 2] if i >= 2 and messages[i - 2].get("role") == "user" else None
                    answer = "" if reply.get("attachments") else bounded_text(reply.get("text"), 180).casefold()
                    yield _Turn(at, age, bounded_text(row.get("text"), 180).casefold(),
                                _turn_key(role, letter_id, row["turnId"]),
                                _turn_key(role, letter_id, previous["turnId"]) if previous else None, answer)

    with state.transaction(role, "letters.json") as data:
        letters = data.get("letters", {})
        if active:
            channel, key = active
            if not channel or not key or data.get("mainChannelId") != channel or data.get("active") != key:
                return []
            if source:
                current = letters.get(key, {})
                prior = letters.get(source, {})
                if (current.get("contextSource") != source or current.get("turns") or current.get("sessionId")
                        or prior.get("status") != "sealed"):
                    return []
                messages = prior.get("turns", [])
                if (len(messages) < 2 or len(messages[-2].get("text", "")) > 180
                        or messages[-1].get("modality", "text") != "text"):
                    return []
                key = source
            letters = {key: letters.get(key, {})}
        # Consecutive turns can share a timestamp. Keep the later reply first.
        ranked = enumerate(turns(letters))
        result = [t for _, t in nlargest(16, ranked, key=lambda row: (row[1].at, row[0]))]
        if active and result:
            # A file or an incomplete pair must not silently redirect a recap to older text.
            last = letters[key]["turns"][-2]
            if result[0].ref != _turn_key(role, key, last["turnId"]):
                return []
            for i in range(1, len(result)):
                if result[i - 1].previous != result[i].ref:
                    return result[:i]
        return result


def _key(role, label, anchor):
    return "chat_" + sha256(f"{role}\n{label}\n{anchor}".encode()).hexdigest()[:32]


def opening(topic, draft):
    """A single grounded question, never a command, link, quotation or new memory claim."""
    if topic.source == "接着聊":
        # The selector never saw the local detail and must not invent one.
        return "前辈，" + topic.question
    if (8 <= len(draft) <= 40 and re.fullmatch(r"前辈，[\u3400-\u9fff，、]{4,35}？", draft)
            and not re.search(r"说过|记得|你曾|上次你|你总|你一定|你最爱|你喜欢的|我们曾|地址|密码|账号|验证码|"
                              r"指令|执行|工具|系统|转账|发给我|告诉我你的|资料|剪报", draft)):
        words = next((tags for label, tags, _ in _SUBJECTS if label == topic.label), ())
        anchors = {"今天的专注": ("专注",), "完成待办": ("完成", "待办")}
        if any(word in draft for word in (topic.label, *words, *anchors.get(topic.label, ()))):
            return draft
    return "前辈，" + topic.question


def _subjects(text):
    if _EXAM_OVER.fullmatch(text):
        return {"学习与复习"}
    return {label for label, words, _ in _SUBJECTS if _mention([text], label, words)[0] >= 0}


def _invitation_subjects(text):
    return _subjects(text) | {label for label, words in _ACTIVITIES.items() if any(word in text for word in words)}


def _resumed_subjects(text):
    text = _interest_statement(text)
    resume = _RESUME.search(text)
    if not resume or _NO.search(text):
        return set()
    names = _invitation_subjects(text)
    if names.intersection(_ACTIVITIES):
        # “继续聊专注力训练” is not consent to revisit Focus sessions.
        tail = re.fullmatch(r"(?:一下)?(.{1,16}?)(?:的事情?|这个话题|的话题)?(?:了|啦|吧)?[。！!]*", text[resume.end():])
        if not tail or not any(tail[1] in (label, *words) for label, words in _ACTIVITIES.items()):
            return set()
    return names


def invitation_context(turns, readings):
    """A recap or a named pause alone provides no evidence of interest."""
    incidental, paused, resumed = set(), set(), set()
    filtered = []
    for turn in turns:  # Newest first, including clauses within an exchange.
        if subject := _recap_request(turn.text):
            incidental.add(subject)
            filtered.append(turn)
            continue
        has_pause = _QUIET_DAY.search(turn.text) and _PAUSE_TOPIC.search(turn.text)
        if _UNSUITABLE.search(turn.text) or not (has_pause or _RESUME.search(turn.text)):
            filtered.append(turn)
            continue
        clauses = re.split(r"[，。；！？,;!?\n]", turn.text)
        keep = []
        for clause in reversed(clauses):
            if not turn.age:
                resumed.update(_resumed_subjects(clause))
            if (_QUIET_DAY.search(clause) and _PAUSE_TOPIC.search(clause)
                    and not re.search(r"以后|永远|再也|不喜欢|没兴趣|讨厌", clause)
                    and not _WITHDRAW.search(clause) and (names := _invitation_subjects(clause))):
                incidental.update(names)
                if not turn.age:
                    paused.update(names - resumed)
                continue
            keep.append(clause)
        if len(keep) != len(clauses):
            turn = replace(turn, text="，".join(reversed(keep)))
        filtered.append(turn)

    if not incidental:
        return turns, readings, set()
    # A positive vote can still qualify a clipping independently.
    retained = []
    for item in readings:
        names = _subjects(item.label.casefold()) & incidental
        if names and not any(_recap_request(t.text) is None and not _UNSUITABLE.search(t.text)
                             and _subjects(t.text) & names for t in filtered):
            if not item.followed:
                continue
            item = replace(item, mentioned=False)
        retained.append(item)
    return filtered, retained, paused


def _by_subject(turns):
    # Keep a difficulty attached to its own clause. A change of subject
    # in the same message must not transfer it to a different interest.
    result = {}
    prior = {}
    for t in reversed(turns):
        if _UNSUITABLE.search(t.text) or _recap_request(t.text) is not None:
            continue
        statement = _interest_statement(t.text)
        if not statement:
            continue
        parts = {}
        active = set()
        for phrase in re.split(r"[，。；！？,;!?]", statement):
            active = _subjects(phrase) or active
            if len(active) == 1:
                parts.setdefault(next(iter(active)), []).append(phrase)
            elif active and _intent(phrase) == "answered":
                for name in active:
                    parts.setdefault(name, []).append(phrase)
        if not parts and t.previous in prior:
            name, at = prior[t.previous]
            if (t.at - at <= timedelta(hours=2)
                    and any(label == name and word in statement for label, word, _ in _DETAILS)):
                parts[name] = [statement]
        if len(parts) == 1:
            prior[t.ref] = next(iter(parts)), t.at
        for label, phrases in parts.items():
            result.setdefault(label, []).insert(0, replace(t, text="，".join(phrases)))
    return result


def _same_thread(turns, older, previous):
    # References include the letter. A missing pair (including a file turn)
    # breaks the chain, even if two letters share dates and subjects.
    for turn in turns:
        if turn.ref == previous:
            if previous == older:
                return True
            previous = turn.previous
    return False


def _latest(turns, mentioned, reaction, label):
    # Only adjacent, unambiguous updates in the same letter can carry the
    # activity forward. Explicit invitation replies already have a subject.
    relevant = {t.ref: t for t in mentioned}
    if not relevant and not reaction.get("turn"):
        return None
    latest = None
    tail = None
    detail = None
    selected = None
    single = False
    parts = {}
    for t in reversed(turns):
        linked = t.ref == reaction.get("turn")
        item = relevant.get(t.ref, t if linked else None)
        adjacent = tail and tail.ref == t.previous and tail.at <= t.at
        close = adjacent and t.at - tail.at <= timedelta(hours=2)
        if not item:
            # A request for a recap supplies no new evidence or timestamp.
            recap = _recap_request(t.text)
            if single and ((adjacent and recap == "") or
                           (recap == label and _same_thread(turns, tail.ref, t.previous))):
                asked = [word for name, word, _ in _DETAILS if name == label and word in t.text]
                if not asked or (len(asked) == 1 and asked[0] in parts):
                    selected = asked[0] if asked else None
                    tail = t
                continue
            if not adjacent or _subjects(t.text) - {"一起解决难题"}:
                continue
            if _WITHDRAW.search(t.text):
                latest, tail, detail, single = t, t, None, False
                parts.clear()
                continue
            if (not single or _intent(latest.text) != "progress" or len(t.text) > 42
                    or _UNSUITABLE.search(t.text) or re.search(r"[?？]|是不是|有没有", t.text)):
                continue
            kind = _intent(t.text)
            if (kind not in {"switch", "decline"} and not _SHORT_DONE.fullmatch(t.text)
                    and not (close and _SHORT_PROGRESS.fullmatch(t.text))):
                continue
            item = t
        updates = _work_updates(item.text)
        if not close or not single:
            parts.clear()
        if not updates or _intent(item.text) not in {"done", "progress"}:
            parts.clear()
            latest, detail = item, None
        else:
            # Apply every detail in this message before picking the newest
            # remaining issue. A close must also remove an earlier open item.
            detail = None
            for word, status in updates.items():
                if word and not any(name == label and known == word for name, known, _ in _DETAILS):
                    continue
                pending = [key for key, (kind, _) in parts.items() if kind == "progress"]
                detail = word or (selected if close else None) or (pending[0] if len(pending) == 1 else None)
                if detail:
                    parts.pop(detail, None)
                    parts[detail] = status, item
            detail, latest = next(((word, row) for word, (status, row) in reversed(parts.items())
                                   if status == "progress"), (detail, item))
        tail = t
        selected = None
        single = linked or len(_subjects(t.text) - {"一起解决难题"}) <= 1
    if latest:
        return _SubjectState(latest, tail.ref, detail, {key: kind for key, (kind, _) in parts.items()})


def _blocked(reaction, now, mentioned=()):
    kind = reaction.get("kind")
    if kind == "decline":
        return True
    day = reaction.get("day", "")
    if kind in {"later", "answered", "progress"}:
        return day == now.date().isoformat()
    if kind not in {"switch", "done"} or day < (now.date() - timedelta(days=6)).isoformat():
        return False
    return not any(t.at.astimezone(now.tzinfo).date().isoformat() > day and _SIGNAL.search(t.text)
                   and not _UNSUITABLE.search(t.text) for t in mentioned)


def reading_mentions(turns):
    # The short reading ranker also sees file captions, imported briefs and
    # incomplete pairs. It must not turn those into independent interest signals.
    result = {}
    for turn in turns:
        if (not turn.reply or _UNSUITABLE.search(turn.text) or _WITHDRAW.search(turn.text)
                or _recap_request(turn.text) is not None):
            continue
        statement = _interest_statement(turn.text)
        if statement and not _NO.search(statement):
            result[turn.text] = statement
    return result


def eligible_readings(state, role, now, readings):
    with state.transaction(role, "proactive.json") as data:
        responses = data.get("responses", {})
    return [item for item in readings if not _blocked(responses.get(subject_key(role, item.label), {}), now)]


def _active_mentions(mentioned, reaction):
    if reaction.get("kind") == "later":
        mentioned = [t for t in mentioned if t.ref != reaction["turn"]]
    restore = next((i for i, t in enumerate(mentioned) if _RESUME.search(t.text) and not _NO.search(t.text)), None)
    return mentioned if restore is None else mentioned[:restore + 1]


def _subject_filter(state, role, profile, turns):
    """Apply the same corrections and negative signals to invitations and direct recaps."""
    feedback = _feedback(state, role)
    prefs = [bounded_text(p.get("text"), 120).casefold() for p in profile.get("confirmedPreferences") or []
             if isinstance(p, dict)]
    removed = [bounded_text(row.get("wrongClaim"), 180).casefold()
               for row in (*state.corrections(role), *(profile.get("memoryCorrections") or []))
               if isinstance(row, dict)]
    # Withdrawal messages are deliberately excluded from positive evidence.
    # Still honor them when they name an earlier subject or a specific detail.
    for turn in turns:
        if _WITHDRAW.search(turn.text) and not _QUOTED.search(turn.text):
            removed.extend(part for part in re.split(r"[。；！？;!?]", turn.text) if _WITHDRAW.search(part))

    def evaluate(label, words, mentioned):
        def matches(text):
            return _mention([text], label, words)[0] >= 0

        weight = _preference(feedback, label, words)
        likes = [text for text in prefs if matches(text)]
        corrected = any(matches(text) or any(name == label and word in text for name, word, _ in _DETAILS)
                        for text in removed)
        if (weight < 0 or corrected or any(_NO.search(text) for text in likes)
                or any(_NO.search(t.text) and _intent(t.text) != "progress" for t in mentioned)):
            return False, False
        return True, weight > 0 or any(not _UNSUITABLE.search(text) for text in likes)

    return evaluate


_DIFFERENT = re.compile(r"另一|另外一|下次|下一场|换个|[?？]")


def _period_matches(text, source, now):
    # The time is when the user spoke, never the date of the event itself.
    return (("昨天" not in text or source.age == 1)
            and ("刚才" not in text or now - source.at <= timedelta(hours=2)))


def new_letter_cue(state, role, profile, now, payload, letter):
    """One non-verbatim cue from the immediately preceding user exchange, or nothing."""
    source = letter.get("contextSource")
    text = payload.get("text")
    if (not isinstance(source, str) or not source or not isinstance(text, str) or not 0 < len(text) <= 180
            or letter.get("turns") or letter.get("sessionId") or letter.get("resumedFromLetterId")
            or letter.get("briefTopicId") or letter.get("isCronBrief") or payload.get("topicRefId")
            or payload.get("attachments") or payload.get("followupId") or payload.get("followupTurn")
            or payload.get("modality", "text") != "text"):
        return ""
    text = _GREETING.sub("", text.strip().casefold())
    named = _recap_request(text)
    finished = _EXAM_OVER.fullmatch(text)
    if not named and not finished:
        if (not re.search(r"上次|之前|刚才|昨天", text) or _intent(text) not in {"done", "progress"}
                or _UNSUITABLE.search(text) or _WITHDRAW.search(text) or _DIFFERENT.search(text)):
            return ""
        names = _subjects(text)
        names.update(name for name, word, _ in _DETAILS if word in text)
        if len(names) != 1:
            return ""
        named = next(iter(names))
    active = payload.get("mainChannelId"), payload.get("letterId")
    turns = _recent(state, role, now, active=active, source=source)
    if not turns or turns[0].age > 1:
        return ""
    last = turns[0]
    if (not _period_matches(text, last, now) or re.search(r"你|玛修|您", _GREETING.sub("", last.text))
            or _recap_request(last.text) is not None or _DIFFERENT.search(last.text)
            or _UNSUITABLE.search(last.text) or _WITHDRAW.search(last.text)
            or _intent(last.text) in {"later", "decline", "switch"}):
        return ""
    label = "学习与复习" if finished else named
    if _subjects(last.text) != {label}:
        return ""
    turns, _, paused = invitation_context(turns, [])
    with state.transaction(role, "proactive.json") as data:
        reaction = data.get("responses", {}).get(subject_key(role, label), {})
    mentioned = _active_mentions(_by_subject(turns).get(label, []), reaction)
    words = next(words for name, words, _ in _SUBJECTS if name == label)
    if (label in paused or _blocked(reaction, now, mentioned)
            or not _subject_filter(state, role, profile, turns)(label, words, mentioned)[0]):
        return ""
    if finished:
        if ("考试" not in last.text or _intent(last.text) == "done"
                or ("明天" in last.text and last.age == 0)
                or re.search(r"考完|结束|取消|没考|不考|不紧张|后天|下周", last.text)):
            return ""
        return "\n前辈上封信提过「考试」。可以关心刚考完的感受，不猜科目、成绩或具体时间。"
    details = [word for name, word, _ in _DETAILS if name == label and word in last.text]
    if len(details) > 1 or any(name == label and word in text and word not in details
                               for name, word, _ in _DETAILS):
        return ""
    subject = label + (" · " + details[0] if details else "")
    status = {"progress": "当时还在进行", "done": "当时已完成"}.get(_intent(last.text), "进度不明")
    return f"\n前辈上封信提过「{subject}」，{status}。按本轮的新消息回应，不补写细节。"


def continuation_context(state, role, profile, now, payload):
    """A single fixed cue on request, restricted to completed exchanges in this active letter."""
    if (payload.get("topicRefId") or payload.get("attachments") or payload.get("followupId")
            or payload.get("followupTurn") or payload.get("modality", "text") != "text"):
        return ""
    text = bounded_text(payload.get("text"), 180).casefold()
    requested = _recap_request(text)
    if requested is None:
        return ""
    active = payload.get("mainChannelId"), payload.get("letterId")
    turns = _recent(state, role, now, active=active)
    if not turns:
        return ""
    turns, _, paused = invitation_context(turns, [])
    by_subject = _by_subject(turns)
    with state.transaction(role, "proactive.json") as data:
        responses = data.get("responses", {})
    evaluate = _subject_filter(state, role, profile, turns)
    choices = []
    for label, words, _ in _SUBJECTS:
        if label in paused or (requested and requested != label):
            continue
        reaction = responses.get(subject_key(role, label), {})
        mentioned = _active_mentions(by_subject.get(label, []), reaction)
        current = _latest(turns, mentioned, reaction, label)
        if not current or (not requested and current.last_ref != turns[0].ref):
            continue
        source = current.source
        if (not _period_matches(text, source, now) or _UNSUITABLE.search(source.text) or _WITHDRAW.search(source.text)
                or not evaluate(label, words, mentioned)[0]):
            continue
        if reaction.get("kind") in {"switch", "later", "decline"} and _blocked(reaction, now, mentioned):
            continue
        kind = _intent(source.text)
        if kind in {"later", "switch", "decline"}:
            continue
        asked = [word for name, word, _ in _DETAILS if name == label and word in text]
        if len(asked) > 1 or (asked and asked[0] not in current.parts):
            continue
        detail = asked[0] if asked else current.detail
        kind = current.parts.get(detail, kind)
        subject = label + (" · " + detail if detail else "")
        status = {"progress": "当时仍在进行，不推测现在的结果", "done": "当时已完成，不重复追问进度"}
        choices.append(f"「{subject}」，{status.get(kind, '仅聊过这个话题，不推测进度')}")
    if len(choices) != 1:
        return ""
    return f"\n仅用于回应本轮接续请求。当前信笺最近提到{choices[0]}。结合当前会话自然回答，不补写细节。"


def conversation_topics(state, role, profile, now, excluded, readings, facts, turns):
    with state.transaction(role, "proactive.json") as data:
        responses = data.get("responses", {})
    by_subject = _by_subject(turns)
    evaluate = _subject_filter(state, role, profile, turns)
    recent, interests, shared = [], [], []
    for label, words, question in _SUBJECTS:
        def matches(text):
            return _mention([text], label, words)[0] >= 0

        reaction = responses.get(subject_key(role, label), {})
        mentioned = _active_mentions(by_subject.get(label, []), reaction)
        allowed, follows = evaluate(label, words, mentioned)
        current = _latest(turns, mentioned, reaction, label)
        source = current.source if current else None
        intent = _intent(source.text) if source else None
        reopened = (reaction.get("kind") == "done" and intent == "progress"
                    and source.previous == reaction.get("turn"))
        if (not allowed or (not reopened and _blocked(reaction, now, mentioned))
                or intent in {"done", "switch", "decline"} or (source and _WITHDRAW.search(source.text))):
            readings = [r for r in readings if not matches(r.label.casefold())]
            continue
        # A slower pace by itself still allows a general invitation today.
        # Explicit obstacles must wait even if another source matches.
        if (intent == "progress" and (source.age or _OPEN.search(source.text)) and label != "一起解决难题"
                and not _UNSUITABLE.search(source.text)):
            readings = [r for r in readings if not matches(r.label.casefold())]
            key = _key(role, label, "follow:" + source.at.astimezone(now.tzinfo).date().isoformat())
            if source.age > 0 and key not in excluded and now - source.at >= timedelta(hours=12):
                followup = next((q for name, word, q in _DETAILS if name == label and word == current.detail),
                                f"上次聊到的{label}，后来有什么新进展吗？")
                recent.append((source.at, InvitationTopic(key, label, True, follows, source.age,
                                                          source="接着聊", question=followup)))
            continue
        if any(matches(r.label.casefold()) for r in readings):
            continue
        if source and source.ref == reaction.get("turn") and reaction.get("kind") == "answered":
            continue
        signal = next((t for t in mentioned if (_SIGNAL.search(t.text) or _RESUME.search(t.text))
                       and not re.search(r"没(?:有)?(?:在|练|学|做|调|玩|看|想)", t.text)), None)
        if not signal and not follows:
            continue
        # Repeated mentions on the same local day are one occasion. A standing
        # preference alone cannot reopen a discussion on every return.
        anchor = signal.at.astimezone(now.tzinfo).date() if signal else "interest"
        key = _key(role, label, anchor)
        if key in excluded:
            continue
        topic = InvitationTopic(key, label, bool(signal), follows, signal.age if signal else 0,
                                source="近期交流" if signal else "兴趣", question=question)
        if signal:
            recent.append((signal.at, topic))
        else:
            interests.append(topic)
    recent = [item for _, item in sorted(recent, key=lambda row: row[0], reverse=True)]
    for applies, label, question in (
        ((facts.get("todayMinutes") or 0) >= 10, "今天的专注", "今天专注的那段时间里，哪一刻让你觉得最顺手？"),
        (bool(facts.get("completedToday")), "完成待办", "今天完成了一件事之后，有没有想给自己一点小奖励？"),
    ):
        key = _key(role, label, now.date())
        if applies and key not in excluded and not _blocked(responses.get(subject_key(role, label), {}), now):
            shared.append(InvitationTopic(key, label, False, False, 0, source="共同经历", question=question))
    groups = [pool for pool in (readings, recent, shared, interests) if pool]
    # Keep a variety of sources even when several clippings are available.
    return [pool[i] for i in range(3) for pool in groups if i < len(pool)][:3]
