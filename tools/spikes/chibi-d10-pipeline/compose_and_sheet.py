"""D10 RGBA compositor, clip.json updater, and unified camera comparison sheet builder.

Non-production spike tool.
Usage:
  python compose_and_sheet.py --output-dir <dir> [--mode pilot|full]
"""

from __future__ import annotations

import argparse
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

import d10_common as common


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--mode", default="pilot", choices=["pilot", "full"])
    parser.add_argument("--style", default="legacy", choices=["legacy", "warm"])
    parser.add_argument("--clips", default="")
    return parser.parse_args()


def compose_frame(beauty_path: pathlib.Path, matte_path: pathlib.Path, out_path: pathlib.Path) -> tuple[list[int], str]:
    a = Image.open(beauty_path).convert("RGBA")
    m = np.array(Image.open(matte_path).convert("RGB"))
    b = (m.min(axis=2) > 160).astype(np.uint8)
    _, labels, stats, _ = cv2.connectedComponentsWithStats(b, 8)
    if len(stats) > 1:
        mask = labels == (1 + int(np.argmax(stats[1:, 4])))
        ys, xs = np.where(mask)
        x0, x1 = int(xs.min()), int(xs.max())
        ybottom = int(ys.max())
        pts = []
        for x in range(x0, x1 + 1):
            col = np.flatnonzero(mask[:, x])
            if len(col) > 3 and col[-1] > ybottom - 95:
                pts.append((x, int(col[-1])))
        if len(pts) >= 15:
            seq = np.array(pts, dtype=np.float32)
            seq[:, 1] = cv2.GaussianBlur(seq[:, 1].reshape(1, -1), (9, 1), 1.5).ravel()
            groups = np.split(
                seq,
                np.where((np.diff(seq[:, 0]) > 2) | (np.abs(np.diff(seq[:, 1])) > 8))[0] + 1,
            )
            line = np.zeros(mask.shape, np.uint8)
            for g in groups:
                if len(g) < 15:
                    continue
                for i in range(1, len(g)):
                    fade = min(1.0, i / 8.0, (len(g) - i) / 8.0)
                    width = max(1, round(2 * fade))
                    cv2.line(
                        line,
                        tuple(np.rint(g[i - 1]).astype(int)),
                        tuple(np.rint(g[i]).astype(int)),
                        255,
                        width,
                        cv2.LINE_AA,
                    )
            ink = Image.new("RGBA", a.size, "#56394B")
            ink.putalpha(Image.fromarray(line))
            a.alpha_composite(ink)

    alpha = a.getchannel("A")
    outer = Image.new("RGBA", a.size, "#35223D")
    outer.putalpha(alpha.filter(ImageFilter.MaxFilter(7)))
    outer.alpha_composite(a)

    out_im = outer.resize((512, 512), Image.Resampling.LANCZOS)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_im.save(out_path)
    bbox = out_im.getchannel("A").getbbox()
    if bbox is None:
        raise RuntimeError(f"Empty alpha bbox in composed frame {out_path}")
    sha = hashlib.sha256(out_path.read_bytes()).hexdigest()
    return list(bbox), sha


def compose_warm_frame(beauty_path: pathlib.Path, out_path: pathlib.Path) -> tuple[list[int], str]:
    beauty = Image.open(beauty_path).convert("RGBa").resize((512, 512), Image.Resampling.LANCZOS).convert("RGBA")
    bbox = beauty.getchannel("A").getbbox()
    if bbox is None:
        raise RuntimeError(f"Empty alpha bbox in {beauty_path}")
    out_path.parent.mkdir(parents=True, exist_ok=True)
    beauty.save(out_path)
    return list(bbox), hashlib.sha256(out_path.read_bytes()).hexdigest()


