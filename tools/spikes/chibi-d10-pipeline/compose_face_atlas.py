"""Compositor, ground-truth diff validator, and self-contained 12fps HTML5 preview for chibi-face-atlas/1.

Non-production spike tool.
Usage:
  python compose_face_atlas.py --output-dir <dir>
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import pathlib
import sys

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

PIPELINE_DIR = pathlib.Path(__file__).resolve().parent
if str(PIPELINE_DIR) not in sys.path:
    sys.path.insert(0, str(PIPELINE_DIR))

import compose_and_sheet as base_comp


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--style", default="legacy", choices=["legacy", "warm"])
    return parser.parse_args()


def resize_premultiplied_crop(raw_path: pathlib.Path, crop_box: tuple[int, int, int, int]) -> Image.Image:
    im = Image.open(raw_path).convert("RGBA")
    # Premultiplied alpha resize prevents dark edge bleeding on fine hair strands and skin boundaries.
    premul = im.convert("RGBa").resize((512, 512), Image.Resampling.LANCZOS).convert("RGBA")
    return premul.crop(crop_box)


def apply_chin_preserving_feather(patch: Image.Image, erode_px: int = 3) -> Image.Image:
    arr = np.array(patch, dtype=np.uint8)
    alpha = arr[:, :, 3]
    kernel = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (erode_px * 2 + 1, erode_px * 2 + 1))
    eroded = cv2.erode(alpha, kernel, iterations=1)
    # Only soften the outer transition while keeping interior eyes/brows/mouth at full 255.
    blurred = cv2.GaussianBlur(eroded.astype(np.float32), (5, 5), 1.1)
    new_alpha = np.minimum(alpha.astype(np.float32), blurred).clip(0, 255).astype(np.uint8)
    arr[:, :, 3] = new_alpha
    return Image.fromarray(arr, mode="RGBA")


def warm_shy_blush(patch: Image.Image) -> Image.Image:
    opacity = Image.new("L", patch.size)
    drawing = ImageDraw.Draw(opacity)
    for x, y in ((48, 113), (108, 110)):
        drawing.ellipse((x - 12, y - 5, x + 12, y + 5), fill=92)
    opacity = opacity.filter(ImageFilter.GaussianBlur(3))
    visible = np.minimum(np.asarray(opacity), np.asarray(patch.getchannel("A")))
    tint = Image.new("RGBA", patch.size, "#db8889")
    tint.putalpha(Image.fromarray(visible))
    result = patch.copy()
    result.alpha_composite(tint)
    return result


def lighten_fringe_over_eye(mask: Image.Image) -> Image.Image:
    pixels = np.array(mask, dtype=np.float32)
    height, width = pixels.shape[:2]
    y, x = np.mgrid[:height, :width]
    softness = np.exp(-((x - 54) / 22)**2 - ((y - 84) / 14)**2)
    hair = (pixels[:, :, 0] > 145) & (pixels[:, :, 0] - pixels[:, :, 1] > 21)
    pixels[:, :, 3] *= 1 - .27 * softness * hair
    return Image.fromarray(pixels.astype(np.uint8))


def composite_sandwich(
    base_rgba: Image.Image,
    patch: Image.Image,
    fg_mask: Image.Image,
    crop_origin: tuple[int, int],
) -> Image.Image:
    out = base_rgba.copy()
    x0, y0 = crop_origin
    patch_layer = Image.new("RGBA", out.size, (0, 0, 0, 0))
    patch_layer.paste(patch, (x0, y0))
    fg_layer = Image.new("RGBA", out.size, (0, 0, 0, 0))
    fg_layer.paste(fg_mask, (x0, y0))
    out.alpha_composite(patch_layer)
    out.alpha_composite(fg_layer)
    return out


def compute_gt_diff(
    sandwich_rgba: Image.Image,
    gt_rgba: Image.Image,
    crop_box: tuple[int, int, int, int],
) -> dict:
    sw_crop = np.array(sandwich_rgba.crop(crop_box), dtype=np.int16)
    gt_crop = np.array(gt_rgba.crop(crop_box), dtype=np.int16)
    opaque = (gt_crop[:, :, 3] > 200) & (sw_crop[:, :, 3] > 200)
    rgb_diff = np.abs(sw_crop[:, :, :3] - gt_crop[:, :, :3])
    alpha_diff = np.abs(sw_crop[:, :, 3] - gt_crop[:, :, 3])
    mean_rgb = float(rgb_diff[opaque].mean()) if np.any(opaque) else 0.0
    p95_rgb = float(np.percentile(rgb_diff[opaque], 95)) if np.any(opaque) else 0.0
    mean_alpha = float(alpha_diff.mean())
    return {
        "mean_abs_rgb_diff_255": round(mean_rgb, 3),
        "p95_abs_rgb_diff_255": round(p95_rgb, 3),
        "mean_abs_alpha_diff_255": round(mean_alpha, 3),
    }


def make_error_vis(
    sandwich_rgba: Image.Image,
    gt_rgba: Image.Image,
    crop_box: tuple[int, int, int, int],
) -> Image.Image:
    sw = np.array(sandwich_rgba.crop(crop_box), dtype=np.int16)[:, :, :3]
    gt = np.array(gt_rgba.crop(crop_box), dtype=np.int16)[:, :, :3]
    diff = np.clip(np.abs(sw - gt) * 4, 0, 255).astype(np.uint8)
    return Image.fromarray(diff, mode="RGB")


def render_proof_sheet(
    atlas_dir: pathlib.Path,
    base_rgba: Image.Image,
    fg_mask: Image.Image,
    patches: dict[str, Image.Image],
    gt_rgba_map: dict[str, Image.Image],
    crop_origin: tuple[int, int],
    crop_box: tuple[int, int, int, int],
) -> pathlib.Path:
    cell = 220
    pad_top = 42
    cols = 6
    rows = 3
    sheet = Image.new("RGB", (cols * cell, rows * (cell + 28) + pad_top), "#F4ECE4")
    draw = ImageDraw.Draw(sheet)
    draw.text(
        (14, 14),
        "C3 -> D10 Three-Layer Sandwich Face Fusion Proof (160x160 crop @ 512px | 12fps)",
        fill="#35223D",
    )

    def paste_cell(r: int, c: int, im: Image.Image, label: str, bg_hex: str = "#FAF4EE") -> None:
        x = c * cell
        y = pad_top + r * (cell + 28)
        if im.mode == "RGBA":
            bg = Image.new("RGBA", im.size, bg_hex)
            bg.alpha_composite(im)
            rgb = bg.convert("RGB")
        else:
            rgb = im.convert("RGB")
        scaled = rgb.resize((cell, cell), Image.Resampling.NEAREST)
        sheet.paste(scaled, (x, y))
        draw.rectangle([x, y + cell, x + cell, y + cell + 28], fill="#EFE3DE")
        draw.line([(x, y + cell), (x + cell, y + cell)], fill="#D6C4BC", width=1)
        draw.text((x + 8, y + cell + 7), label, fill="#35223D")

    # Row 0: Decomposition + Ground-truth diff for happy_mouth_open
    gt_vid = "happy_mouth_open"
    sw_gt = composite_sandwich(base_rgba, patches[gt_vid], fg_mask, crop_origin)
    paste_cell(0, 0, base_rgba.crop(crop_box), "Base sit F40 (crop)")
    paste_cell(0, 1, patches[gt_vid], f"Patch: {gt_vid}", "#E5DDD5")
    paste_cell(0, 2, fg_mask, "FgMask (Fringe+Glasses)", "#E5DDD5")
    paste_cell(0, 3, sw_gt.crop(crop_box), "3-Layer Sandwich")
    paste_cell(0, 4, gt_rgba_map[gt_vid].crop(crop_box), "Ground-Truth Blender")
    paste_cell(0, 5, make_error_vis(sw_gt, gt_rgba_map[gt_vid], crop_box), "Abs Diff x4 (0=black)")

    # Row 1: Ordinary blink + speech progression
    row1 = [
        "ordinary_closed",
        "ordinary_blink_half",
        "ordinary_blink_closed",
        "ordinary_mouth_slight",
        "ordinary_mouth_open",
        "ordinary_mouth_round",
    ]
    for c, vid in enumerate(row1):
        comp = composite_sandwich(base_rgba, patches[vid], fg_mask, crop_origin)
        paste_cell(1, c, comp.crop(crop_box), vid)

    # Row 2: Emotion plates + surprised ground-truth check
    row2 = ["ordinary_closed", "happy_closed", "thinking_closed", "shy_closed", "sleepy_closed", "surprised_closed"]
    for c, vid in enumerate(row2):
        comp = composite_sandwich(base_rgba, patches[vid], fg_mask, crop_origin)
        paste_cell(2, c, comp.crop(crop_box), vid)

    out_path = atlas_dir / "face-fusion-proof.png"
    sheet.save(out_path)
    return out_path


def png_data_uri(path: pathlib.Path) -> str:
    return "data:image/png;base64," + base64.b64encode(path.read_bytes()).decode("ascii")


def write_offline_preview_html(
    atlas_dir: pathlib.Path,
    base_sit_path: pathlib.Path,
    atlas_doc: dict,
) -> pathlib.Path:
    fg_uri = png_data_uri(atlas_dir / atlas_doc["fg_mask"]["file"])
    base_uri = png_data_uri(base_sit_path)
    variant_uris = {
        vid: png_data_uri(atlas_dir / vdef["file"])
        for vid, vdef in atlas_doc["variants"].items()
    }
    payload = json.dumps(
        {
            "atlas": atlas_doc,
            "baseUri": base_uri,
            "fgMaskUri": fg_uri,
            "variantUris": variant_uris,
        }
    )

    html = f"""<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<title>Mash D10 12fps Three-Layer Sandwich Face Preview (Non-Production)</title>
