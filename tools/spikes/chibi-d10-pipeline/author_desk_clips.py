"""Author five desk gestures on copies of the existing Mash L3 rig."""

import argparse
import math
from pathlib import Path
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, str(Path(__file__).resolve().parent))
import d10_common as common


# Targets are armature/world position in metres. Angles are relative to the approved pose.
MOTIONS = {
    "holding_letter": (40, 44, [
        (1, None, None, (0, 0, 0), 0.0),
        (11, (.099, -.105, .327), (-.102, -.105, .321), (4, -2, 0), .12),
        (22, (.100, -.101, .335), (-.099, -.101, .330), (6, -2, -1), .18),
        (34, (.099, -.105, .327), (-.102, -.105, .321), (4, -2, 0), .12),
        (44, None, None, (0, 0, 0), 0.0),
    ]),
    "pending_cue": (40, 40, [
        (1, None, None, (0, 0, 0), 0.0),
        (9, (.077, -.061, .257), (-.112, -.091, .326), (-3, 0, 3), .16),
        (19, (.079, -.066, .262), (-.105, -.109, .339), (-5, 2, 6), .30),
        (32, (.077, -.061, .257), (-.112, -.091, .326), (-3, 0, 3), .16),
        (40, None, None, (0, 0, 0), 0.0),
    ]),
    "catch": (1, 38, [
        (1, None, None, (0, 0, 0), 0.0),
        (7, (.135, -.099, .405), (-.145, -.099, .415), (-5, 0, 0), .28),
        (13, (.139, -.105, .410), (-.137, -.105, .419), (-7, 2, 2), .32),
        (18, (.135, -.099, .405), (-.145, -.099, .415), (-5, 0, 0), .28),
        (21, (.097, -.130, .356), (-.095, -.132, .358), (10, 0, 0), .36),
        (26, (.107, -.113, .379), (-.105, -.115, .381), (2, -1, -1), .22),
        (32, (.110, -.110, .349), (-.109, -.112, .345), (6, 0, 0), .14),
        (38, None, None, (0, 0, 0), 0.0),
    ]),
    "react_touch": (40, 18, [
        (1, None, None, (0, 0, 0), 0.0),
        (4, (.095, -.059, .275), (-.070, -.033, .260), (8, -7, 8), .85),
        (7, (.085, -.044, .267), (-.075, -.035, .253), (-4, -9, 6), .55),
        (11, (.081, -.040, .262), (-.074, -.032, .250), (1, -6, 3), .25),
        (18, None, None, (0, 0, 0), 0.0),
    ]),
    "thinking": (40, 36, [
        (1, None, None, (0, 0, 0), 0.0),
        (8, (.078, -.040, .251), (-.104, -.085, .369), (6, 1, -6), .28),
        (15, (.083, -.044, .254), (-.102, -.080, .374), (9, 2, -8), .42),
        (24, (.077, -.041, .252), (-.106, -.088, .372), (4, 4, -4), .22),
        (36, None, None, (0, 0, 0), 0.0),
    ]),
}


def author(source, folder, name, recipe):
    pose_frame, frames, keys = recipe
    bpy.ops.wm.open_mainfile(filepath=str(source))
    scene = common.find_review_scene(bpy)
    bpy.context.window.scene = scene
    scene.frame_set(pose_frame)
    rig = common.find_armature(scene)
    bones = rig.pose.bones
    transforms = {bone.name: bone.matrix_basis.copy() for bone in bones}
    controls = {key: rig[key] for key in ("blink.L", "blink.R", "face_plate", "look_x", "mouth_open")}
    inverse_rig = rig.matrix_world.inverted()
    # The sit Action also animates the tailored skirt on its own shape-key datablock.
    # Freeze its evaluated drape before changing the copied scene's time range.
    animated_shapes = {obj.data.shape_keys for obj in scene.objects if obj.type == "MESH"
                       and obj.data.shape_keys and obj.data.shape_keys.animation_data
                       and obj.data.shape_keys.animation_data.action}
    for shapes in animated_shapes:
        values = [(key, key.value) for key in shapes.key_blocks]
        shapes.animation_data.action = None
        for key, value in values:
            key.value = value
    if rig.animation_data is not None:
        rig.animation_data.action = None
    for name_bone, transform in transforms.items():
        bones[name_bone].matrix_basis = transform
    base_head = bones["Head pivot"].rotation_euler.copy()
    face_plate = 2 if name == "thinking" else 0
    scene.render.fps = 12
    scene.frame_start, scene.frame_end = 1, frames
    for f, left, right, angles, expression in keys:
        for side, target in (("L", left), ("R", right)):
            hand = bones[f"Hand IK.{side}"]
            hand.matrix_basis = transforms[hand.name]
            if target is not None:
                bpy.context.view_layer.update()
                matrix = hand.matrix.copy()
                matrix.translation = inverse_rig @ Vector(target)
                hand.matrix = matrix
            hand.keyframe_insert("location", frame=f)
        head = bones["Head pivot"]
        head.rotation_euler = tuple(base_head[i] + math.radians(value) for i, value in enumerate(angles))
        head.keyframe_insert("rotation_euler", frame=f)
        for key, value in controls.items():
            rig[key] = value
        rig["face_plate"] = face_plate
        rig["blink.L"] = rig["blink.R"] = expression * (1 if name == "react_touch" else .25)
        rig["look_x"] = -.25 if name == "thinking" else 0.0
        rig["mouth_open"] = expression * .3 if name in {"react_touch", "catch"} else 0.0
        for key in controls:
            rig.keyframe_insert(f'["{key}"]', frame=f)

    for layer in rig.animation_data.action.layers:
        for strip in layer.strips:
            for bag in strip.channelbags:
                for curve in bag.fcurves:
                    for point in curve.keyframe_points:
                        point.handle_left_type = point.handle_right_type = "AUTO_CLAMPED"
    rig.animation_data.action.name = f"Stage R4 · {name}"
    scene.frame_set(1)
    bpy.ops.file.pack_all()
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(folder / f"{name}.blend"), compress=True)
    print(f"AUTHORED {name}: {len(keys)} authored poses, {frames} output frames", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    args = parser.parse_args(sys.argv[sys.argv.index("--") + 1:])
    args.output_dir.mkdir(parents=True, exist_ok=True)
    for clip_name, motion in MOTIONS.items():
        author(args.source, args.output_dir, clip_name, motion)
