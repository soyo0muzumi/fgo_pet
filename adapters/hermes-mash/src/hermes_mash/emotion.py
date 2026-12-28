"""A short, local conversational stance for the current personal letter only."""
from dataclasses import dataclass, replace
from datetime import datetime, timedelta
import re

from .conversation import (_BUSY, _NOT_QUIET, _PAUSE_TOPIC, _QUIET, _SWITCH, _UNSUITABLE, _WITHDRAW,
                           _recap_request, _subjects)
from .state import bounded_text


# Only unambiguous chat cues can start a thread. These are suggestions for
# Mash's tone, never claims about a person's feelings or what was displayed.
_TONES = {
    "care": ("关心", "认真听，跟着前辈的节奏，不反复安慰或追问。", "serious"),
    "hope": ("期待", "陪前辈一起盼着，别催结果，也不要提前庆祝。", "happy"),
    "light": ("轻松", "顺着这点愉快自然接话，不必每句都笑或夸奖。", "happy"),
}
_SIGNAL = re.compile(
    r"(?P<care>担心|紧张|难过|难受|沮丧|焦虑|不安(?![全排装])|慌张|有点慌|好累|很累|有点累|心情不好|不开心|不高兴|失落|很烦|受挫)"
    r"|(?P<hope>期待|等不及|好想快点|盼着|迫不及待)"
    r"|(?P<light>开心|高兴|真有趣|太好笑|好好笑|笑死我了|好玩极了|很轻松|真轻松|好轻松|放松一下)")
_STOP = re.compile(
    r"不想说|算了|先不聊|改天再|晚点再|到这里|说点别的|换个事|另外(?!一半)|对了[，,]|晚安|"
    r"别再|别动|别催|不用做动作|保持安静|撤回|忘掉|别提|玩笑|比如|举例|台词|歌词|假如|如果|要是|"
    r"(?<!吉)[他她]|[?？'‘’《》]|是不是|会不会|怎么办|什么|如何|(?:吗|了没(?:有)?)[。！!]*$|帮我|请你|生成|写一|发给我|翻译|"
    r"妈妈|爸爸|家人|大家|室友|老师|同伴|别人|祝你|希望你|让你|让人|你觉得|你会|[a-z0-9]\.[a-z]|"
    r"挥(?:挥|个|一下)?手|点(?:点|个|一下)?头|做个动作|表情|笑一个|笑一下|摸头|戳脸")
# With no explicit first person, only accept a standalone reaction. Never
# infer a feeling from a name, a noun phrase or an arbitrary substring.
_PERSONAL = re.compile(r"(?:今天|这会儿|这次|刚刚|刚才|现在|最近|明天|也|心里|感觉|觉得|其实|反而|可也|还是|终于|"
                       r"真的|真|确实|特别|有一点|有点|有些|挺|很|好|太|好像|非常|比较|一直|更|还|有点儿){0,6}")
_NEGATED = re.compile(r"(?:不|没|(?<!特)别|并非|无需|未).{0,5}$")
_SETTLED = re.compile(r"(?:解决|搞定|完成|修好|结束|弄好|通过|没问题|没事|放心|好多|终于好|总算好|松了一?口气)[了啦]|"
                      r"(?:不再?|不怎么|不用再?|没(?:有)?那么)(?:担心|紧张|难过|焦虑|慌)了|松了一?口气")
_PENDING = re.compile(r"(?:还?没(?:有)?|未)(?:完全|彻底)?(?:解决|搞定|完成|修好|结束|弄好|通过|准备好|好|缓过来)|"
                      r"解决了一半|只解决了|还是不行|仍然不行")
_RESULT_PREFIX = re.compile(r"(?:我|这件事|那件事|这个|那个|问题|上次|刚才|刚刚|现在|终于|总算|都|已经|"
                            r"也|完全|彻底|全都|可以|结果|另外一半|还是|这次|目前|暂时){0,7}")
