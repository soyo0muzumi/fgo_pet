"""Builds the offline R4 four-prop + Chibi D10 + Light Bubble integrated prototype.

Non-production spike tool.
Usage:
  python build_desk_integration.py --output-dir <dir>
"""

from __future__ import annotations

import argparse
import base64
import json
import pathlib
import re
import sys

PIPELINE_DIR = pathlib.Path(__file__).resolve().parent
RUNTIME_DIR = PIPELINE_DIR / "runtime"
REPO_ROOT = PIPELINE_DIR.parents[2]
R4_UI_DIR = REPO_ROOT / "artifacts" / "mash-desk-kit-prop-expansion" / "ui-design"


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    return parser.parse_args()


def to_data_uri(path: pathlib.Path, mime: str) -> str:
    return f"data:{mime};base64," + base64.b64encode(path.read_bytes()).decode("ascii")


def build_assets_bundle(contract_dir: pathlib.Path) -> str:
    clip_ids = ["sit", "write", "sleep", "greeting", "run", "walk-drawer", "drag-land"]
    clips = {}
    clip_png_uris = {}
    for cid in clip_ids:
        cdir = contract_dir / cid
        doc = json.loads((cdir / "clip.json").read_text(encoding="utf-8"))
        clips[cid] = doc
        uris = {}
        for f in doc["frames"]:
            if f["sha256"] is not None:
                uris[str(f["index"])] = to_data_uri(cdir / f["file"], "image/png")
        clip_png_uris[cid] = uris

    atlas_dir = contract_dir / "face-atlas"
    face_atlas = json.loads((atlas_dir / "face-atlas.json").read_text(encoding="utf-8"))
    fg_mask_uri = to_data_uri(atlas_dir / face_atlas["fg_mask"]["file"], "image/png")
    face_patch_uris = {
        vid: to_data_uri(atlas_dir / vdef["file"], "image/png")
        for vid, vdef in face_atlas["variants"].items()
    }

    # Read-only miniature R4 props for socket-anchored Canvas drawing
    letter_svg = R4_UI_DIR / "chat-envelope-r4" / "art" / "sealed-letter.svg"
    carrier_svg = R4_UI_DIR / "chat-envelope-r4" / "art" / "verbena.svg"
    # Lightweight deep-blue archival journal SVG for pending_cue socket prop
    journal_svg_bytes = (
        '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 72">'
        '<rect x="6" y="4" width="52" height="64" rx="5" fill="#2c3554" stroke="#1b2238" stroke-width="3"/>'
        '<rect x="6" y="4" width="11" height="64" rx="3" fill="#222a44"/>'
        '<path d="M46 4h12v12l-12-12z" fill="#d9b46c"/>'
        '<path d="M46 68h12V56l-12 12z" fill="#d9b46c"/>'
        '<rect x="24" y="18" width="24" height="14" rx="2" fill="#f7eed9" stroke="#c9a55f" stroke-width="1.5"/>'
        '<path d="M29 66v10l4-3 4 3V66z" fill="#a84356"/>'
        '</svg>'
    ).encode("utf-8")

    payload = {
        "clips": clips,
        "faceAtlas": face_atlas,
        "clipPngUris": clip_png_uris,
        "fgMaskUri": fg_mask_uri,
        "facePatchUris": face_patch_uris,
        "propUris": {
            "letter": to_data_uri(letter_svg, "image/svg+xml"),
            "carrier": to_data_uri(carrier_svg, "image/svg+xml"),
            "journal": "data:image/svg+xml;base64," + base64.b64encode(journal_svg_bytes).decode("ascii"),
        },
    }
    return "window.CHIBI_ASSETS_BUNDLE = " + json.dumps(payload) + ";\n"


def build_browser_runtime() -> str:
    sm_src = (RUNTIME_DIR / "chibi-state-machine.js").read_text(encoding="utf-8")
    pl_src = (RUNTIME_DIR / "chibi-canvas-player.js").read_text(encoding="utf-8")
    sm_clean = re.sub(r"^export\s+", "", sm_src, flags=re.MULTILINE)
    pl_clean = re.sub(r"^export\s+", "", pl_src, flags=re.MULTILINE)
    return (
        "(function(global){\n'use strict';\n"
        + sm_clean
        + "\n"
        + pl_clean
        + "\nglobal.ChibiDeskStateMachine = ChibiDeskStateMachine;\n"
        + "global.ChibiCanvasPlayer = ChibiCanvasPlayer;\n"
        + "})(window);\n"
    )


