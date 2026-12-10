"""Unified D10 cel-shaded beauty & matte renderer driven by camera-spec.json.

Non-production spike tool. Read-only on source .blend files.
Usage:
  blender -b --python render_d10_unified.py -- --source-root <dir> --output-dir <dir> [--mode pilot|full] [--direction right|left] [--clips sit,run]
"""

from __future__ import annotations

import argparse
from collections import Counter
import json
import math
import pathlib
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

PIPELINE_DIR = pathlib.Path(__file__).resolve().parent
if str(PIPELINE_DIR) not in sys.path:
    sys.path.insert(0, str(PIPELINE_DIR))

import d10_common as common


def parse_args() -> argparse.Namespace:
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--source-root", required=True)
    parser.add_argument("--output-dir", required=True)
    parser.add_argument("--mode", default="pilot", choices=["pilot", "full", "sit-review"])
    parser.add_argument("--direction", default="right", choices=["right", "left"])
    parser.add_argument("--clips", default="")
    parser.add_argument("--style", default="legacy", choices=["legacy", "warm"])
    parser.add_argument("--authored-root", type=pathlib.Path)
    parser.add_argument("--overwrite", action="store_true")
    return parser.parse_args(argv)


def srgb(h: str) -> tuple[float, float, float, float]:
    vals = [int(h[i : i + 2], 16) / 255.0 for i in (0, 2, 4)]
    return (
        *[x / 12.92 if x <= 0.04045 else ((x + 0.055) / 1.055) ** 2.4 for x in vals],
        1.0,
    )


def ramp(node, entries) -> None:
    cr = node.color_ramp
    cr.interpolation = "CONSTANT"
    while len(cr.elements) > 2:
        cr.elements.remove(cr.elements[-1])
    cr.elements[0].position = entries[0][0]
    cr.elements[0].color = entries[0][1]
    cr.elements[1].position = entries[-1][0]
    cr.elements[1].color = entries[-1][1]
    for x, c in entries[1:-1]:
        cr.elements.new(x).color = c


def detach(nt, sock) -> None:
    for link in list(sock.links):
        nt.links.remove(link)


def mix_input(nt, sock, color, factor: float) -> None:
    if sock.is_linked:
        old = sock.links[0].from_socket
        detach(nt, sock)
        node = nt.nodes.new("ShaderNodeMixRGB")
        node.blend_type = "MIX"
        node.inputs[0].default_value = factor
        node.inputs[2].default_value = color
        nt.links.new(old, node.inputs[1])
        nt.links.new(node.outputs[0], sock)
    else:
        sock.default_value = color


def remap_palette(nt, sock, entries, mix: float = 0.9, interpolation: str = "CONSTANT") -> None:
    if not sock.is_linked:
        return
    src = sock.links[0].from_socket
    detach(nt, sock)
    gray = nt.nodes.new("ShaderNodeRGBToBW")
    gray.label = "Solid-color regions from source albedo"
    nt.links.new(src, gray.inputs[0])
    palette = nt.nodes.new("ShaderNodeValToRGB")
    palette.label = "Artist-selected local colors"
    ramp(palette, [(v, srgb(c)) for v, c in entries])
    palette.color_ramp.interpolation = interpolation
    nt.links.new(gray.outputs[0], palette.inputs[0])
    blend = nt.nodes.new("ShaderNodeMixRGB")
    blend.inputs[0].default_value = mix
    nt.links.new(src, blend.inputs[1])
    nt.links.new(palette.outputs[0], blend.inputs[2])
    nt.links.new(blend.outputs[0], sock)


