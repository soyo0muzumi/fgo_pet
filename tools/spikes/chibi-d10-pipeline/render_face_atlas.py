"""Blender renderer for C3 -> D10 three-layer sandwich face atlas & ground-truth frames.

Non-production spike tool. Read-only on source .blend files.
Usage:
  blender -b --python render_face_atlas.py -- --source-root <dir> --output-dir <dir> [--direction right] [--overwrite]
"""

from __future__ import annotations

import argparse
import json
import pathlib
import sys

import bpy
from mathutils import Vector

PIPELINE_DIR = pathlib.Path(__file__).resolve().parent
if str(PIPELINE_DIR) not in sys.path:
    sys.path.insert(0, str(PIPELINE_DIR))

import d10_common as common
import render_d10_unified as d10_render


FACE_CONTROL_KEYS = (
    "face_plate",
    "blink.L",
    "blink.R",
    "look_x",
    "look_y",
    "brow_height.L",
    "brow_height.R",
    "brow_tilt",
    "mouth_open",
    "mouth_smile",
    "mouth_round",
    "cheek_pull.L",
    "cheek_pull.R",
    "blush",
)


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--source-root", required=True)
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--direction", default="right", choices=["right", "left"])
    parser.add_argument("--overwrite", action="store_true")
    parser.add_argument("--style", default="legacy", choices=["legacy", "warm"])
    return parser.parse_args(argv)


def strip_face_fcurves(rig) -> int:
    """Remove animated face control F-curves from in-memory rig action so overrides persist."""
    if not rig.animation_data or not rig.animation_data.action:
        return 0
    act = rig.animation_data.action
    removed = 0
    target_paths = {f'["{k}"]' for k in FACE_CONTROL_KEYS}
    if hasattr(act, "layers"):
        for lay in act.layers:
            for st in lay.strips:
                for bag in st.channelbags:
                    for fc in list(bag.fcurves):
                        if fc.data_path in target_paths:
                            bag.fcurves.remove(fc)
                            removed += 1
    elif hasattr(act, "fcurves"):
        for fc in list(act.fcurves):
            if fc.data_path in target_paths:
                act.fcurves.remove(fc)
                removed += 1
    return removed


def apply_face_controls(rig, controls: dict[str, float]) -> None:
    defaults = {k: 0.0 for k in FACE_CONTROL_KEYS}
    defaults["face_plate"] = 0
    defaults.update(controls)
    for k, v in defaults.items():
        if k in rig:
            rig[k] = int(v) if k == "face_plate" else float(v)
    rig.update_tag()
    bpy.context.view_layer.update()


def collect_plate_objects(scene) -> tuple[dict[int, set[str]], set[str]]:
    by_plate: dict[int, set[str]] = {}
    all_plate_objs: set[str] = set()
    for col in bpy.data.collections:
        if not col.name.startswith("FACE PLATE "):
            continue
        parts = col.name.split()
        try:
            idx = int(parts[2])
        except (IndexError, ValueError):
            continue
        names = {o.name for o in col.objects if o.type == "MESH"}
        by_plate[idx] = names
        all_plate_objs.update(names)
    return by_plate, all_plate_objs


def setup_scene_base(
    blend_path: pathlib.Path,
    ref_frame: int,
    direction: str,
    spec: dict,
):
    bpy.ops.wm.open_mainfile(filepath=str(blend_path))
    scene = common.find_review_scene(bpy)
    bpy.context.window.scene = scene
    rig = common.find_armature(scene)
    cam = common.ensure_runtime_camera(bpy, scene, spec)
    hide_prefixes = spec["hide_render_prefixes"]

    stripped = strip_face_fcurves(rig)
    scene.frame_set(ref_frame)
    common.hide_proxy_objects(scene, hide_prefixes)
    bpy.context.view_layer.update()

    anchor = common.compute_anchor(rig, "root_xy", spec, Vector)
    common.position_camera(cam, anchor, direction, spec, Vector)
    bpy.context.view_layer.update()

    root_f1 = rig.matrix_world @ rig.pose.bones["Root"].head
    root_xy_offset = Vector((root_f1.x, root_f1.y, 0.0))
    return scene, rig, cam, root_xy_offset, stripped