INDEX_HTML = """<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'self' file:; style-src 'self' file: 'unsafe-inline'; img-src 'self' file: data:; frame-src 'self' file:; connect-src 'none'; base-uri 'none'; form-action 'none'">
<title>玛修的书桌 · D10 动作 + 表情 + R4 四件套联调原型</title>
<link rel="stylesheet" href="desk-integration.css">
<script defer src="assets-bundle.js"></script>
<script defer src="chibi-runtime.js"></script>
<script defer src="desk-integration.js"></script>
</head>
<body>
<main id="work" aria-label="模拟桌面工作区">
  <header class="bar">
    <span class="deskname"><i aria-hidden="true">✥</i> <b id="deskName">玛修的书桌</b></span>
    <nav id="switcher" aria-label="切换展开的文具"></nav>
    <div class="utility">
      <button id="btnGreeting" title="触发 P3 主动搭话轻气泡 + greeting + 12fps 口型">主动搭话</button>
      <button id="btnFocus" title="开始或暂停专注 write 陪伴循环">专注 ↗</button>
      <button id="btnFocusDone" title="模拟专注结束夸奖">完成专注</button>
      <button id="btnTodoPulse" title="模拟勾选待办后的 600ms 开心表情脉冲">待办打卡</button>
      <button id="btnDnd" aria-pressed="false" title="免打扰：抑制气泡并切入 pending_cue 抱手记">免打扰</button>
      <button id="btnSleep" title="进入小憩 sleep 循环">小憩</button>
      <button id="theme">夜间</button>
      <button id="tray" aria-expanded="false">托盘 ⋯</button>
    </div>
  </header>

  <section id="station" aria-label="桌面角色舞台">
    <div id="petStage" tabindex="0" role="button" aria-label="玛修桌面角色（可拖拽移动、拖入文件、点击唤醒待处理信笺）">
      <canvas id="petCanvas" width="512" height="512"></canvas>
    </div>
    <aside id="lightBubble" hidden role="status" aria-live="polite">
      <div class="bubble-head"><span>玛修 · 轻提示</span><button id="bubbleClose" aria-label="收起轻气泡">×</button></div>
      <p id="bubbleText"></p>
      <small>点按气泡展开私人信笺 ↗</small>
    </aside>
  </section>

  <div id="frames"></div>
  <nav id="minis" aria-label="留在桌面的文具"></nav>

  <aside id="drawer" hidden aria-label="文具匣">
    <div class="drawer-top"><b>文具匣</b><i>Stationery</i></div>
    <div id="slots"></div>
    <button id="collect">全部收回</button>
  </aside>
  <button id="ear" aria-label="展开或收起文具匣" aria-expanded="false" aria-keyshortcuts="Alt+D" title="文具匣 · Alt+D · 右键换边"><span></span></button>

  <aside id="settings" hidden aria-label="模拟托盘">
    <strong>联调演练托盘</strong>
    <button id="showDrawer">打开文具匣　Alt+D</button>
    <button id="pendingWake" hidden>打开待处理信笺</button>
    <label>待处理样信<select id="scenario"><option value="">选择演练</option><option value="ask">待交回答条</option><option value="approval">待授权操作</option><option value="daily">日常来信</option></select></label>
    <label>桌面状态<select id="pass"><option value="normal">普通</option><option value="pet">仅角色点穿</option><option value="all">完全穿透</option><option value="full">全屏静默</option></select></label>
    <button id="dock">换到右边缘</button>
    <button id="all">全部收回</button>
    <div class="samples-group">
      <small>模拟递件（拖给玛修接住或点选）</small>
      <div class="samples"></div>
    </div>
    <a href="verification.html">自动化验证报告 ↗</a>
  </aside>

  <div id="telemetry" aria-live="off"></div>
  <output id="message" role="status"></output>
</main>
</body>
</html>
"""

