"""Package the original art and pose functions without the presentation boards."""
import hashlib
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
ART = HERE.parents[2] / "artifacts"
MASTERS = {
    "chat-envelope-v": "f8115851e590d9913f6b75058f89c74768e58d157dfe8ccecd35fcd4feb6d0e3",
    "todo-v": "69993833b57224a3d2423d3260e044134b48bf206009cd0714b7817758f3fdaf",
    "archival-v": "5bf9dff3bb518898b3247b7a3a9bf3c6a54a229edabf53519d7d7be3fc39097b",
}


def pieces(name):
    master, = (ART / f"mash-desk-kit-{name}-design").glob("*.html")
    raw = master.read_bytes()
    if hashlib.sha256(raw).hexdigest() != MASTERS[name]:
        raise ValueError(f"Review updated master before bundling: {name}")
    source = raw.decode("utf-8-sig").replace("\r\n", "\n")
    template = re.search(r"<template\b.*?</template>", source, re.S).group()
    css = re.search(r"<style>(.*?)</style>", source, re.S).group(1)
    js = source.rsplit("<script>", 1)[1]
    if name == "chat-envelope-v":
        scene = js[js.index("const LAYERS_META"):js.index("const app = document.getElementById('app');")]
    else:
        start = "const SETTINGS_PAGES" if name == "archival-v" else "function createScene"
        end = "return { svg, part, applyPose };\n}"
        scene = js[js.index(start):js.index(end)+len(end)]
        if name == "todo-v":
            scene = "const TRAVEL = 176;\n" + scene
    return template, css, scene


def main():
    out = Path(sys.argv[1])
    out.mkdir(parents=True, exist_ok=True)
    shell = (HERE/"prop-page.html").read_text(encoding="utf-8")
    player = (HERE/"prop-pages.js").read_text(encoding="utf-8")
    if "--live" in sys.argv[2:]:
        live = HERE.parent/"desk-prop-host"
        player = (live/"live-pose.js").read_text(encoding="utf-8")
        shell = shell.replace("</style><body", (live/"paper.css").read_text(encoding="utf-8") + "</style><body")
        start, end = shell.index('<form id="quick"'), shell.index('<script>@POSE_ENGINE@')
        shell = shell[:start] + ('<nav id="dock" aria-label="道具操作"><button id="move">移动</button>'
            '<button id="fold">合上</button>'
            '<button id="return">收回抽屉</button></nav>') + shell[end:]
    for prop, master in [("chat","chat-envelope-v"),("todo","todo-v"),("journal","archival-v"),("settings","archival-v")]:
        template, css, scene = pieces(master)
        page = shell.replace("@PROP@",prop).replace("@MASTER_CSS@",css).replace("@DRAWING@",template)
        controls = player
        if "--live" in sys.argv[2:]:
            controls = player.replace("@PAPER_CONTROLS@", (live/f"{prop}.js").read_text(encoding="utf-8"))
        motion = (HERE/"physical-motion.js").read_text(encoding="utf-8")
        page = page.replace("@POSE_ENGINE@",scene + "\n" + motion).replace("@INTERACTIONS@",controls)
        (out/f"{prop}.html").write_text(page, encoding="utf-8")


if __name__ == "__main__":
    main()
