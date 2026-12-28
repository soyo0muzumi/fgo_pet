"""Offline R4 transparent plates. Blender -b <fitted R4> -P ... -- 864 <job> <output>.

Use the approved poses and the matching, already measured UV passes. Never save
the Blender source or load executable data from a character package.
"""
from pathlib import Path
import hashlib
import json
import sys
import time

import bpy
from bpy_extras.object_utils import world_to_camera_view


def verify(path, expected):
    if hashlib.sha256(path.read_bytes()).hexdigest() != expected:
        raise ValueError(f"Unexpected fitted source: {path.name}")


project = Path(bpy.data.filepath).resolve()
verify(project, "c69ae57bd813e647b271f4ab6ee41ada96e77b2a3fbbdbae500f00b475fe9df5")
root = project.parent
width, job, output = sys.argv[sys.argv.index("--")+1:]
if width != "864":
    raise ValueError("UV passes require 864px plates")
edge = job == "letter-edge"
library, signature, indices = {
    "standing": ("Face-Layers-Preview-01/work/plates.py",
                 "6a1005de0bb3779258a148aaae969eb4dc36ce39193b8dc3c5ca16a0e8ce183e", range(96, 384)),
    "think": ("Think-Preview-02/work/express.py",
              "6d46d0e3a451a43b2fb6a1a736ab38cab43d6c3f07c4470374638ce5645302ee", range(192)),
    "letter": ("Letter-Preview-01/work/letter.py",
               "415962cdf1c4dd572e0eda2c8970ea69753574c322bb470f89682d7d30e41e14", range(240)),
    "tired": ("Focus-Rest-Preview-01/work/sessions.py",
              "085a80d322e17952884ad72326e6659a3d98de577a8feb2a515638ad8d733e41", range(240, 480)),
    "rest": ("Rest-Preview-02/work/common.py",
             "9fbaef5b0bbf2e48f56cc22a0930b32289eb3c59e1e6951efd5806899841c25b", range(480)),
    "stretch": ("Stretch-Tidy-Preview-01/work/gestures.py",
                "e7a5a2906656cec8c0794c2536d0f320348b431dd2fb957f9d1123a54c2003e5", range(240)),
}["letter" if edge else job]
source = root / library
verify(source, signature)
if job == "tired":
    verify(source.with_name("console.py"), "52b126bf94f0c8e00b5d3e6abf67e12963e455c860ea356341937f6b9dd05800")
if job == "rest":
    rig = root / "Rest-Preview-01/work"
    scripts = ("rigbase", "choreo", "score", "reach", "studio", "backdrop", "checks")
    if hashlib.sha256(b"".join((rig/f"{name}.py").read_bytes() for name in scripts)).hexdigest() != (
            "f947eaae28a8e2620a07b872a1d27bba3da6aa2071f067696c8438ca66911843"):
        raise ValueError("Unexpected sleeping rig")
    revised = root / "Rest-Preview-03/work"
    verify(revised/"curves.py", "eb69baacc33bfd5ae6f4110e2846e7bc72089a780dbc93d765a5633727bf17ea")
    verify(revised/"chosen.npz", "0abaf351ee847bb711a996620e45e783b73c19a77f5ba448f1267d2f618e7c8c")
    verify(source.with_name("drape-v18.npz"), "389a29cb5bb1e1955a5232aff95cf9f35377de703b969714c9dfb43f8aeefa38")
if job in ("letter", "letter-edge"):
    verify(source.with_name("prop.py"), "09e20f5f0184526a58bd98a650bdd987820498e12b7823cb880a023232a7ddba")
    if edge:
        indices = [*range(12), *range(228,240)]
dest = Path(output).resolve() / job
dest.mkdir(parents=True, exist_ok=True)


def log(phase, **fields):
    with (dest/"render.jsonl").open("a", encoding="utf8") as stream:
        print(json.dumps(dict(time=time.time(), job=job, phase=phase, **fields)), file=stream)