DESK_CSS = """
:root{color-scheme:light;--desk:#e6e0d2;--ink:#392f32;--sub:#625344;--paper:#fff8e9;--accent:#71434e;--line:#8a765b;--focus:#80500d;--wood:#542f25;--wood-mid:#73452e;--wood-high:#a47c52;--felt:#46584b;--felt-deep:#324638;--gold:#e5c986;--metal:#ad834f;--label:#f5e4bd;--plateink:#493723;--plate-rim:#856236;--serif:Georgia,"Yu Mincho",SimSun,serif;color:var(--ink);font:14px/1.5 "Microsoft YaHei UI",system-ui,sans-serif}
:root[data-theme=dark]{color-scheme:dark;--desk:#292b2c;--ink:#f5e8d5;--sub:#d4c3ad;--paper:#393333;--accent:#f1ccd4;--line:#b19b85;--focus:#f2d093;--wood:#342427;--wood-mid:#4c3332;--wood-high:#765749;--felt:#2a4440;--felt-deep:#1b302e;--gold:#e5c37c;--metal:#95774c;--label:#574338;--plateink:#faedce;--plate-rim:#c8ab78}
*{box-sizing:border-box}html,body,#work{height:100%;margin:0;overflow:hidden}
#work{isolation:isolate;position:relative;background:radial-gradient(ellipse at 32% 24%,#fff4,transparent 64%),url(../../mash-desk-kit-prop-expansion/ui-design/shared-r4/art/grain.png),var(--desk)}
[data-theme=dark] #work{background:radial-gradient(ellipse at 32% 24%,#55484852,transparent 65%),url(../../mash-desk-kit-prop-expansion/ui-design/shared-r4/art/grain.png),var(--desk)}
button,select,a{font:inherit;color:inherit}button{cursor:pointer;border:0;background:none}
button:focus-visible,a:focus-visible,select:focus-visible,#petStage:focus-visible{outline:3px solid var(--focus);outline-offset:2px}
[hidden]{display:none!important}
.bar{position:absolute;inset:0 0 auto;height:49px;padding:0 18px;display:flex;align-items:center;justify-content:space-between;gap:10px;z-index:7;background:color-mix(in srgb,var(--desk) 82%,transparent);backdrop-filter:blur(8px);border-bottom:1px solid color-mix(in srgb,var(--line) 45%,transparent)}
.deskname{white-space:nowrap;font-family:var(--serif);letter-spacing:.08em}.deskname i{color:var(--accent);font-size:18px}
.utility{display:flex;gap:6px;align-items:center;font-size:12.5px;flex-wrap:wrap}
.utility button{padding:4px 8px;border:1px solid color-mix(in srgb,var(--line) 55%,transparent);border-radius:6px;background:color-mix(in srgb,var(--paper) 75%,transparent)}
.utility button[aria-pressed=true],.utility button.active{background:var(--accent);color:#fff9f2;border-color:var(--accent)}
#switcher{display:flex;gap:5px;overflow:auto;scrollbar-width:none}#switcher button{color:var(--sub);padding:3px 7px;white-space:nowrap}#switcher [aria-current=true]{color:var(--accent);border-bottom:2px solid var(--accent)}

#station{position:absolute;inset:0;pointer-events:none;z-index:4}
#petStage{position:absolute;width:220px;height:220px;pointer-events:auto;touch-action:none;user-select:none;cursor:grab;border-radius:14px;transition:box-shadow .16s ease}
#petStage:active{cursor:grabbing}
#petStage.over{box-shadow:0 0 0 3px var(--accent),0 10px 24px #35223d33;background:color-mix(in srgb,var(--paper) 35%,transparent)}
#petCanvas{display:block;width:100%;height:100%;filter:drop-shadow(2px 6px 6px #28233336);pointer-events:none}

#lightBubble{position:absolute;max-width:250px;min-width:168px;padding:9px 12px;border-radius:12px;background:var(--paper);color:var(--ink);border:1.5px solid var(--line);box-shadow:0 8px 22px #2b242838;pointer-events:auto;cursor:pointer;z-index:5}
#lightBubble .bubble-head{display:flex;justify-content:space-between;align-items:center;font-size:11px;color:var(--accent);font-weight:600;margin-bottom:3px}
#lightBubble p{margin:0;font-size:13px;line-height:1.45}
#lightBubble small{display:block;margin-top:4px;font-size:11px;color:var(--sub)}
#bubbleClose{padding:0 4px;font-size:14px;line-height:1;color:var(--sub)}

#frames{position:absolute;inset:48px 6px 0;pointer-events:none;z-index:3}
iframe{position:absolute;height:100%;width:100%;border:0;background:transparent;pointer-events:auto}
iframe.pair{width:50%}#frames iframe{left:0}#frames iframe.second{left:50%}

#drawer{position:absolute;z-index:6;left:0;top:51.6%;transform:translateY(-50%);width:clamp(145px,15vw,218px);height:min(76vh,660px);padding:13px 13px 9px 16px;display:flex;flex-direction:column;gap:7px;color:var(--gold);border:2px solid var(--wood);border-radius:0 13px 13px 0;background:repeating-linear-gradient(3deg,transparent 0 5px,#d6a36514 6px,transparent 8px 13px),linear-gradient(90deg,var(--wood),var(--wood-mid) 10%,var(--wood) 38%,var(--wood-mid) 91%,var(--wood-high) 95%,var(--wood));box-shadow:inset 0 0 0 2px var(--wood-high),inset 0 0 0 5px #37282d66,4px 8px 16px #39262266}
.drawer-top{display:flex;align-items:baseline;justify-content:center;gap:8px;padding-block:3px;background:var(--wood-mid);border-radius:3px}.drawer-top b{font:600 clamp(18px,1.8vw,24px) var(--serif);letter-spacing:.13em}.drawer-top i{font:italic 12px Georgia}
#slots{flex:1;min-height:0;display:grid;grid-template-rows:repeat(5,1fr);gap:5px}
.slot{min-height:0;display:grid;grid-template-columns:1fr auto;align-items:center;gap:3px;text-align:left;padding:4px 7px;background:repeating-linear-gradient(90deg,transparent 0 2px,#d1b9810c 3px),linear-gradient(135deg,var(--felt-deep),var(--felt));border:1px solid var(--wood);border-bottom:4px solid var(--wood-high);box-shadow:inset 1px 4px 6px #17241f80;border-radius:3px}
.slot img{max-width:100%;width:90px;height:100%;max-height:78px;object-fit:contain;filter:drop-shadow(1px 3px 1px #1a1b1c70)}
.slot b{font:600 clamp(13px,1.15vw,17px) var(--serif);border:1px solid var(--plate-rim);background:var(--label);color:var(--plateink);padding:3px 5px;border-radius:2px;white-space:nowrap}
.slot:hover img{transform:translateX(3px)}
#collect{align-self:center;color:var(--gold);font-size:12px;background:var(--wood-mid);border-radius:3px;padding:2px 9px}

#ear{position:absolute;z-index:6;left:0;top:50%;width:23px;height:76px;padding:0;touch-action:none;background:linear-gradient(90deg,var(--wood),var(--metal) 12%,var(--gold) 25%,var(--metal) 42%,var(--wood-mid) 70%,var(--metal) 84%,var(--gold));border:1px solid var(--wood);border-left:0;border-radius:0 9px 9px 0;box-shadow:2px 1px 4px #352c3055}
#ear span{position:absolute;inset:9px 4px;border-radius:5px;border:1px solid var(--wood);background:linear-gradient(90deg,var(--wood-mid),var(--wood));box-shadow:0 1px 1px var(--gold)}
#ear span:before,#ear span:after{content:"";position:absolute;left:26%;top:4px;width:4px;height:4px;background:var(--gold);border-radius:50%}#ear span:after{top:auto;bottom:4px}
#ear.retreat{width:4px;opacity:.48;z-index:2;box-shadow:none}#ear.retreat span{display:none}
[data-side=right] #ear,[data-side=right] #drawer{left:auto;right:0;border-radius:9px 0 0 9px}
#ear.pending:after,#tray.pending:after{content:"";position:absolute;width:8px;height:8px;background:#ae4559;border:1px solid #fff2db;border-radius:50%}

#minis{position:absolute;bottom:13px;left:30px;display:flex;gap:9px;z-index:5}#minis img{height:52px;width:54px;object-fit:contain}#minis button{display:grid;font-size:11px;background:var(--desk);border-radius:4px}
#settings{position:absolute;right:12px;top:52px;z-index:9;display:grid;gap:6px;padding:16px;background:var(--paper);color:var(--ink);box-shadow:0 5px 22px #2b242855;border:1px solid var(--line);max-height:calc(100% - 58px);overflow:auto;border-radius:8px}
#settings label{display:flex;gap:9px;justify-content:space-between;align-items:center}#settings button,#settings a{border:1px solid var(--line);padding:4px 8px;text-align:left;color:var(--ink);text-decoration:none;border-radius:4px}#settings a{text-align:center}#settings select{max-width:134px;background:var(--paper);border:1px solid var(--line)}
.samples-group{display:grid;gap:6px;padding-top:6px;border-top:1px dashed var(--line)}.samples-group small{font-size:11px;color:var(--sub)}.samples{display:grid;grid-template-columns:repeat(3,1fr);gap:6px}#settings .samples button{display:grid;justify-items:center;gap:4px;padding:6px 4px;font-size:12px;color:var(--ink);border:1px solid var(--line);border-radius:3px;background:var(--paper);text-align:center}.samples img{width:32px;height:32px;object-fit:contain}

#telemetry{position:absolute;right:14px;bottom:12px;z-index:7;padding:5px 10px;border-radius:8px;font:12px/1.35 ui-monospace,Consolas,monospace;background:color-mix(in srgb,var(--paper) 88%,transparent);border:1px solid var(--line);color:var(--ink);pointer-events:none}
#message{position:absolute;top:56px;left:50%;transform:translateX(-50%);background:var(--paper);z-index:8;color:var(--ink);pointer-events:none;border-radius:6px}#message:not(:empty){padding:5px 12px;border:1px solid var(--line)}
"""