def assert_active_plate_visibility(by_plate: dict[int, set[str]], expected_plate: int) -> None:
    for idx, names in by_plate.items():
        for name in names:
            obj = bpy.data.objects[name]
            visible = not obj.hide_render
            if idx == expected_plate and not visible:
                raise RuntimeError(f"Expected plate {expected_plate} object {name} to be visible")
            if idx != expected_plate and visible:
                raise RuntimeError(f"Foreign plate {idx} object {name} visible during plate {expected_plate}")


def main() -> None:
    args = parse_args()
    source_root = pathlib.Path(args.source_root)
    output_dir = pathlib.Path(args.output_dir)
    atlas_dir = output_dir / "face-atlas"
    raw_patches_dir = atlas_dir / "raw" / "patches"
    gt_dir = atlas_dir / "gt"
    raw_patches_dir.mkdir(parents=True, exist_ok=True)
    gt_dir.mkdir(parents=True, exist_ok=True)

    spec = common.load_camera_spec(PIPELINE_DIR)
    presets = json.loads((PIPELINE_DIR / "face-presets-d10.json").read_text(encoding="utf-8"))
    blend_path = source_root / presets["source_blend_rel"]
    ref_frame = int(presets["ref_source_frame"])
    patch_w, patch_h = [int(v) for v in presets["patch_size"]]

    # 1. Inspect head anchor & render 16 Freestyle-free face patches via Cycles border
    scene, rig, cam, root_xy_offset, stripped = setup_scene_base(
        blend_path, ref_frame, args.direction, spec
    )
    out_res = int(spec["output_resolution"][0])
    ref_head_anchor = common.compute_head_anchor(
        bpy.import_module("bpy_extras.object_utils").world_to_camera_view
        if hasattr(bpy, "import_module")
        else __import__("bpy_extras.object_utils", fromlist=["world_to_camera_view"]).world_to_camera_view,
        scene,
        cam,
        rig,
        out_res,
    )
    cx, cy = ref_head_anchor["center_px"]
    crop_x0 = max(0, min(out_res - patch_w, int(round(cx - patch_w / 2.0))))
    crop_y0 = max(0, min(out_res - patch_h, int(round(cy - patch_h / 2.0))))

    by_plate, all_plate_objs = collect_plate_objects(scene)
    if args.style == "warm":
        d10_render.warm_cel_review(scene, cam, extra_meshes=all_plate_objs, outline=False)
    else:
        d10_render.set_style(scene, rig, root_xy_offset, "flat")
        d10_render.art_direct(scene, root_xy_offset)

    # Check blush driver survival on copied face material
    blush_drivers = 0
    for name in all_plate_objs:
        obj = bpy.data.objects[name]
        for slot in obj.material_slots:
            mat = slot.material
            if mat and mat.node_tree and mat.node_tree.animation_data:
                for d in mat.node_tree.animation_data.drivers:
                    if any("blush" in v.targets[0].data_path for v in d.driver.variables if v.targets):
                        blush_drivers += 1
    print(f"FACE_ATLAS_INIT stripped_fcurves={stripped} blush_drivers={blush_drivers} crop_origin=[{crop_x0},{crop_y0}]", flush=True)

    # Hide all non-plate objects so face patch has clean unobscured skin/eyes/mouth
    for obj in scene.objects:
        if obj.type == "MESH" and obj.name not in all_plate_objs:
            obj.hide_render = True

    scene.render.use_freestyle = False
    pad = 8
    px0 = max(0, crop_x0 - pad)
    py0 = max(0, crop_y0 - pad)
    px1 = min(out_res, crop_x0 + patch_w + pad)
    py1 = min(out_res, crop_y0 + patch_h + pad)
    scene.render.use_border = True
    scene.render.use_crop_to_border = False
    scene.render.border_min_x = px0 / float(out_res)
    scene.render.border_max_x = px1 / float(out_res)
    scene.render.border_min_y = 1.0 - (py1 / float(out_res))
    scene.render.border_max_y = 1.0 - (py0 / float(out_res))

    for vid, vdef in presets["variants"].items():
        dest = raw_patches_dir / f"{vid}.png"
        if dest.exists() and dest.stat().st_size > 1000 and not args.overwrite:
            print(f"SKIP PATCH {vid}", flush=True)
            continue
        apply_face_controls(rig, vdef["controls"])
        assert_active_plate_visibility(by_plate, int(vdef["controls"]["face_plate"]))
        scene.render.filepath = str(dest)
        bpy.ops.render.render(write_still=True)
        print(f"RENDERED PATCH {vid}", flush=True)

    # 2. Render fg_mask (Hair.Fringe + Glasses only; all other visible character meshes as Holdout)
    fg_raw_path = atlas_dir / "raw" / "fg_mask.png"
    if not fg_raw_path.exists() or fg_raw_path.stat().st_size <= 1000 or args.overwrite:
        scene, rig, cam, root_xy_offset, _ = setup_scene_base(
            blend_path, ref_frame, args.direction, spec
        )
        if args.style == "warm":
            d10_render.warm_cel_review(scene, cam)
        else:
            d10_render.set_style(scene, rig, root_xy_offset, "flat")
            d10_render.art_direct(scene, root_xy_offset)
        apply_face_controls(rig, {"face_plate": 0})

        # Keep Freestyle ONLY on Hair.Fringe*
        vl = bpy.context.view_layer
        for ls in list(vl.freestyle_settings.linesets):
            if ls.name == "Selected hair strand lines":
                # Filter haircol to fringe only so Hair.Back holdout doesn't draw strand ink
                for obj in list(ls.collection.objects):
                    if not obj.name.startswith("Hair.Fringe"):
                        ls.collection.objects.unlink(obj)
            else:
                ls.show_render = False

        fg_keep_prefixes = ("Hair.Fringe", "Glasses.Frame", "Glasses.Temple")
        for obj in scene.objects:
            if obj.type != "MESH" or common.is_render_hidden(obj, spec["hide_render_prefixes"]):
                continue
            if obj.name.startswith(fg_keep_prefixes):
                obj.is_holdout = False
            else:
                obj.is_holdout = True

        scene.render.use_border = False
        scene.render.filepath = str(fg_raw_path)
        bpy.ops.render.render(write_still=True)
        print("RENDERED FG_MASK", flush=True)

    # 3. Render Ground-Truth full-frame references (beauty + matte) for diff verification
    gt_variants = presets["ground_truth_variants"]
    for pass_kind in (("beauty",) if args.style == "warm" else ("beauty", "matte")):
        scene, rig, cam, root_xy_offset, _ = setup_scene_base(
            blend_path, ref_frame, args.direction, spec
        )
        if pass_kind == "beauty":
            if args.style == "warm":
                _, plate_objects = collect_plate_objects(scene)
                d10_render.warm_cel_review(scene, cam, extra_meshes=plate_objects)
            else:
                d10_render.set_style(scene, rig, root_xy_offset, "flat")
                d10_render.art_direct(scene, root_xy_offset)
        else:
            d10_render.setup_matte_pass(scene)
        scene.render.use_border = False
        for vid in gt_variants:
            dest = gt_dir / f"{vid}_{pass_kind}.png"
            if dest.exists() and dest.stat().st_size > 5000 and not args.overwrite:
                continue
            apply_face_controls(rig, presets["variants"][vid]["controls"])
            scene.render.filepath = str(dest)
            bpy.ops.render.render(write_still=True)
            print(f"RENDERED GT {vid} {pass_kind}", flush=True)

    # 4. Write initial face-atlas.json
    atlas_doc = {
        "schema": "chibi-face-atlas/1",
        "pose_profile": presets["pose_profile"],
        "camera_profile": spec["profile"],
        "direction": args.direction,
        "source_blend_rel": presets["source_blend_rel"],
        "ref_source_frame": ref_frame,
        "patch_size": [patch_w, patch_h],
        "crop_origin_px": [crop_x0, crop_y0],
        "ref_head_anchor": ref_head_anchor,
        "fg_mask": {"file": "fg_mask.png", "sha256": None},
        "variants": {
            vid: {
                "emotion": vdef["emotion"],
                "blink": vdef["blink"],
                "viseme": vdef["viseme"],
                "controls": vdef["controls"],
                "file": f"patches/{vid}.png",
                "sha256": None,
            }
            for vid, vdef in presets["variants"].items()
        },
        "viseme_sequence_12fps": presets["viseme_sequence_12fps"],
    }
    (atlas_dir / "face-atlas.json").write_text(json.dumps(atlas_doc, indent=2), encoding="utf-8")
    print(f"WROTE {atlas_dir / 'face-atlas.json'}", flush=True)


if __name__ == "__main__":
    main()