def build_comparison_sheet(output_dir: pathlib.Path, clip_docs: list[dict]) -> pathlib.Path:
    cell_w, cell_h = 384, 424
    img_size = 384
    scale = img_size / 512.0
    cols = 3
    rows = len(clip_docs)
    sheet = Image.new("RGB", (cols * cell_w, rows * cell_h + 44), "#F4ECE4")
    draw = ImageDraw.Draw(sheet)
    draw.text(
        (16, 14),
        "Unified D10 Camera Comparison (ortho_scale=1.32, target_z=0.45m, 512x512 straight RGBA)  |  Pink=foot_baseline  Blue=head  Cyan/Orange=hand_L/R",
        fill="#35223D",
    )

    for r_idx, doc in enumerate(clip_docs):
        clip_id = doc["clip"]
        rendered = [f for f in doc["frames"] if f["sha256"] is not None]
        if len(rendered) > 3:
            picks = [rendered[0], rendered[len(rendered) // 2], rendered[-1]]
        else:
            picks = rendered
        y0 = 44 + r_idx * cell_h
        for c_idx, frame in enumerate(picks[:3]):
            x0 = c_idx * cell_w
            rgba_path = output_dir / clip_id / frame["file"]
            bg = Image.new("RGBA", (512, 512), "#FAF4EE")
            fg = Image.open(rgba_path).convert("RGBA")
            bg.alpha_composite(fg)
            cell_im = bg.convert("RGB").resize((img_size, img_size), Image.Resampling.LANCZOS)
            sheet.paste(cell_im, (x0, y0))

            # Draw reference guides
            cdraw = ImageDraw.Draw(sheet)
            base_y = y0 + doc["foot_baseline_px"][1] * scale
            cdraw.line([(x0, base_y), (x0 + img_size, base_y)], fill="#D84A8A", width=1)

            bx0, by0, bx1, by1 = [v * scale for v in frame["bbox"]]
            cdraw.rectangle([x0 + bx0, y0 + by0, x0 + bx1, y0 + by1], outline="#9E8C96", width=1)

            hx, hy = [v * scale for v in frame["head_anchor"]["center_px"]]
            cdraw.line([(x0 + hx - 6, y0 + hy), (x0 + hx + 6, y0 + hy)], fill="#2563EB", width=2)
            cdraw.line([(x0 + hx, y0 + hy - 6), (x0 + hx, y0 + hy + 6)], fill="#2563EB", width=2)

            hlx, hly = [v * scale for v in frame["prop_sockets"]["hand_socket_l"]["px"]]
            hrx, hry = [v * scale for v in frame["prop_sockets"]["hand_socket_r"]["px"]]
            cdraw.ellipse([x0 + hlx - 3, y0 + hly - 3, x0 + hlx + 3, y0 + hly + 3], fill="#0891B2")
            cdraw.ellipse([x0 + hrx - 3, y0 + hry - 3, x0 + hrx + 3, y0 + hry + 3], fill="#EA580C")

            cdraw.rectangle([x0, y0 + img_size, x0 + cell_w, y0 + cell_h], fill="#EFE3DE")
            cdraw.line([(x0, y0 + img_size), (x0 + cell_w, y0 + img_size)], fill="#D6C4BC", width=1)
            h_px = frame["bbox"][3] - frame["bbox"][1]
            y_bot = frame["bbox"][3]
            label = f"{clip_id} [{doc['tracking_mode']}] F{frame['index']} (src {frame['source_frame']})  h={h_px}px  bot={y_bot}"
            cdraw.text((x0 + 10, y0 + img_size + 12), label, fill="#35223D")

    sheet_path = output_dir / "unified-camera-comparison.png"
    sheet.save(sheet_path)
    return sheet_path


def main() -> None:
    args = parse_args()
    output_dir = pathlib.Path(args.output_dir)
    catalog = common.load_catalog(PIPELINE_DIR)
    rendered_docs: list[dict] = []
    wanted = set(args.clips.split(",")) if args.clips else None

    for entry in catalog["clips"]:
        if entry["kind"] not in {"existing", "authored"}:
            continue
        clip_id = entry["clip"]
        if wanted is not None and clip_id not in wanted:
            continue
        clip_dir = output_dir / clip_id
        clip_json_path = clip_dir / "clip.json"
        if not clip_json_path.exists():
            continue
        doc = json.loads(clip_json_path.read_text(encoding="utf-8"))
        frame_count = len(doc["frames"])
        selected = (
            common.get_pilot_indices(frame_count)
            if args.mode == "pilot"
            else list(range(frame_count))
        )
        for idx in selected:
            frame = doc["frames"][idx]
            name = f"{frame['index']:03}.png"
            beauty_p = clip_dir / "beauty" / name
            matte_p = clip_dir / "matte" / name
            rgba_p = clip_dir / frame["file"]
            if not beauty_p.exists() or (args.style == "legacy" and not matte_p.exists()):
                raise FileNotFoundError(f"Missing beauty/matte for {clip_id} {name}")
            bbox, sha = (compose_warm_frame(beauty_p, rgba_p) if args.style == "warm"
                         else compose_frame(beauty_p, matte_p, rgba_p))
            frame["bbox"] = bbox
            frame["sha256"] = sha

        doc["status"] = "pilot" if args.mode == "pilot" else "rendered"
        clip_json_path.write_text(json.dumps(doc, indent=2), encoding="utf-8")
        rendered_docs.append(doc)
        print(f"COMPOSED {clip_id}: {len(selected)} frames (status={doc['status']})")

    sheet_path = build_comparison_sheet(output_dir, rendered_docs)
    print(f"COMPARISON_SHEET {sheet_path}")


if __name__ == "__main__":
    main()
