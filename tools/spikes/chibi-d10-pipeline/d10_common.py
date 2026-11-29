"""Shared non-production spike helpers for chibi-camera/1 and chibi-clip/2."""

from __future__ import annotations

import json
import math
import pathlib
from typing import Any


def load_camera_spec(pipeline_dir: pathlib.Path) -> dict[str, Any]:
    return json.loads((pipeline_dir / "camera-spec.json").read_text(encoding="utf-8"))


def load_catalog(pipeline_dir: pathlib.Path) -> dict[str, Any]:
    return json.loads((pipeline_dir / "clips-catalog.json").read_text(encoding="utf-8"))


def build_source_frames(source_fps: int, source_start: int, source_end: int, output_fps: int = 12) -> list[int]:
    step = max(1, source_fps // output_fps)
    frames = list(range(source_start, source_end + 1, step))
    if frames[-1] != source_end:
        frames[-1] = source_end
    return frames


def get_pilot_indices(frame_count: int) -> list[int]:
    return sorted({0, frame_count // 2, frame_count - 1})


SOCKET_BONE_MAP: dict[str, str] = {
    "hand_socket_l": "Hand socket.L",
    "hand_socket_r": "Hand socket.R",
    "palm_support_l": "Palm support.L",
    "palm_support_r": "Palm support.R",
    "drawer_grip_l": "Drawer grip.L",
    "drawer_grip_r": "Drawer grip.R",
    "sole_l": "Sole.L",
    "sole_r": "Sole.R",
}


# --- Blender-only runtime helpers (imported lazily when running inside bpy) ---


def find_review_scene(bpy: Any) -> Any:
    return next(s for s in bpy.data.scenes if s.name.startswith("02"))


def find_armature(scene: Any) -> Any:
    return next(o for o in scene.objects if o.type == "ARMATURE")


def hide_proxy_objects(scene: Any, prefixes: list[str]) -> None:
    tup = tuple(prefixes)
    for obj in scene.objects:
        if obj.name.startswith(tup):
            obj.hide_render = True


def ensure_runtime_camera(bpy: Any, scene: Any, spec: dict[str, Any]) -> Any:
    cam_name = "D10_UNIFIED_CAM"
    cam_obj = bpy.data.objects.get(cam_name)
    if cam_obj is None or cam_obj.type != "CAMERA":
        cam_data = bpy.data.cameras.new(cam_name)
        cam_obj = bpy.data.objects.new(cam_name, cam_data)
        scene.collection.objects.link(cam_obj)
    cam_obj.animation_data_clear()
    cam_obj.data.type = spec["projection"]
    cam_obj.data.ortho_scale = float(spec["ortho_scale"])
    cam_obj.data.clip_start = 0.05
    cam_obj.data.clip_end = 50.0
    scene.camera = cam_obj
    res_x, res_y = spec["render_resolution"]
    scene.render.resolution_x = int(res_x)
    scene.render.resolution_y = int(res_y)
    scene.render.resolution_percentage = 100
    return cam_obj


def compute_anchor(rig: Any, tracking_mode: str, spec: dict[str, Any], Vector: Any) -> Any:
    root_w = rig.matrix_world @ rig.pose.bones["Root"].head
    if tracking_mode == "root_xyz":
        return Vector((root_w.x, root_w.y, root_w.z - float(spec["root_rest_z_m"])))
    if tracking_mode == "root_xy":
        return Vector((root_w.x, root_w.y, 0.0))
    raise ValueError(f"Unsupported tracking_mode: {tracking_mode}")


def position_camera(cam: Any, anchor: Any, direction: str, spec: dict[str, Any], Vector: Any) -> None:
    target = anchor + Vector((0.0, 0.0, float(spec["target_z_m"])))
    offset = Vector(spec["directions"][direction]["camera_offset_m"])
    cam.location = target + offset
    cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()


def project_point_px(
    world_to_camera_view: Any,
    scene: Any,
    cam: Any,
    world_pt: Any,
    out_res: int = 512,
) -> tuple[list[float], float]:
    co = world_to_camera_view(scene, cam, world_pt)
    px = [round(float(co.x) * out_res, 2), round((1.0 - float(co.y)) * out_res, 2)]
    return px, round(float(co.z), 5)


def compute_head_anchor(
    world_to_camera_view: Any,
    scene: Any,
    cam: Any,
    rig: Any,
    out_res: int = 512,
) -> dict[str, Any]:
    eye_l_w = rig.matrix_world @ rig.pose.bones["Eye socket.L"].head
    eye_r_w = rig.matrix_world @ rig.pose.bones["Eye socket.R"].head
    l_px, _ = project_point_px(world_to_camera_view, scene, cam, eye_l_w, out_res)
    r_px, _ = project_point_px(world_to_camera_view, scene, cam, eye_r_w, out_res)
    dx = l_px[0] - r_px[0]
    dy = l_px[1] - r_px[1]
    return {
        "center_px": [round((l_px[0] + r_px[0]) / 2.0, 2), round((l_px[1] + r_px[1]) / 2.0, 2)],
        "roll_deg": round(math.degrees(math.atan2(dy, dx)), 2),
        "eye_span_px": round(math.hypot(dx, dy), 2),
    }


def compute_prop_sockets(
    world_to_camera_view: Any,
    scene: Any,
    cam: Any,
    rig: Any,
    out_res: int = 512,
) -> dict[str, dict[str, Any]]:
    sockets: dict[str, dict[str, Any]] = {}
    for sock_id, bone_name in SOCKET_BONE_MAP.items():
        pt_w = rig.matrix_world @ rig.pose.bones[bone_name].head
        px, depth_m = project_point_px(world_to_camera_view, scene, cam, pt_w, out_res)
        sockets[sock_id] = {"px": px, "depth_m": depth_m}
    return sockets


def compute_hips_yaw_deg(rig: Any) -> float:
    """Estimate character horizontal facing yaw in degrees (0 = facing -Y)."""
    hips_pose = rig.pose.bones["Hips"]
    m_world = rig.matrix_world @ hips_pose.matrix
    # Hips local +X points toward character left (+X in rest pose).
    x_axis = m_world.col[0].xyz
    return round(math.degrees(math.atan2(x_axis.y, x_axis.x)), 2)


def is_render_hidden(obj: Any, hide_prefixes: list[str]) -> bool:
    if obj.hide_render or obj.name.startswith(tuple(hide_prefixes)):
        return True
    return any(col.hide_render for col in obj.users_collection)


def compute_projected_mesh_bounds(
    bpy: Any,
    world_to_camera_view: Any,
    scene: Any,
    cam: Any,
    hide_prefixes: list[str],
    out_res: int = 512,
) -> list[float]:
    depsgraph = bpy.context.evaluated_depsgraph_get()
    xs: list[float] = []
    ys: list[float] = []
    for obj in scene.objects:
        if obj.type != "MESH" or is_render_hidden(obj, hide_prefixes):
            continue
        eval_obj = obj.evaluated_get(depsgraph)
        mesh = eval_obj.to_mesh()
        try:
            mw = eval_obj.matrix_world
            for v in mesh.vertices:
                co = world_to_camera_view(scene, cam, mw @ v.co)
                xs.append(float(co.x) * out_res)
                ys.append((1.0 - float(co.y)) * out_res)
        finally:
            eval_obj.to_mesh_clear()
    return [round(min(xs), 2), round(min(ys), 2), round(max(xs), 2), round(max(ys), 2)]
