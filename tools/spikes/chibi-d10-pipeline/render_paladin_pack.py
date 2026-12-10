# NON-PRODUCTION SPIKE SCRIPT — offline asset rendering & packing only.
"""Batch-render Paladin Mash 3D interactions from Blender 5.3 blends and pack a standalone .fgopetpack."""

from __future__ import annotations

import argparse
import base64
from hashlib import sha256
from io import BytesIO
import json
import os
from pathlib import Path, PurePosixPath
import sys
import zipfile

SCRIPT_DIR = Path(__file__).resolve().parent
REPO_ROOT = SCRIPT_DIR.parents[2]
DEFAULT_BLEND_DIR = Path(os.environ["PALADIN_BLEND_DIR"]) if os.environ.get("PALADIN_BLEND_DIR") else None
DEFAULT_RENDER_DIR = Path(os.environ["PALADIN_RENDER_DIR"]) if os.environ.get("PALADIN_RENDER_DIR") else None
DEFAULT_BASE_PACK = REPO_ROOT / "artifacts" / "releases" / "external-test-20261207" / "input" / "official.mash-1.2.2.fgopetpack"
DEFAULT_OUTPUT_PACK = REPO_ROOT / "artifacts" / "releases" / "external-test-20261207" / "input" / "official.mash.paladin-1.0.0.fgopetpack"

BLEND_COLLAR = "01-Mash-Side-Collar-Grip.blend"
BLEND_WAVE = "02-Mash-Attention-Wave-R2.blend"
BLEND_TAP = "03-Mash-Tap-Response.blend"

ANCHOR_NAME = "Drag | cursor anchor at back collar"
RIG_NAME = "rig.013"

AX_IDLE = 0.014
AX_HOLD = 0.145
AZ_HOLD = 0.681

UNIFIED_CAM_LOC = (0.7267, -2.7396, 1.199)
UNIFIED_ORTHO_SCALE = 1.30


def configure_scene(scene) -> None:
    scene.render.resolution_x = 512
    scene.render.resolution_y = 512
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.image_settings.color_depth = "8"
    scene.render.film_transparent = True
    if scene.camera and scene.camera.data:
        scene.camera.data.ortho_scale = UNIFIED_ORTHO_SCALE


def set_rig_action(bpy, rig, action_name: str | None) -> None:
    if action_name is None:
        return
    act = bpy.data.actions.get(action_name)
    if act is None:
        raise RuntimeError(f"Action not found: {action_name}")
    if rig.animation_data is None:
        rig.animation_data_create()
    rig.animation_data.action = act
    slots = getattr(act, "slots", None)
    if slots:
        rig.animation_data.action_slot = slots[0]


def project_px(bpy_extras, scene, cam, world_pt):
    co = bpy_extras.object_utils.world_to_camera_view(scene, cam, world_pt)
    return [round(float(co.x) * 512.0, 1), round((1.0 - float(co.y)) * 512.0, 1)]


def bone_world_pt(rig_eval, names: list[str], use_mid: bool = False):
    for name in names:
        bone = rig_eval.pose.bones.get(name)
        if bone is not None:
            pt = (bone.head + bone.tail) * 0.5 if use_mid else bone.head
            return rig_eval.matrix_world @ pt
    return None


def sample_anchors(bpy, bpy_extras, scene, cam, deps, rig) -> dict:
    rig_eval = rig.evaluated_get(deps)
    head_pt = bone_world_pt(rig_eval, ["c_head.x", "head.x"], use_mid=True)
    hl_pt = bone_world_pt(rig_eval, ["c_hand_ik.l", "hand.l", "c_hand_fk.l"])
    hr_pt = bone_world_pt(rig_eval, ["c_hand_ik.r", "hand.r", "c_hand_fk.r"])
    frame_meta: dict = {}
    if head_pt is not None:
        frame_meta["head_anchor"] = {"center_px": project_px(bpy_extras, scene, cam, head_pt)}
    sockets = {}
    if hl_pt is not None:
        sockets["hand_socket_l"] = {"px": project_px(bpy_extras, scene, cam, hl_pt)}
    if hr_pt is not None:
        px_r = project_px(bpy_extras, scene, cam, hr_pt)
        sockets["hand_socket_r"] = {"px": px_r}
        sockets["palm_support_r"] = {"px": px_r}
    if sockets:
        frame_meta["prop_sockets"] = sockets
    return frame_meta


