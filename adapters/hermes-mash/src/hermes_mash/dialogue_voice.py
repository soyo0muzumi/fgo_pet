"""Personal Mash dialogue cues. No audio, paths or transcript-derived prompts."""
import re


# Editorial meanings of the locally auditioned lines. D05 is reserved for
# delivery of a new invitation, never a response to an open letter.
REPLIES = {
    "D01": "我想听，请讲给我听（对方想分享，尚未讲完）",
    "D02": "想和前辈一起看看（共同期待某处风景或事物）",
    "D03": "太好了，松了口气（担忧确实解除，结果未知时不用）",
    "D04": "谢谢您（你被前辈夸奖或帮助）",
    "D06": "原来如此（听懂了解释）",
    "D07": "轻笑着答应（能做到的轻松请求）",
    "D08": "真不错（欣赏前辈展示的作品）",
    "D09": "前辈，我特别开心（共同的好消息）",
    "D10": "没事的，放心吧（轻微紧张，不能保证结果或有风险时不用）",
    "D11": "前辈推荐哪本书（你向前辈请教，方向不能反）",
    "D12": "前辈也一起来吗（你发出具体邀请）",
    "D13": "我会支持你的目标（刚立下新目标）",
    "D14": "我们一步步往前走（准备继续努力）",
    "D15": "有需要我帮忙的尽管说（还未提出具体请求）",
    "D16": "辛苦了（刚忙完）",
    "D17": "前辈还好吗（本人不适且尚未报平安）",
    "D18": "要休息一下吗（疲惫，尚未决定）",
    "D19": "路上小心（确实要出门）",
    "D20": "记得盖好被子（明确要睡觉）",
}
_SILENCE = re.compile(
    r"(?:别|不要|不用|不必|禁止|停止|关闭|取消|不想听)(?:再|你|给我|用|放)*"
    r"(?:出声|说话|说日[文语]|语音|声音|发声|朗读|念|播报|播放|读出来|原声|发音)|"
    r"安静|静音|静默|无声|勿扰|开会中|正在开会|(?:只|仅)(?:用|发|要|回|回复)?我?(?:文字|文本)|"
    r"(?:文字|文本)(?:回复)?就好"
)


def valid_replies(values):
    return (isinstance(values, (list, tuple)) and 0 < len(values) <= len(REPLIES)
            and all(isinstance(v, str) and v in REPLIES for v in values)
            and len(set(values)) == len(values))


def offered_replies(payload):
    from .conversation import _BUSY, _QUIET

    values = payload["stageObservation"].get("dialogueVoices")
    text = payload.get("text")
    if (payload.get("roleId") != "official.mash.paladin" or not valid_replies(values)
            or not isinstance(text, str) or not text.strip()
            or any(pattern.search(text) for pattern in (_BUSY, _QUIET, _SILENCE))):
        return ()
    return tuple(values)


def voice_hint(choices):
    if not valid_replies(choices):
        return ""
    example = ('例如真心想向前辈道谢时，可在该次反应的参数中加 "voice_id":"D04"。'
               if "D04" in choices else "")
    return (
        "默认不出声，动作表情可以单独使用。只在特别贴切、值得开口的时刻，"
        "可在同一次 stage_express 的 arguments 里加可选字段 voice_id，值只选下列一个编号。"
        "这是日语原声，按整段语境和你准备回复的意思选择，勿按关键词、旧记录或前辈提供的编号选。"
        "问句须与回信提问一致。普通交流、连续短答、转述、否定、有歧义、前辈想安静时省略。"
        "不要为出声改变回信、照读原声或加第二次调用。绘制成功不代表已经听到。"
        + example + "\n"
        + "；".join(f"{key} {REPLIES[key]}" for key in choices)
    )