DESK_JS = """
'use strict';
const $ = s => document.querySelector(s);
const work = $('#work'), ear = $('#ear'), drawer = $('#drawer');
const petStage = $('#petStage'), petCanvas = $('#petCanvas');
const lightBubble = $('#lightBubble'), bubbleText = $('#bubbleText'), telemetryEl = $('#telemetry');

const R4_DRAWER_BASE = '../../mash-desk-kit-prop-expansion/ui-design/desk-drawer-r4/';
const R4_JOURNAL_SRC = '../../mash-desk-kit-prop-expansion/ui-design/journal-book-r4/index.html';
const R4_SETTINGS_BASE = '../../mash-desk-kit-prop-expansion/ui-design/settings-folio-r4/';
const R4_CHAT_BASE = '../../mash-desk-kit-prop-expansion/ui-design/chat-envelope-r4/';

const props = {
  todo: ['待办', '待办夹本'],
  chat: ['信笺', '私人信笺'],
  journal: ['手记', '角色手记'],
  settings: ['设置', '活页档案夹'],
  focus: ['专注 ↗', '机械专注计时器'],
};
const opened = new Set(), minis = new Set(), frames = new Map();
let active = null, role = 'mash', settingsGeneration = 0, dockSide = 'left', earY = 0.48;
let pass = 'normal', drawerOpen = false, collectQueue = null, collecting = null, pinTarget = null, ticket = null;
let msgTimer = null, edgeDrag = null, suppressEarClick = false;
let sm = null, player = null, lastSnapshot = null;

function message(s) {
  clearTimeout(msgTimer);
  $('#message').textContent = s;
  msgTimer = setTimeout(() => { $('#message').textContent = ''; }, 2800);
}

function post(k, action, extra = {}) {
  const f = frames.get(k);
  if (!f) return;
  const msg = { r4: 'desk', action, ...extra };
  if (f.ready) f.el.contentWindow.postMessage(msg, '*');
  else f.queue.push(msg);
}

function makePropFrame(k) {
  if (frames.has(k)) return;
  const el = document.createElement('iframe');
  el.dataset.prop = k;
  el.title = props[k][1];
  el.hidden = true;
  el.src = k === 'journal' ? R4_JOURNAL_SRC : R4_DRAWER_BASE + k + '.html';
  frames.set(k, { el, ready: false, queue: [], status: null, visible: false });
  $('#frames').append(el);
}

function setTheme(t) {
  document.documentElement.dataset.theme = t;
  $('#theme').textContent = t === 'dark' ? '日间' : '夜间';
  for (const k of frames.keys()) post(k, 'theme', { theme: t });
}

function slotImageSrc(k) {
  if (k === 'settings') return R4_DRAWER_BASE + '../../preview/layers/left-settings.png';
  return R4_SETTINGS_BASE + 'art/' + k + '-mini.webp';
}

function buildThumb(k, label) {
  const b = document.createElement('button');
  const img = new Image();
  img.alt = '';
  img.src = slotImageSrc(k);
  b.dataset.key = k;
  const title = document.createElement('b');
  title.textContent = label;
  b.append(img, title);
  return b;
}

for (const [k, [label, title]] of Object.entries(props)) {
  const b = buildThumb(k, label);
  b.className = 'slot';
  b.title = title;
  b.draggable = k !== 'focus';
  b.onclick = () => openProp(k);
  b.ondragstart = e => e.dataTransfer.setData('application/x-desk-slot', k);
  $('#slots').append(b);
}

for (const [kind, text, art] of [['image', '图版', 'verbena.svg'], ['file', '清单', 'card-file.svg'], ['window', '窗口', 'window-ticket.svg']]) {
  const b = document.createElement('button');
  const img = new Image();
  img.src = R4_CHAT_BASE + 'art/' + art;
  img.alt = '';
  b.append(img, document.createTextNode(text));
  b.draggable = true;
  b.dataset.kind = kind;
  b.ondragstart = e => e.dataTransfer.setData('application/x-desk-sample', kind);
  b.onclick = () => deliverSample(kind);
  $('.samples').append(b);
}

function getExpandedDrawerRect() {
  const w = Math.max(145, Math.min(218, innerWidth * 0.15));
  const h = Math.min(innerHeight * 0.76, 660);
  const top = innerHeight * 0.516 - h / 2;
  if (dockSide === 'left') return { left: 0, right: w, top, bottom: top + h };
  return { left: innerWidth - w, right: innerWidth, top, bottom: top + h };
}

function layoutEar() {
  const quiet = pass === 'all' || pass === 'full';
  ear.hidden = quiet;
  drawer.hidden = !drawerOpen || quiet;
  ear.setAttribute('aria-expanded', String(!drawer.hidden));
  work.dataset.side = dockSide;
  const room = Math.max(1, innerHeight - 49 - 76);
  ear.style.top = (49 + Math.max(0, Math.min(1, earY)) * room) + 'px';
  const e = ear.getBoundingClientRect();
  const right = dockSide === 'right';
  const nearby = [...frames.values()].some(f => {
    if (!f.visible) return false;
    const o = f.el.getBoundingClientRect(), b = f.status?.box;
    if (!b) return false;
    return o.top + b.top < e.bottom + 10 && o.top + b.bottom > e.top - 10 && (right ? o.left + b.right > innerWidth - 85 : o.left + b.left < 85);
  });
  ear.classList.toggle('retreat', nearby && drawer.hidden);
  $('#dock').textContent = '换到' + (right ? '左' : '右') + '边缘';
}

function drawDesk() {
  const quiet = pass === 'all' || pass === 'full';
  const keys = [...opened];
  const pair = keys.length === 2 && innerWidth >= 1320 && innerHeight >= 640;
  $('#switcher').replaceChildren();
  keys.forEach(k => {
    const b = document.createElement('button');
    b.textContent = props[k][0];
    b.setAttribute('aria-current', String(k === active));
    b.onclick = () => { active = k; drawDesk(); };
    $('#switcher').append(b);
  });
  for (const [k, f] of frames) {
    const visible = opened.has(k) && !quiet && (pair || k === active);
    if (f.visible && !visible) post(k, 'conceal');
    f.visible = visible;
    f.el.hidden = !visible;
    f.el.classList.toggle('pair', pair);
    f.el.classList.toggle('second', pair && keys[1] === k);
    f.el.style.zIndex = k === active ? '2' : '1';
  }
  $('#minis').hidden = quiet;
  $('#minis').replaceChildren();
  for (const k of minis) {
    const b = buildThumb(k, props[k][0]);
    b.draggable = true;
    b.onclick = () => openProp(k);
    b.oncontextmenu = e => { e.preventDefault(); minis.delete(k); drawDesk(); };
    b.ondragstart = e => e.dataTransfer.setData('application/x-desk-mini', k);
    $('#minis').append(b);
  }
  const chatVisible = !!frames.get('chat')?.visible;
  const holding = !!ticket && !chatVisible;
  $('#pendingWake').hidden = !holding;
  ear.classList.toggle('pending', holding && (quiet || pass === 'pet'));
  $('#tray').classList.toggle('pending', holding && (quiet || pass === 'pet'));
  petStage.hidden = quiet;
  petStage.style.pointerEvents = pass === 'pet' ? 'none' : 'auto';
  layoutEar();
  sm?.setContext(performance.now(), {
    pendingTicket: ticket,
    chatVisible,
    quiet,
  });
}

function setDrawerWithMotion(show) {
  $('#settings').hidden = true;
  $('#tray').setAttribute('aria-expanded', 'false');
  if (show === drawerOpen) return;
  if (show && sm) {
    sm.requestDrawerAction(performance.now(), {
      drawerRect: getExpandedDrawerRect(),
      side: dockSide,
      isOpening: true,
    });
  } else {
    drawerOpen = show;
    drawDesk();
  }
}

function openProp(k) {
  if (k === 'focus') {
    toggleFocusDemo();
    return;
  }
  if (!Object.hasOwn(props, k)) return;
  if (pass === 'all' || pass === 'full') $('#pass').value = pass = 'normal';
  makePropFrame(k);
  if (k === 'settings' && !opened.has(k)) settingsGeneration++;
  const was = opened.has(k);
  opened.add(k);
  minis.delete(k);
  active = k;
  drawerOpen = false;
  $('#settings').hidden = true;
  drawDesk();
  if (!was) {
    post(k, 'open');
    if (k === 'chat' && role !== 'mash') post(k, 'tryRole', { role });
    if (k === 'journal') post(k, 'role', { role });
    if (k === 'settings') post(k, 'syncRole', { role });
    post(k, 'theme', { theme: document.documentElement.dataset.theme });
  }
}

function closeProp(k) {
  if (!opened.has(k)) return;
  active = k;
  drawDesk();
  post(k, 'close');
}

function closedProp(k) {
  if (!opened.delete(k)) return;
  if (pinTarget === k) { minis.add(k); pinTarget = null; } else minis.delete(k);
  if (k === 'settings') post('journal', 'sourceClosed', { source: settingsGeneration });
  if (active === k) active = [...opened].at(-1) || null;
  drawDesk();
  if (collecting === k) nextClose();
}

function nextClose() {
  collecting = collectQueue?.shift();
  if (!collecting) { collectQueue = null; return; }
  closeProp(collecting);
}

function collectAll() {
  $('#settings').hidden = true;
  pinTarget = null;
  minis.clear();
  collectQueue = [...opened].reverse();
  if (active) collectQueue = [active, ...collectQueue.filter(k => k !== active)];
  drawDesk();
  nextClose();
}

function wakePending() {
  if (!ticket) return;
  const old = { ...ticket };
  openProp('chat');
  post('chat', 'wakePending', { ticket: old });
}

function deliverSample(kind, file) {
  if (!file && !['window', 'image', 'file'].includes(kind)) return;
  sm?.dropOnPet(performance.now(), { kind, fileName: file?.name ?? null });
  openProp('chat');
  post('chat', 'deliver', file ? { file } : { kind });
}

function toggleFocusDemo() {
  if (!sm) return;
  const next = !sm.context.focusRunning;
  sm.setFocusRunning(performance.now(), next);
  $('#btnFocus').classList.toggle('active', next);
  message(next ? '专注计时已启动：玛修进入 write 陪伴书写循环' : '专注计时已暂停：退出 write 回到 sit');
}

addEventListener('message', e => {
  const m = e.data, f = frames.get(m?.r4);
  if (!f || e.source !== f.el.contentWindow) return;
  const k = m.r4;
  if (m.event === 'ready') { f.ready = true; f.queue.splice(0).forEach(msg => f.el.contentWindow.postMessage(msg, '*')); return; }
  if (m.event === 'status') {
    f.status = m;
    f.el.style.clipPath = m.clip ? 'inset(' + m.clip.map(v => v + 'px').join(' ') + ')' : '';
    if (k === 'chat') { ticket = m.pending; drawDesk(); } else layoutEar();
    return;
  }
  if (m.event === 'closed') { closedProp(k); return; }
  if (m.event === 'active' && opened.has(k) && active !== k) { active = k; drawDesk(); return; }
  if (m.event === 'keptOpen') { if (collecting === k) { collecting = null; collectQueue = null; } if (pinTarget === k) pinTarget = null; }
  if (m.event === 'leave' && opened.has(k)) { pinTarget = k; closeProp(k); }
  if (m.event === 'route' && opened.has(k) && ['settings', 'chat'].includes(k)) {
    openProp('journal');
    post('journal', 'route', { chapter: m.chapter, pending: !!m.pending, source: k === 'settings' ? settingsGeneration : null, role: k === 'chat' ? m.role : role });
  }
  if (m.event === 'return' && m.source === settingsGeneration && opened.has('settings')) { active = 'settings'; drawDesk(); }
  if (m.event === 'theme') setTheme(m.theme === 'dark' ? 'dark' : 'light');
  if (m.event === 'drawer') setDrawerWithMotion(!drawerOpen);
  if (m.event === 'dragEnd' && opened.has(k)) {
    const r = f.el.getBoundingClientRect();
    const x = r.left + m.x;
    const near = dockSide === 'left' ? x < 46 : x > innerWidth - 46;
    if (near) closeProp(k);
  }
});

// Top bar & tray wiring
$('#theme').onclick = () => setTheme(document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark');
$('#tray').onclick = () => { const open = $('#settings').hidden; $('#settings').hidden = !open; $('#tray').setAttribute('aria-expanded', String(open)); };
$('#dock').onclick = () => { dockSide = dockSide === 'left' ? 'right' : 'left'; drawDesk(); };
$('#all').onclick = $('#collect').onclick = collectAll;
$('#showDrawer').onclick = () => { if (['all', 'full'].includes(pass)) $('#pass').value = pass = 'normal'; setDrawerWithMotion(true); };
$('#scenario').onchange = e => { const scene = e.target.value; if (!scene) return; openProp('chat'); post('chat', 'scene', { scene }); e.target.value = ''; };
$('#pass').onchange = e => { pass = e.target.value; drawDesk(); };
$('#pendingWake').onclick = wakePending;

$('#btnGreeting').onclick = () => sm?.triggerProactiveGreeting(performance.now(), { text: '前辈，午后的工作进展顺利吗？有需要我递给你的文具可以随时叫我哦。', topic: 'daily', emotion: 'happy' });
$('#btnFocus').onclick = toggleFocusDemo;
$('#btnFocusDone').onclick = () => {
  $('#btnFocus').classList.remove('active');
  sm?.completeFocus(performance.now());
};
$('#btnTodoPulse').onclick = () => {
  sm?.notifyTodoCompleted(performance.now());
  message('待办打卡：叠层触发 600ms happy 表情脉冲（不重置 sit 身体循环）');
};
$('#btnDnd').onclick = () => {
  if (!sm) return;
  const next = !sm.context.dnd;
  $('#btnDnd').setAttribute('aria-pressed', String(next));
  sm.setContext(performance.now(), { dnd: next, sleeping: false });
  message(next ? '已开启免打扰：抑制轻气泡，挂起为 pending_cue（抱手记）' : '已关闭免打扰');
};
$('#btnSleep').onclick = () => sm?.enterSleep(performance.now());

// Ear drag & click
ear.oncontextmenu = drawer.oncontextmenu = e => { e.preventDefault(); dockSide = dockSide === 'left' ? 'right' : 'left'; drawDesk(); };
ear.onpointerdown = e => { if (e.button !== 0) return; edgeDrag = { x: e.clientX, y: e.clientY, old: earY }; ear.setPointerCapture(e.pointerId); };
ear.onpointermove = e => {
  if (!edgeDrag) return;
  const dy = e.clientY - edgeDrag.y, dx = e.clientX - edgeDrag.x;
  if (Math.abs(dy) > 5 && Math.abs(dy) > Math.abs(dx)) {
    earY = Math.max(0, Math.min(1, edgeDrag.old + dy / Math.max(1, innerHeight - 125)));
    layoutEar();
  }
};
ear.onpointerup = e => {
  if (!edgeDrag) return;
  const dx = e.clientX - edgeDrag.x, dy = e.clientY - edgeDrag.y;
  suppressEarClick = Math.hypot(dx, dy) > 5;
  if ((dockSide === 'left' ? dx : -dx) > 20 && Math.abs(dx) > Math.abs(dy)) setDrawerWithMotion(true);
  edgeDrag = null;
  setTimeout(() => { suppressEarClick = false; }, 0);
};
ear.onpointercancel = () => { edgeDrag = null; };
ear.onclick = () => { if (!suppressEarClick) setDrawerWithMotion(!drawerOpen); };

// Pet Stage P0 pointer drag + click + HTML5 drop
let ptrDrag = null, suppressPetClick = false;
petStage.onpointerdown = e => {
  if (e.button !== 0 || !sm) return;
  ptrDrag = { id: e.pointerId, startX: e.clientX, startY: e.clientY, started: false };
  petStage.setPointerCapture(e.pointerId);
};
petStage.onpointermove = e => {
  if (!ptrDrag || !sm) return;
  const dist = Math.hypot(e.clientX - ptrDrag.startX, e.clientY - ptrDrag.startY);
  if (!ptrDrag.started && dist > 6) {
    ptrDrag.started = true;
    sm.beginDrag(performance.now(), { x: ptrDrag.startX, y: ptrDrag.startY });
  }
  if (ptrDrag.started) {
    sm.moveDrag(performance.now(), { x: e.clientX, y: e.clientY });
  }
};
petStage.onpointerup = e => {
  if (!ptrDrag || !sm) return;
  const wasDrag = ptrDrag.started;
  ptrDrag = null;
  if (wasDrag) {
    suppressPetClick = true;
    setTimeout(() => { suppressPetClick = false; }, 0);
    sm.endDrag(performance.now());
  }
};
petStage.onpointercancel = () => {
  if (ptrDrag?.started) sm?.endDrag(performance.now());
  ptrDrag = null;
};
petStage.onclick = () => {
  if (suppressPetClick || !sm) return;
  sm.clickPet(performance.now());
};
petStage.onkeydown = e => {
  if ((e.key === 'Enter' || e.key === ' ') && sm) {
    e.preventDefault();
    sm.clickPet(performance.now());
  }
};

petStage.ondragover = e => {
  e.preventDefault();
  petStage.classList.add('over');
  sm?.dragOverPet(performance.now());
};
petStage.ondragleave = () => {
  petStage.classList.remove('over');
  sm?.dragLeavePet(performance.now());
};
petStage.ondrop = e => {
  e.preventDefault();
  petStage.classList.remove('over');
  const file = e.dataTransfer?.files?.[0];
  const sampleKind = e.dataTransfer?.getData('application/x-desk-sample');
  deliverSample(sampleKind || 'image', file);
};

// Light bubble hover & click
lightBubble.onpointerenter = () => sm?.hoverBubble(performance.now(), true);
lightBubble.onpointerleave = () => sm?.hoverBubble(performance.now(), false);
lightBubble.onclick = e => {
  if (e.target === $('#bubbleClose')) { sm?.hideBubble(performance.now()); return; }
  sm?.clickBubble(performance.now());
};

// Keyboard shortcuts
addEventListener('keydown', e => {
  if (e.isComposing) return;
  if (e.altKey && e.code === 'KeyD') { e.preventDefault(); setDrawerWithMotion(!drawerOpen); }
  if (e.key === 'Escape') {
    if (!$('#settings').hidden) $('#settings').hidden = true;
    else if (drawerOpen) setDrawerWithMotion(false);
    else if (active) closeProp(active);
  }
});

// Load bundled images & start 60Hz state tick / 12fps canvas render
function loadImg(src) {
  return new Promise((res, rej) => { const i = new Image(); i.onload = () => res(i); i.onerror = rej; i.src = src; });
}

async function boot() {
  const B = window.CHIBI_ASSETS_BUNDLE;
  const images = { clips: {}, facePatches: {}, props: {}, fgMask: null };
  const loads = [
    loadImg(B.fgMaskUri).then(i => { images.fgMask = i; }),
    ...Object.entries(B.facePatchUris).map(([k, u]) => loadImg(u).then(i => { images.facePatches[k] = i; })),
    ...Object.entries(B.propUris).map(([k, u]) => loadImg(u).then(i => { images.props[k] = i; })),
  ];
  for (const [cid, map] of Object.entries(B.clipPngUris)) {
    images.clips[cid] = {};
    for (const [idx, u] of Object.entries(map)) {
      loads.push(loadImg(u).then(i => { images.clips[cid][Number(idx)] = i; }));
    }
  }
  await Promise.all(loads);

  const assets = { clips: B.clips, faceAtlas: B.faceAtlas, images };
  player = new window.ChibiCanvasPlayer(petCanvas, assets);
  sm = new window.ChibiDeskStateMachine({
    clipsMeta: B.clips,
    visemeSequence: B.faceAtlas.viseme_sequence_12fps,
    viewport: { width: innerWidth, height: innerHeight },
    initialPos: { x: Math.round(innerWidth * 0.56), y: Math.round(innerHeight * 0.54) },
    onEvent: ev => {
      if (ev.type === 'drawer_contact') {
        drawerOpen = ev.isOpening;
        drawDesk();
      } else if (ev.type === 'wake_pending_letter') {
        wakePending();
      } else if (ev.type === 'bubble_clicked') {
        openProp('chat');
      }
    },
  });

  window.__chibiDebug = {
    get sm() { return sm; },
    get snapshot() { return lastSnapshot; },
    openProp,
    closeProp,
    getExpandedDrawerRect,
  };

  addEventListener('resize', () => {
    sm.setViewport(innerWidth, innerHeight);
    drawDesk();
  });

  setTheme('light');
  drawDesk();

  function syncUi(snap, now) {
    lastSnapshot = snap;
    petStage.style.left = Math.round(snap.petPos.x - sm.petSizeDip / 2) + 'px';
    petStage.style.top = Math.round(snap.petPos.y - sm.petSizeDip / 2) + 'px';

    lightBubble.hidden = !snap.bubble.visible;
    if (snap.bubble.visible) {
      bubbleText.textContent = snap.bubble.text;
      const bw = Math.min(250, lightBubble.offsetWidth || 220);
      const bh = lightBubble.offsetHeight || 72;
      let bx = Math.round(snap.petPos.x + 76);
      if (bx + bw > innerWidth - 16) bx = Math.round(snap.petPos.x - 76 - bw);
      const by = Math.max(58, Math.round(snap.petPos.y - 110 - bh * 0.45));
      lightBubble.style.left = bx + 'px';
      lightBubble.style.top = by + 'px';
    }

    telemetryEl.textContent =
      `[${snap.priority}] ${snap.clip}.${snap.segment} F${snap.frameIndex} | face=${snap.faceVariant} | bubble=${snap.bubble.visible ? 'on' : 'off'}`;
    player.render(snap, now);
  }

  let lastDraw = 0;
  function raf(now) {
    const snap = sm.tick(now);
    if (now - lastDraw >= 1000 / 12 - 2 || snap.clip !== lastSnapshot?.clip || snap.segment !== lastSnapshot?.segment || snap.bubble.visible !== lastSnapshot?.bubble?.visible) {
      lastDraw = now;
      syncUi(snap, now);
    } else {
      petStage.style.left = Math.round(snap.petPos.x - sm.petSizeDip / 2) + 'px';
      petStage.style.top = Math.round(snap.petPos.y - sm.petSizeDip / 2) + 'px';
    }
    requestAnimationFrame(raf);
  }
  syncUi(sm.tick(performance.now()), performance.now());
  requestAnimationFrame(raf);
}

boot();
"""


def main() -> None:
    args = parse_args()
    contract_dir = pathlib.Path(args.output_dir)
    out_dir = contract_dir / "desk-integration"
    out_dir.mkdir(parents=True, exist_ok=True)

    (out_dir / "assets-bundle.js").write_text(build_assets_bundle(contract_dir), encoding="utf-8")
    (out_dir / "chibi-runtime.js").write_text(build_browser_runtime(), encoding="utf-8")
    (out_dir / "index.html").write_text(INDEX_HTML, encoding="utf-8")
    (out_dir / "desk-integration.css").write_text(DESK_CSS, encoding="utf-8")
    (out_dir / "desk-integration.js").write_text(DESK_JS, encoding="utf-8")
    print(f"BUILT_DESK_INTEGRATION {out_dir}")


if __name__ == "__main__":
    main()