<style>
  body {{ font-family: system-ui, sans-serif; background: #f4ece4; color: #35223d; margin: 24px; display: flex; gap: 24px; align-items: flex-start; }}
  .stage {{ background: repeating-conic-gradient(#efe6dd 0% 25%, #faf4ee 0% 50%) 50% / 16px 16px; border: 1px solid #d6c4bc; border-radius: 12px; width: 384px; height: 384px; display: grid; place-items: center; }}
  canvas {{ width: 384px; height: 384px; image-rendering: auto; }}
  .panel {{ background: #fff9f2; border: 1px solid #d6c4bc; border-radius: 12px; padding: 16px 20px; width: 360px; }}
  h2 {{ margin: 0 0 12px; font-size: 16px; }}
  .row {{ margin-bottom: 12px; display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }}
  button {{ border: 1px solid #8c6b7a; background: #fff; color: #35223d; border-radius: 6px; padding: 6px 10px; cursor: pointer; font-size: 13px; }}
  button.active {{ background: #56394b; color: #fff; border-color: #56394b; }}
  .meta {{ font-family: ui-monospace, monospace; font-size: 12px; background: #f4ece4; padding: 8px; border-radius: 6px; }}
</style>
</head>
<body>
  <div class="stage"><canvas id="c" width="512" height="512"></canvas></div>
  <div class="panel">
    <h2>C3 → D10 三明治叠层 12fps 预览</h2>
    <div class="row" id="emotions"></div>
    <div class="row">
      <button id="speakBtn">模拟说话 (12fps 口型循环)</button>
      <button id="blinkBtn">单次眨眼</button>
    </div>
    <div class="row">
      <label><input type="checkbox" id="autoBlink" checked> 自动眨眼 (2.5–4.5s)</label>
      <label><input type="checkbox" id="useFg" checked> 启用刘海/眼镜前景遮罩</label>
      <label><input type="checkbox" id="bob"> 模拟呼吸上下微动 (±2px)</label>
    </div>
    <div class="meta" id="info"></div>
  </div>
<script>
const DATA = {payload};
const canvas = document.getElementById('c');
const ctx = canvas.getContext('2d');
const imgs = {{}};
function loadImg(src) {{
  return new Promise((res, rej) => {{ const i = new Image(); i.onload = () => res(i); i.onerror = rej; i.src = src; }});
}}
let emotion = 'ordinary';
let speaking = false;
let visemeStep = 0;
let blinkFramesLeft = 0;
let nextBlinkAt = performance.now() + 2600;
let tick = 0;

const emotions = ['ordinary', 'happy', 'thinking', 'shy', 'sleepy', 'surprised'];
const emoWrap = document.getElementById('emotions');
for (const e of emotions) {{
  const b = document.createElement('button');
  b.textContent = e;
  if (e === emotion) b.classList.add('active');
  b.onclick = () => {{
    emotion = e;
    for (const btn of emoWrap.children) btn.classList.toggle('active', btn.textContent === e);
  }};
  emoWrap.appendChild(b);
}}
document.getElementById('speakBtn').onclick = (ev) => {{
  speaking = !speaking;
  visemeStep = 0;
  ev.target.classList.toggle('active', speaking);
}};
document.getElementById('blinkBtn').onclick = () => {{ blinkFramesLeft = 3; }};

function pickVariant() {{
  if (emotion === 'ordinary' && blinkFramesLeft > 0) {{
    return blinkFramesLeft === 2 ? 'ordinary_blink_closed' : 'ordinary_blink_half';
  }}
  const seq = DATA.atlas.viseme_sequence_12fps;
  const vis = speaking ? seq[visemeStep % seq.length] : 'closed';
  const cand = `${{emotion}}_mouth_${{vis}}`;
  if (vis !== 'closed' && imgs[cand]) return cand;
  if (vis !== 'closed' && imgs[`${{emotion}}_mouth_open`]) return `${{emotion}}_mouth_open`;
  if (vis !== 'closed' && imgs[`${{emotion}}_mouth_slight`]) return `${{emotion}}_mouth_slight`;
  return `${{emotion}}_closed`;
}}

Promise.all([
  loadImg(DATA.baseUri).then(i => imgs.__base = i),
  loadImg(DATA.fgMaskUri).then(i => imgs.__fg = i),
  ...Object.entries(DATA.variantUris).map(([k, u]) => loadImg(u).then(i => imgs[k] = i)),
]).then(() => {{
  const [x0, y0] = DATA.atlas.crop_origin_px;
  let lastStep = performance.now();
  function frameLoop(now) {{
    if (now - lastStep >= 1000 / 12) {{
      lastStep = now - ((now - lastStep) % (1000 / 12));
      tick++;
      if (speaking) visemeStep++;
      if (blinkFramesLeft > 0) blinkFramesLeft--;
      if (document.getElementById('autoBlink').checked && now >= nextBlinkAt) {{
        blinkFramesLeft = 3;
        nextBlinkAt = now + 2500 + Math.random() * 2000;
      }}
      const vid = pickVariant();
      const dy = document.getElementById('bob').checked ? Math.round(Math.sin(tick * 0.26) * 2) : 0;
      ctx.clearRect(0, 0, 512, 512);
      ctx.drawImage(imgs.__base, 0, dy);
      ctx.drawImage(imgs[vid], x0, y0 + dy);
      if (document.getElementById('useFg').checked) {{
        ctx.drawImage(imgs.__fg, x0, y0 + dy);
      }}
      document.getElementById('info').textContent =
        `fps=12 | variant=${{vid}} | crop=[${{x0}},${{y0}}] | dy=${{dy}}px`;
    }}
    requestAnimationFrame(frameLoop);
  }}
  requestAnimationFrame(frameLoop);
}});
</script>
</body>
</html>
"""
    out_html = atlas_dir / "preview-12fps.html"
    out_html.write_text(html, encoding="utf-8")
    return out_html


def main() -> None:
    args = parse_args()
    output_dir = pathlib.Path(args.output_dir)
    atlas_dir = output_dir / "face-atlas"
    patches_dir = atlas_dir / "patches"
    patches_dir.mkdir(parents=True, exist_ok=True)
    gt_dir = atlas_dir / "gt"

    atlas_path = atlas_dir / "face-atlas.json"
    atlas_doc = json.loads(atlas_path.read_text(encoding="utf-8"))
    x0, y0 = [int(v) for v in atlas_doc["crop_origin_px"]]
    pw, ph = [int(v) for v in atlas_doc["patch_size"]]
    crop_box = (x0, y0, x0 + pw, y0 + ph)

    # 1. Crop & hash fg_mask
    fg_raw = atlas_dir / "raw" / "fg_mask.png"
    fg_mask = resize_premultiplied_crop(fg_raw, crop_box)
    if args.style == "warm":
        fg_mask = lighten_fringe_over_eye(fg_mask)
    fg_out = atlas_dir / atlas_doc["fg_mask"]["file"]
    fg_mask.save(fg_out)
    atlas_doc["fg_mask"]["sha256"] = hashlib.sha256(fg_out.read_bytes()).hexdigest()

    # 2. Crop, feather, & hash all 16 patches
    patches: dict[str, Image.Image] = {}
    for vid, vdef in atlas_doc["variants"].items():
        raw_p = atlas_dir / "raw" / "patches" / f"{vid}.png"
        cropped = resize_premultiplied_crop(raw_p, crop_box)
        feathered = apply_chin_preserving_feather(cropped, erode_px=3)
        if args.style == "warm" and vdef["emotion"] == "shy":
            feathered = warm_shy_blush(feathered)
        out_p = atlas_dir / vdef["file"]
        feathered.save(out_p)
        vdef["sha256"] = hashlib.sha256(out_p.read_bytes()).hexdigest()
        patches[vid] = feathered

    atlas_path.write_text(json.dumps(atlas_doc, indent=2), encoding="utf-8")

    # 3. Compose GT references & measure sandwich fidelity
    base_sit_path = output_dir / "sit" / "rgba" / f"{atlas_doc['ref_source_frame']:03}.png"
    base_rgba = Image.open(base_sit_path).convert("RGBA")

    gt_rgba_map: dict[str, Image.Image] = {}
    gt_metrics: dict[str, dict] = {}
    presets = json.loads((PIPELINE_DIR / "face-presets-d10.json").read_text(encoding="utf-8"))
    for vid in presets["ground_truth_variants"]:
        gt_out = gt_dir / f"{vid}_rgba.png"
        if args.style == "warm":
            base_comp.compose_warm_frame(gt_dir / f"{vid}_beauty.png", gt_out)
        else:
            base_comp.compose_frame(gt_dir / f"{vid}_beauty.png", gt_dir / f"{vid}_matte.png", gt_out)
        gt_im = Image.open(gt_out).convert("RGBA")
        gt_rgba_map[vid] = gt_im
        sandwich = composite_sandwich(base_rgba, patches[vid], fg_mask, (x0, y0))
        gt_metrics[vid] = compute_gt_diff(sandwich, gt_im, crop_box)

    # Check shy blush delta vs ordinary_closed
    ord_arr = np.array(patches["ordinary_closed"], dtype=np.int16)
    shy_arr = np.array(patches["shy_closed"], dtype=np.int16)
    cheek_mask = ord_arr[:, :, 3] > 200
    redness_ord = (ord_arr[:, :, 0] - ord_arr[:, :, 1])[cheek_mask].mean()
    redness_shy = (shy_arr[:, :, 0] - shy_arr[:, :, 1])[cheek_mask].mean()
    blush_delta = round(float(redness_shy - redness_ord), 3)

    proof_path = render_proof_sheet(
        atlas_dir, base_rgba, fg_mask, patches, gt_rgba_map, (x0, y0), crop_box
    )
    preview_path = write_offline_preview_html(atlas_dir, base_sit_path, atlas_doc)

    # 4. Validate all patches + GT diff thresholds
    failures: list[str] = []
    if fg_mask.size != (pw, ph) or fg_mask.mode != "RGBA":
        failures.append(f"fg_mask invalid size/mode: {fg_mask.size} {fg_mask.mode}")
    for vid, p in patches.items():
        if p.size != (pw, ph) or p.mode != "RGBA":
            failures.append(f"{vid} invalid size/mode: {p.size} {p.mode}")
        if p.getchannel("A").getbbox() is None:
            failures.append(f"{vid} empty alpha")
    for vid, met in gt_metrics.items():
        if met["mean_abs_rgb_diff_255"] > 5.0:
            failures.append(f"{vid} GT mean RGB diff {met['mean_abs_rgb_diff_255']} > 5.0")

    val_report = {
        "schema": "chibi-face-atlas/1",
        "variant_count": len(patches),
        "patch_size": [pw, ph],
        "crop_origin_px": [x0, y0],
        "gt_metrics": gt_metrics,
        "shy_vs_ordinary_redness_delta": blush_delta,
        "proof_sheet": str(proof_path),
        "preview_html": str(preview_path),
        "failures": failures,
        "passed": len(failures) == 0,
    }
    val_path = atlas_dir / "face-atlas-validation.json"
    val_path.write_text(json.dumps(val_report, indent=2), encoding="utf-8")
    print(f"FACE_ATLAS_COMPOSED variants={len(patches)} gt_metrics={gt_metrics} blush_delta={blush_delta} passed={val_report['passed']}")
    if failures:
        for msg in failures:
            print("FAIL:", msg)
        sys.exit(1)


if __name__ == "__main__":
    main()