def warm_cel_review(scene, camera, *, extra_meshes=(), outline=True) -> None:
    """Apply the one-frame EEVEE look in memory, leaving the source blend intact."""
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.use_freestyle = False
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0
    scene.view_settings.gamma = 1
    if scene.world:
        scene.world.use_nodes = False
        scene.world.color = (.06, .06, .06)

    def light(name, vector, energy, color, size, *, shadows=True):
        data = bpy.data.lights.new(name, "AREA")
        data.energy, data.color, data.size = energy, color, size
        data.use_shadow = shadows
        obj = bpy.data.objects.new(name, data)
        scene.collection.objects.link(obj)
        target = camera.location + camera.rotation_euler.to_matrix() @ Vector((0, 0, -3))
        obj.location = target + Vector(vector)
        obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()

    for obj in scene.objects:
        if obj.type == "LIGHT":
            obj.hide_render = True
    light("Warm top key", (-.85, -1.6, 1.45), 455, (1, .94, .88), 2.6)
    light("Broad front fill", (1.3, -1.65, .4), 270, (1, .965, .94), 3.4, shadows=False)
    light("Soft rim", (1, .95, 1.2), 105, (1, .88, .81), 2.1)

    inks = {}
    for part, color in (("garment", "4E2640"), ("hair", "6E3A54"), ("skin", "8A5350")):
        ink = bpy.data.materials.new("Warm outline · " + part)
        ink.use_nodes = True
        ink.use_backface_culling = True
        nt = ink.node_tree
        nt.nodes.clear()
        emission = nt.nodes.new("ShaderNodeEmission")
        emission.inputs[0].default_value = srgb(color)
        nt.links.new(emission.outputs[0], nt.nodes.new("ShaderNodeOutputMaterial").inputs["Surface"])
        inks[part] = ink

    changed = set()
    for obj in list(scene.objects):
        if obj.type != "MESH" or (obj.hide_render and obj.name not in extra_meshes) or not obj.material_slots:
            continue
        part = None
        for slot in obj.material_slots:
            mat = slot.material
            if not mat or not mat.use_nodes:
                continue
            nt = mat.node_tree
            old_shade = nt.nodes.get("Cel shadow amount")
            if not old_shade or mat.name.startswith(("QA", "Seat")):
                continue
            hair = "Hair ·" in mat.name
            skin = "Skin ·" in mat.name or "Hands ·" in mat.name
            part = "hair" if hair else "skin" if skin else "garment"
            if mat in changed:
                continue
            changed.add(mat)
            base = old_shade.inputs[1]
            if skin:
                mix_input(nt, base, srgb("FFE3D5"), .72)
            elif hair:
                mix_input(nt, base, srgb("D9AED0"), .36)
                remap_palette(nt, base, [(0, "B281AB"), (.34, "CEA3C7"), (.66, "E9CBE1"), (1, "F2E2ED")],
                              .23, "LINEAR")
            else:
                # Lift low baked values without removing the colored tie, piping or seams.
                if base.is_linked:
                    source = base.links[0].from_socket
                    gamma = nt.nodes.new("ShaderNodeGamma")
                    gamma.inputs[1].default_value = .77
                    nt.links.new(source, gamma.inputs[0])
                    nt.links.new(gamma.outputs[0], base)
                remap_palette(nt, base, [(0, "695065"), (.22, "A388A0"), (.55, "D6BECD"), (1, "FFF1E1")],
                              .16, "LINEAR")
            diffuse = nt.nodes.new("ShaderNodeBsdfDiffuse")
            diffuse.inputs["Color"].default_value = (1, 1, 1, 1)
            shader_rgb = nt.nodes.new("ShaderNodeShaderToRGB")
            shade = nt.nodes.new("ShaderNodeValToRGB")
            shadow = srgb("FFF1E9" if skin else "ECE3EA")
            ramp(shade, [(0, shadow), (.45, shadow), (.52, (1, 1, 1, 1)), (1, (1, 1, 1, 1))])
            shade.color_ramp.interpolation = "LINEAR"
            mix = nt.nodes.new("ShaderNodeMixRGB")
            mix.blend_type = "MULTIPLY"
            mix.inputs[0].default_value = 1
            nt.links.new(diffuse.outputs[0], shader_rgb.inputs[0])
            nt.links.new(shader_rgb.outputs[0], shade.inputs[0])
            nt.links.new(shade.outputs[0], mix.inputs[2])
            if base.is_linked:
                nt.links.new(base.links[0].from_socket, mix.inputs[1])
            else:
                mix.inputs[1].default_value = base.default_value
            emission = nt.nodes.get("Cel color")
            nt.links.new(mix.outputs[0], emission.inputs[0])

        if obj.name.startswith(("Glasses.", "ordinary • cheek")):
            continue
        if "• sculpted skin" in obj.name:
            evaluated = obj.evaluated_get(bpy.context.evaluated_depsgraph_get())
            bounds = [evaluated.matrix_world @ Vector(vertex) for vertex in evaluated.bound_box]
            center = sum(bounds, Vector()) / len(bounds)
            radius = max((point - center).length for point in bounds) * .85
            bpy.ops.mesh.primitive_uv_sphere_add(segments=48, ring_count=24, radius=radius, location=center)
            sphere = bpy.context.object
            sphere.hide_render = True
            for face in sphere.data.polygons:
                face.use_smooth = True
            transfer = obj.modifiers.new("Rounded face lighting", "DATA_TRANSFER")
            transfer.object = sphere
            transfer.use_loop_data = True
            transfer.data_types_loops = {"CUSTOM_NORMAL"}
            transfer.loop_mapping = "POLYINTERP_NEAREST"
            transfer.use_object_transform = True
            transfer.mix_factor = 1
        if part:
            for face in obj.data.polygons:
                face.use_smooth = True
        if part and outline:
            obj.data.materials.append(inks[part])
            shell = obj.modifiers.new("Fine colored back-face outline", "SOLIDIFY")
            shell.thickness = .0023
            shell.offset = 1
            shell.use_flip_normals = True
            shell.use_rim = False
            shell.material_offset = len(obj.material_slots) - 1