def render_single(bpy, bpy_extras, blend_path: Path, frame: int, out_png: Path, *,
                  action_name: str | None = None, cam_offset=(0.0, 0.0, 0.0),
                  track_anchor: bool = False, ref_anchor=(AX_IDLE, AZ_HOLD)) -> dict:
    from mathutils import Vector

    bpy.ops.wm.open_mainfile(filepath=str(blend_path))
    scene = bpy.context.scene
    configure_scene(scene)
    cam = scene.camera
    cam_base = Vector(UNIFIED_CAM_LOC)
    rig = bpy.data.objects[RIG_NAME]
    anchor = bpy.data.objects.get(ANCHOR_NAME)
    set_rig_action(bpy, rig, action_name)

    deps = bpy.context.evaluated_depsgraph_get()
    scene.frame_set(frame)
    deps.update()

    if track_anchor and anchor is not None:
        a = anchor.matrix_world.translation
        cam.location = cam_base + Vector((a.x - ref_anchor[0], 0.0, a.z - ref_anchor[1]))
    else:
        cam.location = cam_base + Vector(cam_offset)
    deps.update()

    meta = sample_anchors(bpy, bpy_extras, scene, cam, deps, rig)
    if anchor is not None:
        meta["anchor_px"] = project_px(bpy_extras, scene, cam, anchor.matrix_world.translation)
    out_png.parent.mkdir(parents=True, exist_ok=True)
    scene.render.filepath = str(out_png)
    bpy.ops.render.render(write_still=True)
    return meta


