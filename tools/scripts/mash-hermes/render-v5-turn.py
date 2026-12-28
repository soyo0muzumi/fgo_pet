"""Offline Blender render for the V5 fitted rig. Never save to the source project.

Run on Mash-V5-Idle-Fit-R4.blend in background mode with -- 864 <output>.
The trusted local motion workspace supplies the same plate and UV exporter as idle.
"""
import hashlib
import json
import math
import sys
from pathlib import Path

import bpy
from bpy_extras.object_utils import world_to_camera_view


dest = Path(sys.argv[-1]).resolve()
dest.mkdir(exist_ok=False)
project = Path(bpy.data.filepath).resolve()
library = project.parent / "Face-Layers-Preview-01/work/plates.py"
if (hashlib.sha256(project.read_bytes()).hexdigest() !=
        "c69ae57bd813e647b271f4ab6ee41ada96e77b2a3fbbdbae500f00b475fe9df5" or
        hashlib.sha256(library.read_bytes()).hexdigest() !=
        "6a1005de0bb3779258a148aaae969eb4dc36ce39193b8dc3c5ca16a0e8ce183e"):
    raise ValueError("Expected the fitted R4 workspace")

# Keep setup logs outside the original art workspace.
original_open = Path.open
def local_open(p, *args, **kwargs):
    return original_open(dest / p.name if p.name == "preview.jsonl" else p, *args, **kwargs)

Path.open = local_open
try:
    __file__ = str(library)
    exec(compile(library.read_text(encoding="utf8").split("try:launch()")[0],
                 library.name, "exec"), globals())
finally:
    Path.open = original_open


def log_turn(stage, **fields):
    with (dest / "preview.jsonl").open("a", encoding="utf8") as stream:
        print(json.dumps(dict(at=time.time(), job="turn", stage=stage, **fields)), file=stream)


def point(name):
    p = world_to_camera_view(s, s.camera, P[name].head)
    return [round(p.x * 864, 3), round((1-p.y) * 720, 3)]


# The fitted ankle solver keeps the supporting boot down. The other foot
# pivots into the new stance with a small lift, then takes the weight.
rest_ankles = ankles.copy()
assignPose(0)
def turn_pose(progress, returning):
    global placement, transfer, neckAngles, chestAngles
    def weight(a, end):
        return 1-fade(progress, a, end) if returning else fade(progress, a, end)

    lead = weight(0, .74)
    shoulders = weight(.04, .93)
    hips = weight(.08, 1)
    bend = math.sin(math.pi*progress)**2
    pelvis = spin(0, 0, 25*(1-hips))
    chest = spin(.7*bend, -.44*bend, 13*(1-shoulders))
    skull = spin(1.1*bend, .28*bend, 4*(1-lead))
    origin = v((0, 0, 253.6))
    center = origin + v((0, 0, -3.6*bend))
    placement = lambda _: (center, pelvis, chest, skull, pelvis)
    neckAngles = lambda _: (1.1*bend, 0, 4*(1-lead))
    chestAngles = lambda _: (0, 0, 13*(1-shoulders))
    transfer = lambda _: (0, 0, 0, bend)
    for side in "rl":
        first = (side == "r") != returning
        q = weight(0, .64) if first else weight(.36, 1)
        foot_turn = spin(0, 0, -25*q)
        bone, target, upper, lower, qa, qb, qc = rest_ankles[side]
        pos_foot = origin + foot_turn @ (target-origin) + v((0, 0, 6*math.sin(math.pi*q)))
        ankles[side] = (bone, pos_foot, foot_turn@upper, foot_turn@lower,
                         foot_turn@qa, foot_turn@qb, foot_turn@qc)
    camera(0, 7*(1-hips), U, 0, Z, W)
    body(0)
    return {name:point(name) for name in ("hand.r", "hand.l", "foot.r", "foot.l", head)}


def render(index, progress, returning):
    stem = dest / f"{index:04d}"
    joints = turn_pose(progress, returning)
    path = stem.with_suffix(".exr")
    s.render.filepath = str(path)
    s.render.image_settings.media_type = "MULTI_LAYER_IMAGE"
    s.render.image_settings.file_format = "OPEN_EXR_MULTILAYER"
    s.render.image_settings.color_depth = "32"
    s.render.image_settings.exr_codec = "NONE"
    bpy.ops.render.render(write_still=True)
    s.render.image_settings.media_type = "IMAGE"
    s.render.image_settings.file_format = "PNG"
    s.render.image_settings.color_mode = "RGBA"
    s.render.image_settings.color_depth = "8"
    bpy.data.images["Render Result"].save_render(str(stem.with_suffix(".png")), scene=s)
    portrait(path)
    stem.with_suffix(".json").write_text(json.dumps(joints), encoding="utf8")
    log_turn("frame", frame=index, returning=returning)


bg.hide_render = True
s.render.film_transparent = True
s.render.use_compositing = False
s.view_settings.view_transform = "Standard"
s.view_settings.look = "None"
# Double the pose sampling density at the same 24 fps. The adjacent clips
# already supply both endpoints, so only render the interior poses.
front, back = 15, 19
log_turn("dispatch", count=front+back)
for returning, start, count in ((False, 0, front), (True, front, back)):
    for i in range(count):
        render(start+i, (i+1)/(count+1), returning)
(dest / "timing.json").write_text(json.dumps(dict(front=front, back=back, fps=24)), encoding="utf8")
log_turn("complete", count=front+back)