def set_style(scene, rig, root_xy_offset: Vector, mode: str = "flat") -> None:
    rig["cel_shadow"] = 1.0
    rig["rim_ink"] = 0.0
    rig.update_tag()
    bpy.context.view_layer.update()

    materials = {
        slot.material
        for obj in scene.objects
        if obj.type == "MESH" and not obj.hide_render
        for slot in obj.material_slots
        if slot.material
    }
    for mat in materials:
        if not mat.use_nodes:
            continue
        nt = mat.node_tree
        nodes = nt.nodes
        shade = nodes.get("Cel shadow amount")
        tones = nodes.get("Two cel tones")
        if not shade or not tones:
            continue
        if mat.name.startswith(("QA", "Seat")):
            continue
        hair = "Hair ·" in mat.name
        skin = "Skin ·" in mat.name or "Hands ·" in mat.name
        garment = "Clothing, hair and boots" in mat.name or "Sleeves" in mat.name
        skirt = mat.name.startswith("L skirt")
        if hair:
            mix_input(nt, shade.inputs[1], srgb("E4B6DD"), 0.0)
            ramp(tones, [(0, (0.65, 0.54, 0.73, 1)), (0.22, (1, 1, 1, 1)), (0.82, (1.05, 1.04, 1.03, 1))])
        elif skin:
            mix_input(nt, shade.inputs[1], srgb("FFE6DA"), 0.64 if mode == "flat" else 0.35)
            ramp(tones, [(0, (0.86, 0.71, 0.76, 1)), (0.06, (1, 1, 1, 1))])
        elif garment:
            ramp(tones, [(0, (0.63, 0.61, 0.73, 1)), (0.15, (1, 1, 1, 1))])
        elif skirt:
            ramp(tones, [(0, (0.66, 0.62, 0.78, 1)), (0.15, (1, 1, 1, 1))])
        else:
            ramp(tones, [(0, (0.76, 0.70, 0.82, 1)), (0.12, (1, 1, 1, 1))])
        for n in ("cel_shadow", "rim_ink"):
            nd = nodes.get(n)
            if nd:
                try:
                    nd.outputs[0].driver_remove("default_value")
                except Exception:
                    pass
                nd.outputs[0].default_value = 1.0 if n == "cel_shadow" else 0.0

    scene.render.use_freestyle = True
    scene.render.line_thickness = 1
    vl = bpy.context.view_layer
    lines = vl.freestyle_settings.linesets
    ls = lines[0] if len(lines) else lines.new("Anime contour")
    ls.select_by_edge_types = True
    ls.select_silhouette = False
    ls.select_border = False
    ls.select_crease = False
    ls.select_edge_mark = False
    ls.select_material_boundary = False
    ls.select_contour = True
    ls.select_external_contour = False

    col = bpy.data.collections.new("Cel ink eligible")
    scene.collection.children.link(col)
    for obj in list(scene.objects):
        if obj.type == "MESH" and obj.name.startswith(
            ("Body.Coat", "Arm.", "L -", "Boot.", "Leg.", "Tie.", "Collar.", "Hand.")
        ):
            col.objects.link(obj)
    ls.select_by_collection = True
    ls.collection = col
    ls.collection_negation = "INCLUSIVE"
    if ls.linestyle is None:
        ls.linestyle = bpy.data.linestyles.new("Anime muted plum")
    ls.linestyle.color = srgb("35223D")[:3]
    ls.linestyle.thickness = 2.8 if mode == "flat" else 3.0

    haircol = bpy.data.collections.new("Hair outline and drawing")
    scene.collection.children.link(haircol)
    fringe = next(o for o in scene.objects if o.name.startswith("Hair.Fringe"))
    back = next(o for o in scene.objects if o.name.startswith("Hair.Back"))
    for obj in (fringe, back):
        haircol.objects.link(obj)

    def bvh(other):
        m = other.data
        return BVHTree.FromPolygons(
            [other.matrix_world @ v.co for v in m.vertices],
            [tuple(f.vertices) for f in m.polygons],
        )

    for obj, other in ((fringe, back), (back, fringe)):
        m = obj.data
        marks = m.attributes.get("freestyle_edge") or m.attributes.new("freestyle_edge", "BOOLEAN", "EDGE")
        tree = bvh(other)
        count = Counter(tuple(sorted(e)) for face in m.polygons for e in face.edge_keys)
        for edge in m.edges:
            ij = tuple(sorted(edge.vertices))
            marks.data[edge.index].value = False
            if count[ij] != 1:
                continue
            a, b = [obj.matrix_world @ m.vertices[i].co for i in ij]
            mid = (a + b) / 2
            hit = tree.find_nearest(mid)
            dist = hit[3] if hit[0] is not None else 1.0
            mid_local = mid - root_xy_offset
            if obj == fringe:
                keep = dist > 0.016 and (mid_local.y < -0.10 or mid_local.z < 0.70)
            else:
                keep = dist > 0.035 and mid_local.z < 0.80
            if keep:
                marks.data[edge.index].value = True

        byvert: dict[int, list[int]] = {}
        for e in m.edges:
            if not marks.data[e.index].value:
                continue
            for vi in e.vertices:
                byvert.setdefault(vi, []).append(e.index)
        todo = {e.index for e in m.edges if marks.data[e.index].value}
        while todo:
            seed = todo.pop()
            comp = [seed]
            queue = [seed]
            while queue:
                idx = queue.pop()
                for vi in m.edges[idx].vertices:
                    for ne in byvert.get(vi, []):
                        if ne in todo:
                            todo.remove(ne)
                            queue.append(ne)
                            comp.append(ne)
            length = sum(
                (m.vertices[m.edges[i].vertices[0]].co - m.vertices[m.edges[i].vertices[1]].co).length
                for i in comp
            )
            if length < 0.022 or len(comp) < 4:
                for idx in comp:
                    marks.data[idx].value = False

    new = lines.new("Selected hair strand lines")
    new.select_by_collection = True
    new.collection = haircol
    new.collection_negation = "INCLUSIVE"
    new.select_by_edge_types = True
    for attr in [
        "silhouette",
        "border",
        "crease",
        "ridge_valley",
        "suggestive_contour",
        "material_boundary",
        "contour",
        "external_contour",
        "edge_mark",
    ]:
        setattr(new, "select_" + attr, False)
    new.select_edge_mark = True
    new.linestyle = bpy.data.linestyles.new("Selected hair strand lines")
    new.linestyle.color = srgb("35223D")[:3]
    new.linestyle.thickness = 2.55

    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.render.film_transparent = True
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0
    scene.view_settings.gamma = 1


