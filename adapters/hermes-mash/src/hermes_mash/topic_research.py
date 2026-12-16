"""Private local selection, public fixed queries, no agent/tool loop."""
import asyncio
from contextlib import redirect_stdout
import json
from pathlib import Path
import re
import sys
from urllib.parse import urlsplit

from .hermes import worker
from .patrol_worker import public_url, web_extract, json_object
from .state import bounded_text, Fault, utcnow


# Keys are the complete set of strings accepted on the worker's stdin.
WORK = {
    "Blender stylized animation rigging manual": ("Blender 动画", ("blender", "动画", "骨骼")),
    "AI agent tool use evaluation benchmarks": ("AI Agent 工具评测", ("agent", "智能体", "模型")),
    "user centric cell free massive MIMO survey": ("无蜂窝网络", ("cell-free", "mimo", "无蜂窝", "通信")),
    "spaced retrieval practice learning evidence": ("间隔复习", ("复习", "考试", "课程")),
    "computer graphics toon shading techniques": ("卡通渲染", ("渲染", "着色", "光照")),
    "wireless networks resource allocation optimization survey": ("网络资源分配", ("优化", "资源分配")),
    "Blender inverse kinematics constraints manual": ("Blender 反向运动学", ("blender", "骨骼", "ik")),
    "character animation timing spacing principles": ("动画节奏与间距", ("动画", "动作")),
    "wireless communication spectral efficiency survey": ("通信频谱效率", ("频谱", "通信")),
    "distributed MIMO channel estimation tutorial": ("MIMO 信道估计", ("mimo", "信道")),
    "language model retrieval evaluation datasets": ("模型检索评测", ("检索", "模型")),
    "AI agent memory long term evaluation": ("Agent 长期记忆", ("agent", "记忆")),
    "learning science worked examples practice": ("例题与练习", ("考试", "课程", "复习")),
    "human computer interaction notification design studies": ("通知设计", ("交互", "通知")),
}
INTERESTS = {
    "museum medieval illuminated manuscripts": ("手抄本的装饰", ("手抄本",)),
    "seasonal flowering plants botanic gardens": ("植物与花期", ("植物",)),
    "night sky constellations mythology observatory": ("星座与神话", ("星座",)),
    "literature history of travel writing": ("旅行文学", ("旅行文学",)),
    "science of everyday tea brewing": ("茶汤里的科学", ("茶汤",)),
    "space telescope imaging technology": ("望远镜的成像", ("望远镜",)),
    "natural history museum bird migration": ("候鸟的旅程", ("候鸟",)),
    "museum manuscript pigment analysis conservation": ("手抄本的颜料与修复", ("手抄本",)),
    "botanic gardens plant pollinator relationships": ("植物与传粉者", ("植物",)),
    "planetarium seasonal constellations northern hemisphere": ("四季星座的变化", ("星座",)),
    "library travel literature illustrated maps": ("旅行文学里的地图", ("旅行文学",)),
    "tea aroma water temperature food science": ("水温与茶汤的香气", ("茶汤",)),
    "observatory adaptive optics atmospheric turbulence": ("望远镜如何应对大气扰动", ("望远镜",)),
    "ornithology migratory birds magnetic navigation": ("候鸟如何辨认方向", ("候鸟",)),
}
SEARCHES = {**WORK, **INTERESTS}


def candidates(items):
    hits, seen = {}, set()
    for item in items[:10]:
        url = item.get("url") if isinstance(item, dict) else None
        if not public_url(url) or re.search(r'[<>"\[\]()]', url):
            continue
        host = urlsplit(url).hostname.rstrip(".").removeprefix("www.")
        title = re.sub(r"[<>\[\]#*_]", "", bounded_text(item.get("title"), 96))
        if host in seen or not title:
            continue
        seen.add(host)
        hits[url] = title
        if len(hits) == 3:
            break
    return hits


def clipping(query, hits, pages):
    if not hits:
        return None
    read = {}
    for page in pages[:3]:
        if not isinstance(page, dict) or page.get("error"):
            continue
        url = page.get("url")
        body = bounded_text(page.get("content"), 1500)
        if isinstance(url, str) and url in hits and len(body) >= 80:
            read[url] = hits[url]
    label = SEARCHES[query][0]
    if len(read) >= 2:
        title = "资料对读 · " + label
        note = "我找到了几份可以对照阅读的资料。它们用了哪些不同的例子，又有哪些地方说法一致呢？"
        links = read
    else:
        title = "未核实线索 · " + label
        note = "暂时没有读到足够的独立来源，仅保留检索线索。"
        links = hits
    stamp = utcnow()
    return {"title": title, "bodyMarkdown": "\n\n".join([note, *(
        f"{text}\n{url}" for url, text in links.items())]),
        "source": {"platform": "web", "url": next(iter(links)), "capturedAtUtc": stamp}}


async def research(query):
    if query not in SEARCHES:
        raise Fault("INVALID_REQUEST")
    raw = await worker(sys.executable, "-I", "-B", "-c",
                       "import sys,runpy;sys.path.insert(0,sys.argv[1]);"
                       "runpy.run_module('hermes_mash.topic_research',run_name='__main__')",
                       str(Path(__file__).resolve().parents[1]), input_data=query.encode("ascii"),
                       capture=True, timeout=90)
    if len(raw) > 65536:
        raise Fault("INVALID_RESPONSE")
    results, pages = json.loads(raw)
    return clipping(query, candidates(results), pages), 1 + bool(results)


async def collect(query):
    if query not in SEARCHES:
        raise Fault("INVALID_REQUEST")
    from hermes_cli.env_loader import load_hermes_dotenv
    load_hermes_dotenv()
    from tools.web_tools import web_search_tool

    response = json_object(await asyncio.to_thread(web_search_tool, query, 10))
    if not response.get("success"):
        raise Fault("SEARCH_UNAVAILABLE")
    hits = candidates(response["data"]["web"])
    pages = await web_extract(list(hits)) if hits else []
    # Never forward full web pages. Only a length check is needed for the reading list.
    return ([{"url": url, "title": text} for url, text in hits.items()],
            [{"url": row["url"], "content": bounded_text(row.get("content"), 100)}
             for row in pages[:3] if isinstance(row, dict) and not row.get("error")
             and isinstance(row.get("url"), str) and row["url"] in hits])


if __name__ == "__main__":
    with redirect_stdout(sys.stderr):
        result = asyncio.run(collect(sys.stdin.buffer.read(160).decode("ascii")))
    sys.stdout.buffer.write(json.dumps(result, ensure_ascii=False).encode("utf-8"))
