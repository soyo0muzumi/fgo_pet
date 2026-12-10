"""Blender exporter for chibi-clip/2 metadata, anchors, sockets, and segment inspection.

Non-production spike tool. Does not modify source .blend files.
Usage:
  blender -b --python export_clip_metadata.py -- --source-root <dir> --output-dir <dir> [--direction right] [--clips sit,run]
"""

from __future__ import annotations

import argparse
import copy
import json
import math
import pathlib
import sys

import bpy
from bpy_extras.object_utils import world_to_camera_view
from mathutils import Vector

PIPELINE_DIR = pathlib.Path(__file__).resolve().parent
if str(PIPELINE_DIR) not in sys.path:
    sys.path.insert(0, str(PIPELINE_DIR))

import d10_common as common


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--source-root", required=True)
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--direction", default="right", choices=["right", "left"])
    parser.add_argument("--clips", default="")
    parser.add_argument("--authored-root", type=pathlib.Path)
    return parser.parse_args(argv)


def inspect_walk_drawer_segments(frames_data: list[dict]) -> tuple[dict, dict]:
    """Split walk-drawer into walk_loop vs reach_pull from Root XY motion."""
    n = len(frames_data)
    speeds = [
        math.hypot(f["root_delta_m"][0], f["root_delta_m"][1]) for f in frames_data
    ]
    # Walk loop ends at the last frame with meaningful XY displacement (> 2mm/frame),
    # followed by sustained stationary reach/pull.
    moving_indices = [i for i, sp in enumerate(speeds) if sp > 0.002]
    stop_idx = (moving_indices[-1] + 1) if moving_indices else (n // 2)
    stop_idx = max(2, min(n - 2, stop_idx))
    frames_data[stop_idx - 1]["events"].append("drawer_stop")
    # Identify max hand extension toward camera/drawer during reach_pull
    reach_slice = frames_data[stop_idx - 1 :]
    peak_reach = max(
        reach_slice,
        key=lambda f: f["prop_sockets"]["drawer_grip_l"]["px"][0],
    )
    peak_reach["events"].append("drawer_reach_peak")
    segments = {
        "walk_loop": {"start_frame": 1, "end_frame": stop_idx - 1, "playback": "loop"},
        "reach_pull": {"start_frame": stop_idx, "end_frame": n, "playback": "once"},
    }
    info = {
        "walk_stop_output_frame": stop_idx,
        "walk_stop_source_frame": frames_data[stop_idx - 1]["source_frame"],
        "drawer_reach_peak_output_frame": peak_reach["index"],
        "max_xy_step_m": round(max(speeds), 5),
    }
    return segments, info


def inspect_drag_land_segments(frames_data: list[dict], rest_z_m: float) -> tuple[dict, dict]:
    """Split drag-land into lift, hold, and land segments from Root Z trajectory."""
    n = len(frames_data)
    zs = [f["root_world_m"][2] for f in frames_data]
    peak_z = max(zs)
    hold_indices = [i + 1 for i, z in enumerate(zs) if z >= peak_z - 0.003]
    hold_start = hold_indices[0]
    hold_end = hold_indices[-1]
    # Find first frame after hold_end where Root Z returns near rest_z_m
    land_contact = next(
        (i + 1 for i in range(hold_end, n) if zs[i] <= rest_z_m + 0.004),
        n,
    )
    frames_data[hold_start - 1]["events"].append("drag_hold")
    frames_data[land_contact - 1]["events"].append("landing_contact")
    segments = {
        "lift": {"start_frame": 1, "end_frame": max(1, hold_start - 1), "playback": "once"},
        "hold": {"start_frame": hold_start, "end_frame": hold_end, "playback": "held"},
        "land": {"start_frame": min(n, hold_end + 1), "end_frame": n, "playback": "once"},
    }
    info = {
        "peak_root_z_m": round(peak_z, 5),
        "hold_range": [hold_start, hold_end],
        "landing_contact_output_frame": land_contact,
        "landing_contact_source_frame": frames_data[land_contact - 1]["source_frame"],
    }
    return segments, info


def export_existing_clip(
    entry: dict,
    source_root: pathlib.Path,
    output_dir: pathlib.Path,
    direction: str,
    spec: dict,
) -> dict:
    clip_id = entry["clip"]
    blend_path = source_root / entry["blend_rel"]
    bpy.ops.wm.open_mainfile(filepath=str(blend_path))
    scene = common.find_review_scene(bpy)
    bpy.context.window.scene = scene
    rig = common.find_armature(scene)

    missing_bones = [
        b for b in spec["rig_contract"]["required_bones"] if b not in rig.pose.bones
    ]
    if missing_bones:
        raise RuntimeError(f"{clip_id}: missing required bones {missing_bones}")

    cam = common.ensure_runtime_camera(bpy, scene, spec)
    out_res = int(spec["output_resolution"][0])
    source_frames = common.build_source_frames(
        entry["source_fps"], entry["source_start"], entry["source_end"], spec["output_fps"]
    )
    tracking_mode = entry["tracking_mode"]
    hide_prefixes = spec["hide_render_prefixes"]

    frames_data: list[dict] = []
    prev_root = None
    foot_baseline_samples: list[list[float]] = []
    yaws: list[float] = []
    near_edge_frames: list[int] = []
    min_margin_px = 999.0
    max_projected_height_px = 0.0

    for idx, src_f in enumerate(source_frames, start=1):
        scene.frame_set(src_f)
        common.hide_proxy_objects(scene, hide_prefixes)
        bpy.context.view_layer.update()

        anchor = common.compute_anchor(rig, tracking_mode, spec, Vector)
        common.position_camera(cam, anchor, direction, spec, Vector)
        bpy.context.view_layer.update()

        root_w = rig.matrix_world @ rig.pose.bones["Root"].head
        root_list = [round(float(root_w.x), 5), round(float(root_w.y), 5), round(float(root_w.z), 5)]
        if prev_root is None:
            delta_list = [0.0, 0.0, 0.0]
        else:
            delta_list = [round(root_list[k] - prev_root[k], 5) for k in range(3)]
        prev_root = root_list

        # Ground baseline projected at anchor XY, Z=0
        baseline_px, _ = common.project_point_px(
            world_to_camera_view, scene, cam, Vector((anchor.x, anchor.y, 0.0)), out_res
        )
        foot_baseline_samples.append(baseline_px)

        head_anchor = common.compute_head_anchor(world_to_camera_view, scene, cam, rig, out_res)
        prop_sockets = common.compute_prop_sockets(world_to_camera_view, scene, cam, rig, out_res)
        bounds_px = common.compute_projected_mesh_bounds(
            bpy, world_to_camera_view, scene, cam, hide_prefixes, out_res
        )
        yaws.append(common.compute_hips_yaw_deg(rig))

        margin = min(bounds_px[0], bounds_px[1], out_res - bounds_px[2], out_res - bounds_px[3])
        min_margin_px = min(min_margin_px, margin)
        if margin < 4.0:
            near_edge_frames.append(idx)
        max_projected_height_px = max(max_projected_height_px, bounds_px[3] - bounds_px[1])

        frames_data.append(
            {
                "index": idx,
                "source_frame": src_f,
                "file": f"rgba/{idx:03}.png",
                "sha256": None,
                "bbox": None,
                "root_world_m": root_list,
                "root_delta_m": delta_list,
                "head_anchor": head_anchor,
                "prop_sockets": prop_sockets,
                "events": [],
            }
        )

    segments = copy.deepcopy(entry["segments"])
    extra_inspection: dict = {}
    rule = entry.get("dynamic_segment_rule")
    if rule == "walk_drawer_root_stop":
        segments, extra_inspection = inspect_walk_drawer_segments(frames_data)
    elif rule == "drag_land_root_z":
        segments, extra_inspection = inspect_drag_land_segments(
            frames_data, float(spec["root_rest_z_m"])
        )
    elif clip_id == "sit":
        frames_data[16]["events"].append("sit_settled")

    # Canonical baseline across all grounded frames (for root_xy this is constant)
    foot_baseline_px = foot_baseline_samples[0]
    clip_doc = {
        "schema": "chibi-clip/2",
        "clip": clip_id,
        "status": "metadata_only",
        "direction": direction,
        "camera_profile": spec["profile"],
        "tracking_mode": tracking_mode,
        "priority_tier": entry["priority_tier"],
        "source": {
            "blend_rel": entry["blend_rel"],
            "source_fps": entry["source_fps"],
            "source_start": entry["source_start"],
            "source_end": entry["source_end"],
        },
        "output": {
            "fps": spec["output_fps"],
            "resolution": list(spec["output_resolution"]),
            "alpha": spec["alpha"],
            "frame_count": len(frames_data),
        },
        "foot_baseline_px": foot_baseline_px,
        "segments": segments,
        "face_overlay": entry["face_overlay"],
        "frames": frames_data,
        "inspection": {
            "hips_yaw_deg_min_max": [min(yaws), max(yaws)],
            "min_canvas_margin_px": round(min_margin_px, 2),
            "near_edge_frames": near_edge_frames,
            "max_projected_mesh_height_px": round(max_projected_height_px, 2),
            **extra_inspection,
        },
    }

    clip_dir = output_dir / clip_id
    clip_dir.mkdir(parents=True, exist_ok=True)
    (clip_dir / "clip.json").write_text(json.dumps(clip_doc, indent=2), encoding="utf-8")
    print(
        f"EXPORTED {clip_id}: frames={len(frames_data)}, baseline={foot_baseline_px}, "
        f"yaw={clip_doc['inspection']['hips_yaw_deg_min_max']}, "
        f"min_margin_px={clip_doc['inspection']['min_canvas_margin_px']}, "
        f"max_h_px={clip_doc['inspection']['max_projected_mesh_height_px']}",
        flush=True,
    )
    return clip_doc["inspection"]


def export_planned_template(
    entry: dict,
    output_dir: pathlib.Path,
    direction: str,
    spec: dict,
    canonical_baseline_px: list[float],
) -> None:
    clip_id = entry["clip"]
    count = int(entry["frame_count"])
    frames = [
        {
            "index": i,
            "source_frame": i,
            "file": f"rgba/{i:03}.png",
            "sha256": None,
            "bbox": None,
            "root_world_m": [0.0, 0.0, float(spec["root_rest_z_m"])],
            "root_delta_m": [0.0, 0.0, 0.0],
            "head_anchor": None,
            "prop_sockets": None,
            "events": [],
        }
        for i in range(1, count + 1)
    ]
    doc = {
        "schema": "chibi-clip/2",
        "clip": clip_id,
        "status": "planned",
        "direction": direction,
        "camera_profile": spec["profile"],
        "tracking_mode": entry["tracking_mode"],
        "priority_tier": entry["priority_tier"],
        "source": None,
        "output": {
            "fps": spec["output_fps"],
            "resolution": list(spec["output_resolution"]),
            "alpha": spec["alpha"],
            "frame_count": count,
        },
        "foot_baseline_px": canonical_baseline_px,
        "segments": entry["segments"],
        "face_overlay": entry["face_overlay"],
        "frames": frames,
    }
    planned_dir = output_dir / "planned"
    planned_dir.mkdir(parents=True, exist_ok=True)
    (planned_dir / f"{clip_id}.clip.template.json").write_text(
        json.dumps(doc, indent=2), encoding="utf-8"
    )
    print(f"PLANNED TEMPLATE {clip_id}: frames={count}", flush=True)


def main() -> None:
    args = parse_args()
    source_root = pathlib.Path(args.source_root)
    output_dir = pathlib.Path(args.output_dir)
    output_dir.mkdir(parents=True, exist_ok=True)

    spec = common.load_camera_spec(PIPELINE_DIR)
    catalog = common.load_catalog(PIPELINE_DIR)
    wanted = {c.strip() for c in args.clips.split(",") if c.strip()} if args.clips else None

    canonical_baseline = [256.0, 430.92]
    for entry in catalog["clips"]:
        if wanted is not None and entry["clip"] not in wanted:
            continue
        if entry["kind"] == "existing":
            export_existing_clip(entry, source_root, output_dir, args.direction, spec)
            exported = json.loads((output_dir / entry["clip"] / "clip.json").read_text(encoding="utf-8"))
            if entry["tracking_mode"] == "root_xy":
                canonical_baseline = exported["foot_baseline_px"]
        elif entry["kind"] == "authored" and args.authored_root:
            local = entry | {"source_fps": 12, "source_start": 1, "source_end": entry["frame_count"]}
            export_existing_clip(local, args.authored_root, output_dir, args.direction, spec)
        elif entry["kind"] in {"planned", "authored"}:
            export_planned_template(entry, output_dir, args.direction, spec, canonical_baseline)


if __name__ == "__main__":
    main()