def art_direct(scene, root_xy_offset: Vector) -> None:
    groups = {}
    for obj in scene.objects:
        if obj.type != "MESH":
            continue
        n = obj.name
        if n.startswith("Hair."):
            g = "hair"
        elif n.startswith("Body.Coat"):
            g = "coat"
        elif n.startswith("Arm."):
            g = "sleeve"
        elif n.startswith("Boot."):
            g = "boot"
        elif n.startswith("Leg."):
            g = "leg"
        elif n.startswith("Tie."):
            g = "tie"
        elif n.startswith("Collar."):
            g = "collar"
        elif n.startswith("Hand."):
            g = "hand"
        elif n.startswith("L -"):
            g = "skirt"
        elif "sculpted skin" in n or "cheek volumes" in n:
            g = "face"
        else:
            continue

        m = obj.data
        a = m.attributes.get("art_shadow") or m.attributes.new("art_shadow", "FLOAT", "POINT")
        if g == "hair":
            highlight = m.attributes.get("art_highlight") or m.attributes.new(
                "art_highlight", "FLOAT", "POINT"
            )
        for v in m.vertices:
            x, y, z = (obj.matrix_world @ v.co) - root_xy_offset
            if g == "hair":
                theta = math.atan2(x, -y + 0.02)
                wave = 2 * max(0.0, math.cos(7 * theta + 0.85 * math.sin(3 * theta) + 0.28 * math.sin(11 * theta))) ** 4 - 1
                edge = 0.653 + 0.085 * (0.5 + 0.5 * wave) + 0.025 * max(0.0, (y + 0.045) / 0.32) + 0.015 * math.sin(2 * theta)
                val = 0.5 + 4.4 * (z - edge)
                angle = theta + math.pi
                band = 0.855 + 0.018 * math.cos(2 * theta) + 0.008 * math.sin(5 * theta)
                stripe = max(0.0, math.cos(9 * angle + 0.8 * math.sin(3 * angle))) ** 4
                width = 0.013 + 0.011 * (0.5 + 0.5 * math.sin(4 * angle + 0.7))
                h = 1 - abs(z - band) / width
                highlight.data[v.index].value = max(0.0, min(1.0, h * stripe * 0.75))
            elif g == "face":
                val = 0.5 + 9 * (z - 0.557) - 1.8 * max(0, abs(x) - 0.12) + 0.15
            elif g == "coat":
                val = 0.5 - 4.3 * (y - 0.038) - 1.4 * max(0.0, abs(x) - 0.096)
            elif g == "sleeve":
                val = 0.5 + 8 * (abs(x) - 0.116) - 4 * (y - 0.02)
            elif g == "boot":
                val = 0.5 - 5.0 * (y - 0.006) + 1.5 * (z - 0.045)
            elif g == "leg":
                val = 0.5 - 6.0 * (y - 0.008) + 0.6 * (abs(x) - 0.055)
            elif g == "collar":
                val = 0.5 - 8 * (y - 0.004)
            elif g == "hand":
                val = 0.5 - 7 * (y - 0.019)
            elif g == "skirt":
                val = 0.5 - 5.0 * (y - 0.024)
            elif g == "tie":
                val = 0.9
            a.data[v.index].value = max(0, min(1, val))

        for slot in obj.material_slots:
            if not slot.material or not slot.material.use_nodes:
                continue
            old = slot.material
            if not old.node_tree.nodes.get("Cel shadow amount"):
                continue
            key = (old.name, g)
            if key not in groups:
                new = old.copy()
                new.name = old.name + " | art " + g
                groups[key] = new
            slot.material = groups[key]

    for (_, g), mat in groups.items():
        nt = mat.node_tree
        nodes = nt.nodes
        shade = nodes.get("Cel shadow amount")
        tones = nodes.get("Two cel tones")
        attr = nodes.new("ShaderNodeAttribute")
        attr.attribute_name = "art_shadow"
        attr.label = "Character-space artist shadow mask"
        detach(nt, tones.inputs[0])
        nt.links.new(attr.outputs["Fac"], tones.inputs[0])
        if g == "hair":
            mix_input(nt, shade.inputs[1], srgb("F6D4E4"), 0.12)
            src = shade.inputs[1].links[0].from_socket
            detach(nt, shade.inputs[1])
            hsv = nodes.new("ShaderNodeHueSaturation")
            hsv.inputs["Saturation"].default_value = 0.76
            nt.links.new(src, hsv.inputs["Color"])
            nt.links.new(hsv.outputs[0], shade.inputs[1])
            ramp(tones, [(0, (1, 1, 1, 1)), (0.5, (1, 1, 1, 1))])
            contour = nodes.get("Contour tint")
            target = contour.inputs[1]
            baseout = target.links[0].from_socket
            detach(nt, target)
            h = nodes.new("ShaderNodeAttribute")
            h.attribute_name = "art_highlight"
            mask = nodes.new("ShaderNodeMath")
            mask.operation = "GREATER_THAN"
            mask.inputs[1].default_value = 2.0
            nt.links.new(h.outputs["Fac"], mask.inputs[0])
            hcol = nodes.new("ShaderNodeMixRGB")
            nt.links.new(mask.outputs[0], hcol.inputs[0])
            nt.links.new(baseout, hcol.inputs[1])
            hcol.inputs[2].default_value = srgb("FBE4EC")
            nt.links.new(hcol.outputs[0], target)
        elif g == "face":
            mix_input(nt, shade.inputs[1], srgb("FFE7DD"), 0.72)
            ramp(tones, [(0, (0.96, 0.82, 0.84, 1)), (0.5, (1, 1, 1, 1))])
        elif g == "hand":
            mix_input(nt, shade.inputs[1], srgb("FCE0D4"), 0.76)
            ramp(tones, [(0, (0.91, 0.76, 0.79, 1)), (0.5, (1, 1, 1, 1))])
        elif g in ("coat", "sleeve", "collar"):
            remap_palette(
                nt,
                shade.inputs[1],
                [(0, "2B2B33"), (0.11, "817887"), (0.32, "B9B3BC"), (0.68, "F7F7F9")],
                0.38,
            )
            ramp(tones, [(0, (0.90, 0.86, 0.92, 1)), (0.5, (1, 1, 1, 1))])
        elif g == "boot":
            remap_palette(
                nt,
                shade.inputs[1],
                [(0, "292730"), (0.022, "3A3942"), (0.065, "4A4751"), (0.16, "68636D")],
                0.8,
            )
            ramp(tones, [(0, (0.78, 0.72, 0.8, 1)), (0.5, (1, 1, 1, 1))])
        elif g == "leg":
            remap_palette(
                nt,
                shade.inputs[1],
                [(0, "403139"), (0.075, "63494D"), (0.19, "785C61")],
                0.9,
            )
            ramp(tones, [(0, (0.82, 0.71, 0.81, 1)), (0.5, (1, 1, 1, 1))])
        elif g == "tie":
            remap_palette(
                nt,
                shade.inputs[1],
                [(0, "4F2935"), (0.02, "8C2632"), (0.05, "D32B2B"), (0.14, "E54442"), (0.5, "F8736C")],
                0.85,
            )
            ramp(tones, [(0, (0.86, 0.73, 0.78, 1)), (0.5, (1, 1, 1, 1))])
        elif g == "skirt":
            ramp(tones, [(0, (0.80, 0.77, 0.87, 1)), (0.5, (1, 1, 1, 1))])