def run_preflight(blend_dir: Path, render_dir: Path) -> None:
    import bpy
    import bpy_extras.object_utils  # noqa: F401

    out_dir = render_dir / "preflight"
    cases = [
        ("sit_f001.png", blend_dir / BLEND_TAP, 1, "Mash | 01 standing_idle", (0.0, 0.0, 0.0), False),
        ("drag_lift_peak.png", blend_dir / BLEND_COLLAR, 109, None, (0.135, 0.0, 0.0), False),
        ("drag_left_swing.png", blend_dir / BLEND_COLLAR, 125, None, (0.0, 0.0, 0.0), True),
        ("wave_peak.png", blend_dir / BLEND_WAVE, 25, None, (0.0, 0.0, 0.0), False),
    ]
    report = {}
    for filename, bpath, frame, act, offset, track in cases:
        meta = render_single(
            bpy, bpy_extras, bpath, frame, out_dir / filename,
            action_name=act, cam_offset=offset, track_anchor=track,
        )
        report[filename] = meta
        print(f"PREFLIGHT {filename}: {json.dumps(meta)}", flush=True)
    (out_dir / "preflight.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


def render_sequence(bpy, bpy_extras, blend_path: Path, specs: list[dict], out_dir: Path,
                    *, action_name: str | None = None, force: bool = False) -> list[dict]:
    from mathutils import Vector

    bpy.ops.wm.open_mainfile(filepath=str(blend_path))
    scene = bpy.context.scene
    configure_scene(scene)
    cam = scene.camera
    cam_base = Vector(UNIFIED_CAM_LOC)
    rig = bpy.data.objects[RIG_NAME]
    anchor = bpy.data.objects.get(ANCHOR_NAME)
    set_rig_action(bpy, rig, action_name)
    deps = bpy.context.evaluated_depsgraph_get()

    out_dir.mkdir(parents=True, exist_ok=True)
    meta_path = out_dir / "metadata.json"
    existing_meta = {}
    if meta_path.exists() and not force:
        try:
            existing_meta = {m["index"]: m for m in json.loads(meta_path.read_text(encoding="utf-8"))}
        except Exception:
            existing_meta = {}

    frames_meta: list[dict] = []
    idx = 0
    for seg in specs:
        for bframe in seg["blender_frames"]:
            idx += 1
            png_path = out_dir / f"{idx:03d}.png"
            if png_path.exists() and idx in existing_meta and not force:
                frames_meta.append(existing_meta[idx])
                continue
            scene.frame_set(bframe)
            deps.update()
            if seg.get("track_anchor") and anchor is not None:
                a = anchor.matrix_world.translation
                cam.location = cam_base + Vector((a.x - AX_IDLE, 0.0, a.z - AZ_HOLD))
            else:
                cam.location = cam_base + Vector(seg.get("cam_offset", (0.0, 0.0, 0.0)))
            deps.update()

            fmeta = sample_anchors(bpy, bpy_extras, scene, cam, deps, rig)
            fmeta["index"] = idx
            fmeta["blender_frame"] = bframe
            fmeta["file"] = png_path.name
            scene.render.filepath = str(png_path)
            bpy.ops.render.render(write_still=True)
            frames_meta.append(fmeta)
            meta_path.write_text(json.dumps(frames_meta, indent=2), encoding="utf-8")
    meta_path.write_text(json.dumps(frames_meta, indent=2), encoding="utf-8")
    return frames_meta


def run_render_all(blend_dir: Path, render_dir: Path, force: bool) -> None:
    import bpy
    import bpy_extras.object_utils  # noqa: F401

    clips_dir = render_dir / "clips"

    # 1. sit: standing idle F1..57 step 2 (29 frames)
    render_sequence(
        bpy, bpy_extras, blend_dir / BLEND_TAP,
        [{"blender_frames": list(range(1, 58, 2))}],
        clips_dir / "sit", action_name="Mash | 01 standing_idle", force=force,
    )
    print("RENDERED sit", flush=True)

    # 2. drag-land: 01 default action (83 frames total)
    drag_specs = [
        {"blender_frames": list(range(97, 110, 2)), "cam_offset": (0.135, 0.0, 0.0)},   # lift: 1..7 (7f)
        {"blender_frames": list(range(109, 116, 2)), "cam_offset": (0.131, 0.0, 0.0)},  # hold: 8..11 (4f)
        {"blender_frames": list(range(73, 96, 2)), "cam_offset": (0.135, 0.0, 0.0)},    # land: 12..23 (12f)
        {"blender_frames": list(range(117, 146, 2)), "track_anchor": True},              # drag_left: 24..38 (15f)
        {"blender_frames": list(range(165, 194, 2)), "track_anchor": True},              # drag_right: 39..53 (15f)
        {"blender_frames": list(range(213, 242, 2)), "track_anchor": True},              # drag_up: 54..68 (15f)
        {"blender_frames": list(range(261, 290, 2)), "track_anchor": True},              # drag_down: 69..83 (15f)
    ]
    render_sequence(bpy, bpy_extras, blend_dir / BLEND_COLLAR, drag_specs, clips_dir / "drag-land", force=force)
    print("RENDERED drag-land", flush=True)

    # 3. greeting: 02 default action (44 frames total)
    wave_specs = [
        {"blender_frames": list(range(9, 20, 2))},    # entry: 1..6 (6f)
        {"blender_frames": list(range(21, 36, 2))},   # loop: 7..14 (8f)
        {"blender_frames": list(range(37, 62, 2))},   # ack: 15..27 (13f)
        {"blender_frames": list(range(137, 170, 2))}, # exit: 28..44 (17f)
    ]
    render_sequence(bpy, bpy_extras, blend_dir / BLEND_WAVE, wave_specs, clips_dir / "greeting", force=force)
    print("RENDERED greeting", flush=True)

    # 4. react_touch: 03 default action F9..59 step 2 (26 frames)
    render_sequence(
        bpy, bpy_extras, blend_dir / BLEND_TAP,
        [{"blender_frames": list(range(9, 60, 2))}],
        clips_dir / "react_touch", force=force,
    )
    print("RENDERED react_touch", flush=True)

    # 5. run (& walk-drawer reuse): walk_cycle F1..33 step 2 (17 frames)
    render_sequence(
        bpy, bpy_extras, blend_dir / BLEND_TAP,
        [{"blender_frames": list(range(1, 34, 2))}],
        clips_dir / "run", action_name="Mash | 02 walk_cycle", force=force,
    )
    print("RENDERED run", flush=True)

    # 6. write: Chibi | 11 seated_read_page_turn F1..131 step 2 (66 frames)
    render_sequence(
        bpy, bpy_extras, blend_dir / BLEND_TAP,
        [{"blender_frames": list(range(1, 132, 2))}],
        clips_dir / "write", action_name="Chibi | 11 seated_read_page_turn", force=force,
    )
    print("RENDERED write", flush=True)

    # 7. sleep (& thinking reuse): Mash | 04 sitting_idle F1..77 step 2 (39 frames)
    render_sequence(
        bpy, bpy_extras, blend_dir / BLEND_TAP,
        [{"blender_frames": list(range(1, 78, 2))}],
        clips_dir / "sleep", action_name="Mash | 04 sitting_idle", force=force,
    )
    print("RENDERED sleep", flush=True)


def data_uri(mime: str, payload: bytes) -> str:
    return f"data:{mime};base64," + base64.b64encode(payload).decode("ascii")


def encode_clip_frames(clip_dir: Path, segments: dict, clip_id: str) -> tuple[dict, dict[str, str]]:
    from PIL import Image

    meta = json.loads((clip_dir / "metadata.json").read_text(encoding="utf-8"))
    frames_out = []
    uri_map = {}
    for i, m in enumerate(meta, start=1):
        png_path = clip_dir / m["file"]
        with Image.open(png_path) as rgba, BytesIO() as out:
            rgba.save(out, format="WEBP", lossless=True, method=6)
            webp_bytes = out.getvalue()
        if webp_bytes[:4] != b"RIFF" or webp_bytes[8:16] != b"WEBPVP8L":
            raise ValueError(f"Non-VP8L WebP generated for {clip_id} frame {i}")
        uri_map[str(i)] = data_uri("image/webp", webp_bytes)
        entry = {"index": i}
        if "head_anchor" in m:
            entry["head_anchor"] = m["head_anchor"]
        if "prop_sockets" in m:
            entry["prop_sockets"] = m["prop_sockets"]
        frames_out.append(entry)

    clip_doc = {
        "schema": "chibi-clip/2",
        "clip": clip_id,
        "status": "rendered",
        "output": {"fps": 12, "frame_count": len(frames_out), "width": 512, "height": 512},
        "face_overlay": {"enabled": False, "mode": "baked", "eligible_segments": []},
        "segments": segments,
        "frames": frames_out,
    }
    return clip_doc, uri_map


def run_pack(base_pack: Path, render_dir: Path, output_pack: Path) -> None:
    from PIL import Image

    clips_dir = render_dir / "clips"
    clip_specs = [
        ("sit", "sit", {"loop": {"start_frame": 1, "end_frame": 29, "playback": "loop"}}),
        ("drag-land", "drag-land", {
            "lift": {"start_frame": 1, "end_frame": 7, "playback": "once"},
            "hold": {"start_frame": 8, "end_frame": 11, "playback": "loop"},
            "land": {"start_frame": 12, "end_frame": 23, "playback": "once"},
            "drag_left": {"start_frame": 24, "end_frame": 38, "playback": "once"},
            "drag_right": {"start_frame": 39, "end_frame": 53, "playback": "once"},
            "drag_up": {"start_frame": 54, "end_frame": 68, "playback": "once"},
            "drag_down": {"start_frame": 69, "end_frame": 83, "playback": "once"},
        }),
        ("greeting", "greeting", {
            "entry": {"start_frame": 1, "end_frame": 6, "playback": "once"},
            "loop": {"start_frame": 7, "end_frame": 14, "playback": "loop"},
            "ack": {"start_frame": 15, "end_frame": 27, "playback": "once"},
            "exit": {"start_frame": 28, "end_frame": 44, "playback": "once"},
        }),
        ("react_touch", "react_touch", {"once": {"start_frame": 1, "end_frame": 26, "playback": "once"}}),
        ("run", "run", {"loop": {"start_frame": 1, "end_frame": 17, "playback": "loop"}}),
        ("walk-drawer", "run", {"walk_loop": {"start_frame": 1, "end_frame": 17, "playback": "loop"}}),
        ("write", "write", {"loop": {"start_frame": 1, "end_frame": 66, "playback": "loop"}}),
        ("sleep", "sleep", {"loop": {"start_frame": 1, "end_frame": 39, "playback": "loop"}}),
        ("thinking", "sleep", {"loop": {"start_frame": 1, "end_frame": 39, "playback": "loop"}}),
    ]

    clips_doc = {}
    clip_uris = {}
    for clip_id, src_folder, segs in clip_specs:
        doc, uris = encode_clip_frames(clips_dir / src_folder, segs, clip_id)
        clips_doc[clip_id] = doc
        clip_uris[clip_id] = uris
        raw_mb = sum(len(v) for v in uris.values()) / (1024 * 1024)
        print(f"ENCODED {clip_id} (from {src_folder}): {len(uris)} frames, ~{raw_mb:.2f} MB b64", flush=True)

    with zipfile.ZipFile(base_pack) as orig:
        orig_manifest = json.loads(orig.read("package.json"))
        orig_chibi = json.loads(orig.read(orig_manifest["stage"]["chibi"]["path"]))
        stickers_meta = []
        sticker_bytes: dict[str, bytes] = {}
        for st in orig_manifest["stage"]["stickers"]:
            p = st["image"]["path"]
            raw = orig.read(p)
            sticker_bytes[p] = raw
            stickers_meta.append({
                "id": st["id"],
                "label": st["label"],
                "intent": st["intent"],
                "image": {"path": p, "sha256": sha256(raw).hexdigest()},
            })

    stage_bytes = json.dumps({
        "clips": clips_doc,
        "clipPngUris": clip_uris,
        "faceAtlas": orig_chibi["faceAtlas"],
        "fgMaskUri": orig_chibi["fgMaskUri"],
        "facePatchUris": orig_chibi["facePatchUris"],
        "propUris": orig_chibi["propUris"],
    }, ensure_ascii=False, separators=(",", ":")).encode("utf-8")

    print(f"stage/chibi.json bytes: {len(stage_bytes)} ({len(stage_bytes)/(1024*1024):.2f} MB)", flush=True)
    if len(stage_bytes) > 64 * 1024 * 1024:
        raise ValueError(f"stage/chibi.json exceeds 64 MB cap: {len(stage_bytes)}")

    body_png = (clips_dir / "sit" / "001.png").read_bytes()
    with BytesIO() as buf:
        Image.new("RGBA", (64, 64), (0, 0, 0, 0)).save(buf, format="PNG")
        blank_expr_png = buf.getvalue()

    expr_names = ["expr_ordinary", "expr_happy", "expr_shy", "expr_troubled", "expr_surprised"]
    assets_list = [{
        "type": "body",
        "stable_id": "full_body",
        "path": "body.png",
        "sha256": "sha256:" + sha256(body_png).hexdigest(),
    }]
    for ename in expr_names:
        assets_list.append({
            "type": "expression",
            "stable_id": ename,
            "path": f"{ename}.png",
            "sha256": "sha256:" + sha256(blank_expr_png).hexdigest(),
        })

    appearance_bytes = json.dumps({
        "schema_version": 3,
        "appearance_id": "paladin",
        "assets": assets_list,
        "composition": {
            "body_id": "full_body",
            "default_expression_id": "expr_ordinary",
            "overlay_offset": {"x": 0, "y": 0},
            "overlay_size": {"width": 64, "height": 64},
            "panel_anchor": {"x": 256, "y": 128},
            "default_scale": 0.75,
        },
        "expression_semantics": {
            "neutral": "expr_ordinary",
            "happy": "expr_happy",
            "excited": "expr_happy",
            "shy": "expr_shy",
            "concerned": "expr_troubled",
            "sad": "expr_troubled",
            "surprised": "expr_surprised",
            "angry": "expr_troubled",
        },
        "fallback": {
            "happy": "neutral",
            "excited": "neutral",
            "shy": "neutral",
            "concerned": "neutral",
            "sad": "neutral",
            "surprised": "neutral",
            "angry": "neutral",
        },
    }, ensure_ascii=False, indent=2).encode("utf-8")

    entries: dict[str, bytes] = {
        "appearances/paladin/appearance.json": appearance_bytes,
        "appearances/paladin/body.png": body_png,
        "preview.png": body_png,
        "stage/chibi.json": stage_bytes,
    }
    for ename in expr_names:
        entries[f"appearances/paladin/{ename}.png"] = blank_expr_png
    entries.update(sticker_bytes)

    manifest = {
        "schema_version": 1,
        "package_id": "official.mash.paladin",
        "package_version": "1.0.0",
        "servant_id": "mash_kyrielight",
        "display_name": "玛修（帕拉丁）",
        "publisher": "FGO Pet Local Test",
        "min_app_version": "0.1.0",
        "capabilities": ["art.v3"],
        "preview_path": "preview.png",
        "appearances": [{"appearance_id": "paladin", "manifest_path": "appearances/paladin/appearance.json"}],
        "settings": [],
        "stage": {
            "actions": orig_manifest["stage"]["actions"],
            "emotions": orig_manifest["stage"]["emotions"],
            "stickers": stickers_meta,
            "chibi": {"path": "stage/chibi.json", "sha256": sha256(stage_bytes).hexdigest()},
        },
        "files": sorted(entries.keys()),
    }

    output_pack.parent.mkdir(parents=True, exist_ok=True)
    tmp_pack = output_pack.with_suffix(".fgopetpack.tmp")
    with zipfile.ZipFile(tmp_pack, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        zf.writestr("package.json", json.dumps(manifest, ensure_ascii=False, indent=2))
        for fname in manifest["files"]:
            rel = PurePosixPath(fname)
            if rel.is_absolute() or ".." in rel.parts or "\\" in fname or ":" in fname:
                raise ValueError(f"Unsafe path: {fname}")
            zf.writestr(fname, entries[fname])
    with zipfile.ZipFile(tmp_pack) as chk:
        if chk.testzip() is not None:
            raise ValueError("ZIP CRC check failed")
    tmp_pack.replace(output_pack)
    print(f"BUILT {output_pack} ({output_pack.stat().st_size} bytes)", flush=True)


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    parser = argparse.ArgumentParser()
    parser.add_argument("--preflight", action="store_true")
    parser.add_argument("--render-all", action="store_true")
    parser.add_argument("--pack", action="store_true")
    parser.add_argument("--force", action="store_true")
    parser.add_argument("--blend-dir", type=Path, default=DEFAULT_BLEND_DIR)
    parser.add_argument("--render-dir", type=Path, default=DEFAULT_RENDER_DIR)
    parser.add_argument("--base-pack", type=Path, default=DEFAULT_BASE_PACK)
    parser.add_argument("--output-pack", type=Path, default=DEFAULT_OUTPUT_PACK)
    return parser.parse_args(argv)


if __name__ == "__main__":
    args = parse_args()
    if (args.preflight or args.render_all) and (args.blend_dir is None or args.render_dir is None):
        raise SystemExit("Pass --blend-dir and --render-dir (or set PALADIN_BLEND_DIR / PALADIN_RENDER_DIR).")
    if args.pack and args.render_dir is None:
        raise SystemExit("Pass --render-dir (or set PALADIN_RENDER_DIR).")
    if args.preflight:
        run_preflight(args.blend_dir, args.render_dir)
    if args.render_all:
        run_render_all(args.blend_dir, args.render_dir, force=args.force)
    if args.pack:
        run_pack(args.base_pack, args.render_dir, args.output_pack)