def rest_pose(scope):
    """Replay V2's panel corrections and the V3 subdivided waist at original time."""
    import bmesh
    import numpy as np
    panels = np.load(source.with_name("drape-v18.npz"))
    folds = np.load(revised/"chosen.npz")
    scope.update(data=folds, baseTri=scope["tri"], tri=folds["fulltri"], bmesh=bmesh)
    code = (revised/"curves.py").read_text(encoding="utf8")
    exec(code[code.index("def detailed_mesh"):code.index("def execute")], scope)
    base, detailed = scope["mesh"], scope["detailed_mesh"]()
    fixes = {int(t): (take, idx) for take in (panels, folds) for idx, t in enumerate(take["times"])}
    extra = folds["extra"]
    inv = scope["inv"]

    def pose(t):
        _, points = scope["original_frame"](t)
        mesh = base
        if t in fixes:
            take, idx = fixes[t]
            ids = take["ids"]
            if np.max(abs(points[ids]-take["orig"][idx])) >= 1e-5:
                raise ValueError(f"Unexpected panel pose {t}")
            points[ids] += take["delta"][idx]
            if take is folds:
                mesh = detailed
                points = np.vstack((points, extra[idx]))
            mesh.vertices.foreach_set("co", np.asarray(points@inv[:3,:3].T+inv[:3,3], np.float32).ravel())
            mesh.update()
        scope["copy"].data = mesh
        scope["tick"]()

    return pose


def render():
    scope = dict(__file__=str(source), __name__="offline_daily")
    code = source.read_text(encoding="utf8").rsplit("\ntry:run()", 1)[0].split("try:launch()")[0]
    original_open = Path.open
    def local_open(path, *args, **kwargs):
        return original_open(dest/path.name if path.name == "preview.jsonl" else path, *args, **kwargs)
    Path.open = local_open
    try:
        exec(compile(code, source.name, "exec"), scope)
    finally:
        Path.open = original_open
    paint = scope["nt" if job == "rest" else "paint"]
    skin = paint.nodes["Mix (Legacy).034"]
    for socket, value in [(skin.inputs[0], 0.), (skin.inputs[1], (1., .81484658, .73046076, 1.))]:
        for link in list(socket.links):
            paint.links.remove(link)
        socket.default_value = value
    scope["bg"].hide_render = True
    if edge:
        # Same evaluated pose on both passes. Fade only the rack and envelope.
        for prop in ("holder", "mail"):
            for item in scope[prop].children_recursive:
                item.hide_render = True
    scene = scope["s"]
    render_settings = scene.render
    render_settings.film_transparent = True
    render_settings.use_compositing = False
    settings = render_settings.image_settings
    settings.media_type = "IMAGE"
    settings.file_format = "PNG"
    settings.color_mode = "RGBA"
    settings.color_depth = "8"
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    if (render_settings.resolution_x, render_settings.resolution_y, render_settings.resolution_percentage) != (864, 720, 100):
        raise ValueError("Unexpected projection")
    pose = scope["pose" if job == "standing" else "body"]
    if job == "rest":
        pose = rest_pose(scope)
    for i in indices:
        frame = dest / f"{i:04d}.png"
        joints = frame.with_suffix(".json")
        if frame.is_file() and joints.is_file():
            continue
        pose(i)
        if job == "rest" and (131 <= i <= 143 or 396 <= i <= 401):
            # V3 crossfades just the small fold patch between two same-time takes.
            scope["copy"].data = scope["mesh"]
            scope["original_frame"](i)
            render_settings.filepath = str(dest/f"fold-{i:04d}.png")
            bpy.ops.render.render(write_still=True)
            pose(i)
        render_settings.filepath = str(frame)
        bpy.ops.render.render(write_still=True)
        points = {}
        for name in ("hand.r", "hand.l", "foot.r", "foot.l", scope["head"]):
            p = world_to_camera_view(scene, scene.camera, scope["P"][name].head)
            points[name] = [round(p.x*864, 3), round((1-p.y)*720, 3)]
        joints.write_text(json.dumps(points), encoding="utf8")
        log("frame", frame=i, result="ok")


log("dispatch", count=len(indices))
try:
    render()
except Exception as exc:
    log("exit", result="failed", code=type(exc).__name__)
    raise
log("exit", result="ok")