def matte_material(name: str, val: float):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    n = m.node_tree.nodes
    n.clear()
    e = n.new("ShaderNodeEmission")
    e.inputs[0].default_value = (val, val, val, 1.0)
    o = n.new("ShaderNodeOutputMaterial")
    m.node_tree.links.new(e.outputs[0], o.inputs[0])
    return m


def setup_matte_pass(scene) -> None:
    white = matte_material("Face matte white", 1.0)
    black = matte_material("Occlusion black", 0.0)
    for obj in scene.objects:
        if obj.type != "MESH":
            continue
        n = obj.name.lower()
        is_face = "sculpted skin" in n or "cheek volumes" in n
        keep = is_face or obj.name.startswith(
            ("Hair.", "Body.Coat", "Arm.", "L -", "Boot.", "Leg.", "Tie.", "Collar.", "Hand.")
        )
        if not keep:
            obj.hide_render = True
            continue
        for slot in obj.material_slots:
            slot.link = "OBJECT"
            slot.material = white if is_face else black
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 4
    scene.render.use_freestyle = False
    scene.render.film_transparent = False
    scene.view_settings.view_transform = "Standard"
    scene.view_settings.look = "None"
    scene.view_settings.exposure = 0
    scene.view_settings.gamma = 1
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs[0].default_value = (0, 0, 0, 1)
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"


