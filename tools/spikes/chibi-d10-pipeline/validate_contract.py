"""Contract and geometric invariant validator for chibi-clip/2 outputs.

Non-production spike tool.
Usage:
  python validate_contract.py --output-dir <dir> [--mode pilot|full]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import pathlib
import statistics
import sys

from PIL import Image

PIPELINE_DIR = pathlib.Path(__file__).resolve().parent
if str(PIPELINE_DIR) not in sys.path:
    sys.path.insert(0, str(PIPELINE_DIR))

import d10_common as common


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--mode", default="pilot", choices=["pilot", "full"])
    return parser.parse_args()


def assert_schema_conformance(doc: dict, require_rendered_frames: bool) -> list[str]:
    errors: list[str] = []
    required_top = [
        "schema",
        "clip",
        "status",
        "direction",
        "camera_profile",
        "tracking_mode",
        "priority_tier",
        "source",
        "output",
        "foot_baseline_px",
        "segments",
        "face_overlay",
        "frames",
    ]
    for k in required_top:
        if k not in doc:
            errors.append(f"missing top-level key: {k}")
    if doc.get("schema") != "chibi-clip/2":
        errors.append(f"invalid schema: {doc.get('schema')}")
    if doc.get("camera_profile") != "d10-ortho-132-v1":
        errors.append(f"invalid camera_profile: {doc.get('camera_profile')}")
    if doc.get("tracking_mode") not in ("root_xy", "root_xyz"):
        errors.append(f"invalid tracking_mode: {doc.get('tracking_mode')}")
    if doc.get("priority_tier") not in ("P0", "P1", "P2", "P3", "P4"):
        errors.append(f"invalid priority_tier: {doc.get('priority_tier')}")

    out = doc.get("output", {})
    if out.get("fps") != 12 or out.get("resolution") != [512, 512] or out.get("alpha") != "straight_rgba":
        errors.append(f"invalid output block: {out}")
    fc = out.get("frame_count", 0)
    frames = doc.get("frames", [])
    if len(frames) != fc:
        errors.append(f"frame_count={fc} != len(frames)={len(frames)}")

    segs = doc.get("segments", {})
    if not segs:
        errors.append("segments must be non-empty")
    for sname, sdef in segs.items():
        sf, ef, pb = sdef.get("start_frame"), sdef.get("end_frame"), sdef.get("playback")
        if not (isinstance(sf, int) and isinstance(ef, int) and 1 <= sf <= ef <= fc):
            errors.append(f"invalid segment range {sname}: {sdef}")
        if pb not in ("once", "loop", "held"):
            errors.append(f"invalid segment playback {sname}: {pb}")

    fo = doc.get("face_overlay", {})
    for sname in fo.get("eligible_segments", []):
        if sname not in segs:
            errors.append(f"face_overlay references unknown segment: {sname}")

    if require_rendered_frames:
        for f in frames:
            ha = f.get("head_anchor")
            ps = f.get("prop_sockets")
            if ha is None or ps is None:
                errors.append(f"frame {f.get('index')} missing head_anchor/prop_sockets")
                continue
            hx, hy = ha["center_px"]
            if not (0.0 <= hx <= 512.0 and 0.0 <= hy <= 512.0):
                errors.append(f"frame {f['index']} head_anchor out of [0,512]: {ha['center_px']}")
            for sock_name, sock in ps.items():
                sx, sy = sock["px"]
                if not (0.0 <= sx <= 512.0 and 0.0 <= sy <= 512.0):
                    errors.append(f"frame {f['index']} socket {sock_name} out of [0,512]: {sock['px']}")
    return errors


def main() -> None:
    args = parse_args()
    output_dir = pathlib.Path(args.output_dir)
    catalog = common.load_catalog(PIPELINE_DIR)

    report: dict = {"mode": args.mode, "clips": {}, "planned": {}, "global_checks": {}, "passed": True}
    failures: list[str] = []

    baselines_root_xy: list[tuple[str, list[float]]] = []
    standing_heights: list[tuple[str, int]] = []
    standing_bottom_deltas: list[tuple[str, float]] = []

    standing_probes = {
        "sit": 1,
        "greeting": 1,
        "run": 1,
        "walk-drawer": 1,
        "drag-land": 31,
    }

    for entry in catalog["clips"]:
        clip_id = entry["clip"]
        if entry["kind"] in {"planned", "authored"} and not (output_dir / clip_id / "clip.json").exists():
            tpl_path = output_dir / "planned" / f"{clip_id}.clip.template.json"
            if not tpl_path.exists():
                failures.append(f"Missing planned template: {tpl_path}")
                continue
            doc = json.loads(tpl_path.read_text(encoding="utf-8"))
            errs = assert_schema_conformance(doc, require_rendered_frames=False)
            report["planned"][clip_id] = {"schema_errors": errs, "passed": len(errs) == 0}
            failures.extend([f"{clip_id}: {e}" for e in errs])
            continue

        clip_dir = output_dir / clip_id
        clip_json_path = clip_dir / "clip.json"
        if not clip_json_path.exists():
            failures.append(f"Missing clip.json: {clip_json_path}")
            continue
        doc = json.loads(clip_json_path.read_text(encoding="utf-8"))
        errs = assert_schema_conformance(doc, require_rendered_frames=True)

        if doc["tracking_mode"] == "root_xy":
            baselines_root_xy.append((clip_id, doc["foot_baseline_px"]))

        fc = len(doc["frames"])
        expected_indices = common.get_pilot_indices(fc) if args.mode == "pilot" else list(range(fc))
        png_checks = []
        for idx in expected_indices:
            f = doc["frames"][idx]
            png_path = clip_dir / f["file"]
            if not png_path.exists():
                errs.append(f"missing PNG {f['file']}")
                continue
            im = Image.open(png_path)
            if im.size != (512, 512) or im.mode != "RGBA":
                errs.append(f"{f['file']} invalid size/mode: {im.size} {im.mode}")
            alpha = im.getchannel("A")
            bbox = alpha.getbbox()
            if bbox is None or alpha.getextrema()[0] != 0:
                errs.append(f"{f['file']} invalid alpha bbox/extrema")
            touches = min(bbox[:2]) == 0 or max(bbox[2:]) == 512 if bbox else True
            if touches:
                errs.append(f"{f['file']} touches canvas edge: bbox={bbox}")
            actual_sha = hashlib.sha256(png_path.read_bytes()).hexdigest()
            if f["sha256"] != actual_sha:
                errs.append(f"{f['file']} sha256 mismatch")
            if list(bbox) != f["bbox"]:
                errs.append(f"{f['file']} bbox mismatch: {list(bbox)} vs {f['bbox']}")
            png_checks.append({"index": f["index"], "bbox": list(bbox), "touches_canvas": touches})

            if clip_id in standing_probes and f["index"] == standing_probes[clip_id]:
                standing_heights.append((f"{clip_id}#F{f['index']}", bbox[3] - bbox[1]))
                standing_bottom_deltas.append(
                    (f"{clip_id}#F{f['index']}", round(bbox[3] - doc["foot_baseline_px"][1], 2))
                )

        report["clips"][clip_id] = {
            "status": doc["status"],
            "tracking_mode": doc["tracking_mode"],
            "foot_baseline_px": doc["foot_baseline_px"],
            "segments": doc["segments"],
            "checked_png_count": len(png_checks),
            "png_checks": png_checks,
            "errors": errs,
            "passed": len(errs) == 0,
        }
        failures.extend([f"{clip_id}: {e}" for e in errs])

    # Global invariant 1: root_xy baselines identical within 0.5 px
    if baselines_root_xy:
        xs = [b[1][0] for b in baselines_root_xy]
        ys = [b[1][1] for b in baselines_root_xy]
        bx_spread = max(xs) - min(xs)
        by_spread = max(ys) - min(ys)
        if bx_spread > 0.5 or by_spread > 0.5:
            failures.append(f"root_xy foot_baseline_px spread too large: dx={bx_spread}, dy={by_spread}")
        report["global_checks"]["root_xy_baseline_spread_px"] = [round(bx_spread, 3), round(by_spread, 3)]

    # Global invariant 2: standing heights consistent (<= 6% deviation from median)
    if standing_heights:
        vals = [h for _, h in standing_heights]
        med = statistics.median(vals)
        max_dev_pct = max(abs(h - med) / med * 100.0 for h in vals)
        report["global_checks"]["standing_heights_px"] = dict(standing_heights)
        report["global_checks"]["standing_height_median_px"] = med
        report["global_checks"]["standing_height_max_deviation_pct"] = round(max_dev_pct, 2)
        if max_dev_pct > 6.0:
            failures.append(f"standing height deviation {max_dev_pct:.2f}% exceeds 6.0%")

    if standing_bottom_deltas:
        report["global_checks"]["standing_boot_bottom_minus_baseline_px"] = dict(standing_bottom_deltas)

    report["failures"] = failures
    report["passed"] = len(failures) == 0
    out_report = output_dir / "validation-report.json"
    out_report.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"VALIDATION_REPORT {out_report} passed={report['passed']} failures={len(failures)}")
    if failures:
        for msg in failures:
            print("FAIL:", msg)
        sys.exit(1)


if __name__ == "__main__":
    main()