_BRIEF = re.compile(r"嗯+|哦+|对[呀啊的]?|是[呀啊的]|好[的呀吧]?|知道了|谢谢你?")
_COMMON = re.compile(r"(?:就?是|还是|就)?(?:那件事|这件事|那个|这样)|确实|我也是|跟刚才一样")
_FOLLOW = {
    "care": re.compile(r"(?:我)?(?:还|还是|刚|又|想|再)?(?:再)?(?:试试(?:看)?|试了一[遍次下]|继续试试|"
                       r"(?:有点|不太)?(?:卡[着住]?|难|不顺|不行|不太顺))"),
    "hope": re.compile(r"(?:我)?(?:还|也|快|就)?(?:在等(?:消息|结果|回复)?|快到[了啦]|没到|快了|"
                       r"差(?:最后)?一点|差不多了|希望如此|快开始了)"),
    "light": re.compile(r"哈{2,}|嘿嘿+|想想都好笑|想到就想笑|太逗了|是这样|太有意思了"),
}


def _signal(text, subject):
    """Prefer the latest clear update. Partial progress never closes a concern."""
    signal = None
    for clause in re.split(r"[，,。！!；;]|但(?:是)?|不过", text):
        pending = _PENDING.search(clause)
        result = pending or _SETTLED.search(clause)
        if result:
            prefix = clause[:result.start()]
            if (_RESULT_PREFIX.fullmatch(prefix) or (subject and subject in _subjects(prefix)
                    and not _SIGNAL.search(prefix) and not re.search(r"不是|并非|还没|以为|并未|没(?:有)?说", prefix))):
                signal = "pending" if pending else "settled"
                clause = clause[result.end():]
        for match in _SIGNAL.finditer(clause):
            before, after = clause[:match.start()], clause[match.end():]
            if (_NEGATED.search(before) or re.match(r"感|程度|的(?:人|剧情|场面)|(?:这|那)?一?关|\.", after)
                    or not _PERSONAL.fullmatch(before.rpartition("我")[2])):
                continue
            signal = match.lastgroup
    return signal


def _follows(parts, kind):
    return all(_BRIEF.fullmatch(x) or _COMMON.fullmatch(x) or _FOLLOW[kind].fullmatch(x.rstrip("呀呢啊"))
               for x in parts)


@dataclass(frozen=True)
class Tone:
    kind: str
    started: datetime
    depth: int = 0
    subject: str = ""
    brief: bool = False

    @property
    def can_continue(self):
        return self.kind in _TONES and self.depth < 2

    @property
    def note(self):
        if self.kind == "quiet":
            return "前辈希望安静，简短回信即可，不做桌面反应，也不延续之前的话题。"
        if self.kind == "settled":
            return "如果事情已告一段落，自然回应后恢复平静，不再追问先前的事。"
        label, guidance, _ = _TONES[self.kind]
        return ("延续" if self.depth else "可以带一点") + label + "。" + guidance

    @property
    def face(self):
        if self.can_continue and not self.brief:
            return _TONES[self.kind][2]


def response_tone(text, previous, now):
    """Advance from the original cue, never extending its lifetime on a short answer."""
    if not isinstance(text, str) or not 0 < len(text) <= 180:
        return None
    text = bounded_text(text, 180).casefold()
    if _UNSUITABLE.search(text) or _recap_request(text) is not None:
        return None
    if (_QUIET.search(text) and not _NOT_QUIET.search(text)) or _BUSY.search(text):
        return Tone("quiet", now) if previous else None
    if any(pattern.search(text) for pattern in (_WITHDRAW, _PAUSE_TOPIC, _SWITCH, _STOP)):
        return None
    names = _subjects(text) - {"一起解决难题"}
    if len(names) > 1:
        return None
    subject = next(iter(names), "")
    if previous and (previous.started.date() != now.date()
                     or not timedelta() <= now - previous.started < timedelta(minutes=15)
                     or (subject and subject != previous.subject)):
        previous = None

    signal = _signal(text, subject)
    if signal == "settled":
        return Tone(signal, now) if previous else None
    if signal == "pending":
        if not previous or previous.kind != "care":
            return None
        signal = "care"
    if signal and (not previous or previous.kind != signal):
        return Tone(signal, now, subject=subject)
    if previous and previous.can_continue:
        parts = [x.strip() for x in re.split(r"[，,。！!…]", text) if x.strip()]
        if signal or (parts and len(text) <= 40 and _follows(parts, previous.kind)):
            brief = all(_BRIEF.fullmatch(x) for x in parts)
            return replace(previous, depth=previous.depth + 1, brief=brief)
    return None