def render_clip_pass(
    clip_doc: dict,
    source_root: pathlib.Path,
    clip_dir: pathlib.Path,
    spec: dict,
    selected_indices: list[int],
    direction: str,
    pass_kind: str,
    overwrite: bool,
    style: str,
) -> None:
    blend_path = source_root / clip_doc["source"]["blend_rel"]
    bpy.ops.wm.open_mainfile(filepath=str(blend_path))
    scene = common.find_review_scene(bpy)
    bpy.context.window.scene = scene
    rig = common.find_armature(scene)
    cam = common.ensure_runtime_camera(bpy, scene, spec)
    hide_prefixes = spec["hide_render_prefixes"]

    first_src = clip_doc["frames"][0]["source_frame"]
    scene.frame_set(first_src)
    common.hide_proxy_objects(scene, hide_prefixes)
    bpy.context.view_layer.update()

    root_f1 = rig.matrix_world @ rig.pose.bones["Root"].head
    root_xy_offset = Vector((root_f1.x, root_f1.y, 0.0))

    if pass_kind == "beauty":
        if style == "warm":
            anchor = common.compute_anchor(rig, clip_doc["tracking_mode"], spec, Vector)
            common.position_camera(cam, anchor, direction, spec, Vector)
            warm_cel_review(scene, cam, extra_meshes={obj.name for obj in scene.objects if "• sculpted skin" in obj.name})
        else:
            set_style(scene, rig, root_xy_offset, "flat")
            art_direct(scene, root_xy_offset)
    else:
        setup_matte_pass(scene)

    out_dir = clip_dir / pass_kind
    out_dir.mkdir(parents=True, exist_ok=True)
    tracking_mode = clip_doc["tracking_mode"]

    for idx in selected_indices:
        frame_entry = clip_doc["frames"][idx]
        out_idx = frame_entry["index"]
        src_frame = frame_entry["source_frame"]
        dest = out_dir / f"{out_idx:03}.png"
        if dest.exists() and dest.stat().st_size > 5000 and not overwrite:
            print(f"SKIP {clip_doc['clip']} {pass_kind} {out_idx:03}", flush=True)
            continue

        scene.frame_set(src_frame)
        common.hide_proxy_objects(scene, hide_prefixes)
        bpy.context.view_layer.update()

        anchor = common.compute_anchor(rig, tracking_mode, spec, Vector)
        common.position_camera(cam, anchor, direction, spec, Vector)
        bpy.context.view_layer.update()

        scene.render.filepath = str(dest)
        bpy.ops.render.render(write_still=True)
        print(f"RENDERED {clip_doc['clip']} {pass_kind} {out_idx:03} (src {src_frame})", flush=True)


def main() -> None:
    args = parse_args()
    source_root = pathlib.Path(args.source_root)
    output_dir = pathlib.Path(args.output_dir)
    spec = common.load_camera_spec(PIPELINE_DIR)
    catalog = common.load_catalog(PIPELINE_DIR)
    wanted = {c.strip() for c in args.clips.split(",") if c.strip()} if args.clips else None

    if args.mode == "sit-review":
        if wanted not in (None, {"sit"}):
            raise ValueError("sit-review only accepts sit frame 1")
        entry = next(clip for clip in catalog["clips"] if clip["clip"] == "sit")
        bpy.ops.wm.open_mainfile(filepath=str(source_root / entry["blend_rel"]))
        scene = common.find_review_scene(bpy)
        bpy.context.window.scene = scene
        scene.frame_set(entry["source_start"])
        common.hide_proxy_objects(scene, spec["hide_render_prefixes"])
        rig = common.find_armature(scene)
        camera = common.ensure_runtime_camera(bpy, scene, spec)
        bpy.context.view_layer.update()
        anchor = common.compute_anchor(rig, entry["tracking_mode"], spec, Vector)
        common.position_camera(camera, anchor, args.direction, spec, Vector)
        warm_cel_review(scene, camera)
        output_dir.mkdir(parents=True, exist_ok=True)
        destination = output_dir / "sit-001-eevee.png"
        if destination.exists() and not args.overwrite:
            raise FileExistsError(destination)
        scene.render.filepath = str(destination)
        bpy.ops.render.render(write_still=True)
        print("RENDERED sit review frame 1")
        return

    for entry in catalog["clips"]:
        if entry["kind"] != "existing" and not (entry["kind"] == "authored" and args.authored_root):
            continue
        clip_id = entry["clip"]
        if wanted is not None and clip_id not in wanted:
            continue
        clip_dir = output_dir / clip_id
        clip_json_path = clip_dir / "clip.json"
        if not clip_json_path.exists():
            raise FileNotFoundError(
                f"Missing {clip_json_path}; run export_clip_metadata.py first."
            )
        clip_doc = json.loads(clip_json_path.read_text(encoding="utf-8"))
        frame_count = len(clip_doc["frames"])
        selected = (
            common.get_pilot_indices(frame_count)
            if args.mode == "pilot"
            else list(range(frame_count))
        )
        render_clip_pass(
            clip_doc, args.authored_root if entry["kind"] == "authored" else source_root,
            clip_dir, spec, selected, args.direction, "beauty", args.overwrite, args.style
        )
        if args.style == "legacy":
            render_clip_pass(
                clip_doc, args.authored_root if entry["kind"] == "authored" else source_root,
                clip_dir, spec, selected, args.direction, "matte", args.overwrite, args.style
            )


if __name__ == "__main__":
    main()
