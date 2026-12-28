"""Build the local V5 pilot from transparent R4 renders and approved UV passes.

--work contains idle/focus PNG + projected joint JSON pairs, and the clean,
mapData and {w,h,state} outputs of the approved take.draw for cheekR/cheekL.
--pat-forward points to the original frames_forward sequence (000.png to 065.png).
The 1.0.16 rollback contains an earlier take with a lateral tilt.
Optional --turn contains the RGB, UV and joint passes from render-v5-turn.py.
For a timing-only iteration, the pinned 1.0.20 pilot can supply the unchanged clips.
--daily takes the pinned 1.0.21 pilot plus the six sets rendered by render-v5-daily.py.
--social takes 1.0.22, letter and letter-edge from render-v5-daily.py and both
wave branches from export-v5-wave.cjs. The 240 letter frames use three shards.
--rest takes the accepted 1.0.23 pilot and both tired and rest passes.
--interactions takes 1.0.24 Rest-R1 and the --interactions export from export-v5-wave.cjs.
--effects changes only the package version of the pinned 1.0.25 pilot. Foley is host-owned.
No executable code or voice recording is included in the resulting archive.
"""
import argparse
import base64
import hashlib
import io
import json
from pathlib import Path
import zipfile
import zlib

import numpy as np
from PIL import Image


def encode(data):
    return base64.b64encode(data).decode("ascii")


def digest(data):
    return hashlib.sha256(data).hexdigest()


def dump(obj):
    return json.dumps(obj, ensure_ascii=False, allow_nan=False, separators=(",", ":")).encode()


def read(path):
    return json.loads(path.read_bytes())


def project(raw, point, native=False):
    # Each texel carries two 1/16-pixel UV coordinates and geometric coverage.
    x, y, w, h = np.frombuffer(raw, "<u2", 4).tolist()
    pixels = np.frombuffer(raw, np.uint8, offset=8).reshape(h, w, 5)
    xy = pixels[:, :, :4].copy().view("<u2")
    box = point((x, y))+point((x+w, y+h))
    coverage = pixels[:, :, 4]
    if native:
        # Keep the true projected box. Sample the UV field at canvas resolution,
        # weighting by visible skin so hair and glove edges cannot pull the face.
        w, h = int(np.ceil(box[2]-box[0])), int(np.ceil(box[3]-box[1]))

        def scale(field):
            return np.asarray(Image.fromarray(field.astype(np.float32)).resize((w, h), Image.Resampling.BILINEAR))

        weight = scale(coverage)
        coords = [scale(axis.astype(np.float32)*coverage)/np.maximum(weight, 1.e-6) for axis in xy.transpose(2, 0, 1)]
        coverage = weight.round().astype(np.uint8)
        xy = (np.rint(np.stack(coords, axis=2)/8)*8).astype("<u2")
        xy[coverage == 0] = 0
    xy[:, 1:] = np.diff(xy, axis=1)
    planes = xy.view(np.uint8).transpose(2, 0, 1).tobytes() + coverage.tobytes()
    return dict(width=w, height=h, box=box, uv=encode(zlib.compress(planes, 9 if native else -1)))


def forward_take(directory):
    # Both renders have 66 frames and identical expression cues. Pin the
    # ordered PNG hashes so that the sideways take cannot silently replace this one.
    paths = sorted(directory.glob("*.png"))
    if [p.name for p in paths] != [f"{i:03d}.png" for i in range(66)]:
        raise ValueError("Expected all 66 forward head-pat frames")
    frames = [path.read_bytes() for path in paths]
    if digest(b"".join(hashlib.sha256(f).digest() for f in frames)) != (
            "f689355da1d0169f9848eb8109a850d155cb4b5688291380c5ca1adb0c16fddb"):
        raise ValueError("Expected the forward head pat, not the alternate tilt or modified frames")
    return frames


def rest_expression(state):
    # The preview clock advances even when the spiral eyes are disabled.
    # A rest pose never uses that oscillator, including on the long second take.
    if state["dizzy"] != 0:
        raise ValueError("Unexpected spiral eyes in rest")
    return dict(state, spin=0)


def add_interactions(stage, content, work):
    clips, shards = stage["clips"], stage["clipFiles"]

    def shard(name, images):
        path = f"stage/clips/{name}.json"
        data = dump(images)
        if len(data) > 16*1024*1024:
            raise ValueError(f"Oversized {name} shard")
        content[path] = data
        shards[name] = dict(path=path, sha256=digest(data))
        print(name, len(images), len(data))

    # Free the inline image budget without resampling the 192-frame thought.
    images = stage.pop("clipPngUris")["thinking"]
    for name, start in (("thinking", 1), ("thinking_tail", 97)):
        shard(name, {str(i): images[str(i)] for i in range(start, start+96)})

    def source(path):
        meta = read(path.with_suffix(".json"))
        return Image.frombytes("RGBA", (meta["w"], meta["h"]), path.with_suffix(".raw").read_bytes())

    for name, takes in {
        "drag_head": [("head", 55)], "drag_hand": [("wristR", 55), ("wristL", 55)],
        "drag_collar": [("right", 51), ("left", 33), ("up", 35), ("down", 32)],
        "drag_leg": [("ankle", 133)], "land_dizzy": [("dizzy", 23)],
        "run": [("walk", 17)], "react_touch": [("tap", 31)]
    }.items():
        clip = clips[name]
        original = json.loads(content[shards[name]["path"]])
        images = {}
        for tag, count in takes:
            # Use the exact reference scale from build-v5-grab-pack. The stored
            # crop origin carries the original easing, camera offset and clamping.
            ref = source(work/("right" if name == "drag_collar" else tag)/
                         ("0034" if tag == "dizzy" else "0000"))
            _, top, _, bottom = ref.getbbox()
            size = tuple(round(n * (416/(bottom-top))) for n in ref.size)
            for i in range(count):
                stem = work/tag/f"{i+(12 if tag == 'dizzy' else 0):04d}"
                frame = clip["frames"][len(images)]
                key = str(frame["index"])
                im = source(stem).resize(size, Image.Resampling.LANCZOS)
                box = im.getbbox()
                crop = im.crop(box)
                old = Image.open(io.BytesIO(base64.b64decode(original[key].split(",")[1]))).convert("RGBA")
                if old.size != crop.size or old.getchannel("A").tobytes() != crop.getchannel("A").tobytes():
                    raise ValueError(f"Silhouette changed: {tag} {i}")
                dx, dy = [a-b for a, b in zip(frame["body_origin_px"], box)]

                def point(v):
                    return [round(v[0]*size[0]/ref.width+dx, 3), round(v[1]*size[1]/ref.height+dy, 3)]

                face = project(stem.with_suffix(".uv").read_bytes(), point)
                face["pose"] = read(stem.with_suffix(".json"))["state"]
                x0, y0, x1, y1 = face["box"]
                if min(x0,y0) < 0 or max(x1,y1) > 512:
                    raise ValueError(f"Face outside canvas: {tag} {i}")
                frame["face"] = face
                frame.setdefault("head_anchor", dict(center_px=[(x0+x1)/2, (y0+y1)/2-25]))
                buf = io.BytesIO()
                crop.save(buf, format="WEBP", lossless=True, method=4)
                images[key] = "data:image/webp;base64," + encode(buf.getvalue())
        if len(images) != len(clip["frames"]):
            raise ValueError(f"Incomplete take: {name}")
        clip.update(schema="chibi-clip/3", face_overlay=dict(enabled=True, mode="uv/1",
                                                            eligible_segments=list(clip["segments"])))
        shard(name, images)
        if name == "drag_collar":
            clips["drag-land"] = dict(clip, clip="drag-land")
            shards["drag-land"] = shards[name]
        elif name == "run":
            alias = clips["walk-drawer"]
            alias.update(schema=clip["schema"], frames=clip["frames"],
                         face_overlay=dict(clip["face_overlay"], eligible_segments=list(alias["segments"])))
            shard("walk-drawer", images)


def build(base, work, motion, output, pat_forward=None, turn=None, daily=False, social=False, rest=False,
          interactions=False, effects=False):
    if effects:
        if any((rest, social, daily, turn, pat_forward, interactions)) or digest(base.read_bytes()) != (
                "d2ea8245683b6849090b133ecf7b1ba9099da1315508088f0bfee6d6d9c62847"):
            raise ValueError("Effects require the accepted 1.0.25 pilot")
        with zipfile.ZipFile(base) as src, zipfile.ZipFile(output, "x", zipfile.ZIP_DEFLATED, compresslevel=4) as dst:
            pkg = json.loads(src.read("package.json"))
            pkg["package_version"] = "1.0.26"
            dst.writestr("package.json", dump(pkg))
            for path in src.namelist():
                if path != "package.json":
                    dst.writestr(path, src.read(path))
        print("package", digest(output.read_bytes()))
        return
    front = back = 0
    if turn:
        timing = turn / "timing.json"
        if timing.exists():
            if read(timing) != dict(front=15, back=19, fps=24):
                raise ValueError("Unexpected V5 turn timing")
            front, back = 15, 19
        else:
            front, back = 7, 9  # original 1.0.20 export
        if sorted(p.name for p in turn.glob("*.png")) != [f"{i:04d}.png" for i in range(front+back)]:
            raise ValueError("Incomplete V5 turn sequence")
    base_hash = digest(base.read_bytes())
    retime = front == 15 and base_hash == "1762ce1a85185c796222f04fafde1eabc57ddde3e1d3d14d72530983a0775af6"
    if interactions:
        if rest or social or daily or turn or pat_forward or base_hash != "a6bb0523fe1f527dd02a6d0576f79b1956e29e170250a6dad77790dbf82c3885":
            raise ValueError("Interactions require the accepted 1.0.24 Rest-R1 pilot")
    elif rest:
        if social or daily or turn or pat_forward or base_hash != "1e59c835a574c070de7b440a544cc07543093b56c3d7e96fae9f203dd7f9e4de":
            raise ValueError("Rest requires the accepted 1.0.23 pilot")
    elif social:
        if daily or turn or pat_forward or base_hash != "b2d3018193de55edddee9b54d164d1d27009b74fd518587d5e9927c0e3d8035c":
            raise ValueError("Letter motions require the unmodified 1.0.22 pilot")
    elif daily:
        if turn or pat_forward or base_hash != "ef5b3b6625862fd7c2c9a947a5b1c6d2a94704cfcd1799dd0e4af66c6fe1bdec":
            raise ValueError("Daily motions require the unmodified 1.0.21 pilot")
    elif not retime and (not pat_forward or base_hash != "8edd72ea93a2e8afb37602c7abc82e4227ebf428eeea093141e3cb1dc5c63a94"):
        raise ValueError("Expected the unmodified 1.0.16 baseline")
    with zipfile.ZipFile(base) as src:
        content = {key: src.read(key) for key in src.namelist()}
    pkg = json.loads(content.pop("package.json"))
    stage = json.loads(content["stage/chibi.json"])
    clips, shards = stage["clips"], stage["clipFiles"]
    layers = motion / "Face-Layers-Preview-01/work"
    ensemble = motion / "Face-Ensemble-Preview-01/work"
    if not (retime or daily or social or rest or interactions):
        pat_pngs = forward_take(pat_forward)
        focus = read(ensemble/"segments/07.json")["data"]
        stage["faceAtlas"]["uv_palette"] = encode((layers/"mood.z").read_bytes())

    def add(name, sources, fps, loop=False, score=None):
        frames, images = [], {}
        if retime and name == "sit":
            frames = clips[name]["frames"][:96]
            original = json.loads(content[shards[name]["path"]])
            images = {i: original[str(i)] for i in range(1, 97)}
        baked = name == "head_pat"
        for tag, indices in sources:
            directory = turn if tag == "turn" else work/tag
            new = tag in ("idle", "focus", "turn", "letter") or daily or rest
            def frame_path(i):
                # A separately rendered repair batch can be supplied after an interrupted pass.
                repaired = work / "repair" / f"{i:04d}"
                if tag == "focus" and repaired.with_suffix(".png").is_file():
                    return repaired
                return directory/f"{i:04d}"

            def source(i):
                if baked:
                    return Image.open(io.BytesIO(pat_pngs[i])).convert("RGBA")
                stem = frame_path(i)
                if new:
                    plate = Image.open(stem.with_suffix(".png")).convert("RGBA")
                    if tag == "rest" and (131 <= i <= 143 or 396 <= i <= 401):
                        # Same patch, time, and cosine weights as Rest 03's waist join.
                        start, count, sign = (131,13,-1) if i < 144 else (396,6,1)
                        k = .5 + .5*sign*np.cos(np.pi*(i-start+1)/(count+1))
                        box = (390,548,483,679)
                        plain = Image.open(directory/f"fold-{i:04d}.png").convert("RGBA")
                        a, b = (np.asarray(im.crop(box), dtype=float) for im in (plate, plain))
                        plate.paste(Image.fromarray((a+(b-a)*k+.5).astype(np.uint8)), box)
                    if tag == "letter" and min(i, 239-i) < 12:
                        # Two identical poses with and without the props. Only
                        # the stand and envelope appear/disappear at the cuts.
                        bare = Image.open(work/"letter-edge"/f"{i:04d}.png")
                        u = min(i, 239-i)/12
                        return Image.blend(bare.convert("RGBa"), plate.convert("RGBa"), u*u*(3-2*u)).convert("RGBA")
                    return plate
                info = read(stem.with_suffix(".json"))
                return Image.frombytes("RGBA", (info["w"], info["h"]), stem.with_suffix(".raw").read_bytes())

            if rest:
                ref = source(240 if tag == "tired" else 0)
                expected = (328,31,663,679) if tag == "rest" else (268,31,603,679)
                if ref.getbbox() != expected:
                    raise ValueError(f"Unexpected rest registration: {tag}")
            elif tag == "letter":
                ref = source(0)
                if ref.getbbox() != (268,31,603,679):
                    raise ValueError("Unexpected standing alignment for letter")
            elif tag == "return":
                ref = Image.frombytes("RGBA", (512,512), (work/"reply/0000.raw").read_bytes())
            elif daily:
                ref = source(indices.start)
            else:
                ref = Image.open(work/"idle/0000.png").convert("RGBA") if tag == "turn" else source(0)
            if tag == "turn":
                left, top, right, bottom = source(front-1).getbbox()
            a, b, c, e = ref.getbbox()
            scale = 416/(e-b)
            dx, dy = round(250-(a+c)*scale/2), round(464-e*scale)
            size = [round(t*scale) for t in ref.size]
            def point(v):
                return [round(v[0]*size[0]/ref.width+dx, 3), round(v[1]*size[1]/ref.height+dy, 3)]

            for i in indices:
                n = len(frames)+1
                stem = frame_path(i)
                if rest:
                    item = score[i-240 if tag == "tired" else i]
                    if item["key"] != i or not 0 <= item["shift"] <= 60:
                        raise ValueError(f"Unexpected rest frame: {tag} {i}")
                    dx = round(250 - (435.5 + item["shift"])*scale)
                if tag == "turn":
                    # Reconcile the 7 degree difference in camera elevation at
                    # the two endpoints without per-frame silhouette tracking.
                    u = (i+1)/(front+1) if i < front else (front+back-i)/(back+1)
                    blend = u*u*(3-2*u)
                    k = scale + (416/(bottom-top)-scale)*blend
                    size = [round(t*k) for t in ref.size]
                    dx = round(250-((a+c)+(left+right-a-c)*blend)*k/2)
                    dy = round(464-(e+(bottom-e)*blend)*k)
                im = source(i).resize(size, Image.Resampling.LANCZOS)
                box = im.getbbox()
                if box is None:
                    raise ValueError(f"Empty frame {tag} {i}")
                bounds = [v+offset for v, offset in zip(box, [dx, dy, dx, dy])]
                if min(bounds)<0 or max(bounds)>512:
                    raise ValueError((name, i, bounds))
                buf = io.BytesIO()
                im.crop(box).save(buf, format="WEBP", lossless=True, method=4)
                images[n] = "data:image/webp;base64," + encode(buf.getvalue())
                if baked:
                    frames.append(dict(index=n, body_origin_px=bounds[:2]))
                    continue
                meta = read(stem.with_suffix(".json"))
                if rest:
                    folder = ensemble/"uv"/("focus" if tag == "tired" else "rest")
                    uv = zlib.decompress((folder/f"{i:04d}.uvz").read_bytes())
                    state = rest_expression(item["state"])
                    if name in ("tired_hold", "rest_sleep") and state["blink"] < .99:
                        raise ValueError(f"Open eyes during sleep: {name} {i}")
                elif daily or tag == "letter":
                    folder = layers/"clean" if tag == "standing" else ensemble/"uv"/tag
                    uv = zlib.decompress((folder/f"{i:04d}.uvz").read_bytes())
                    item = score[i if tag == "letter" else n-1]
                    if item["key"] != i - (96 if tag == "standing" else 0) or item["shift"] != 0:
                        raise ValueError(f"Misaligned performance {name} {i}")
                    state = item["state"]
                elif new:
                    folder = turn if tag=="turn" else layers/"clean" if tag=="idle" else ensemble/"uv/focus"
                    uv = zlib.decompress((folder/f"{i:04d}.uvz").read_bytes())
                    state = focus[i]["state"] if tag=="focus" else {}
                else:
                    uv, state = stem.with_suffix(".uv").read_bytes(), meta["state"]
                face = project(uv, point, native=rest)
                face["pose"] = state
                x0, y0, x1, y1 = face["box"]
                frame = dict(index=n, body_origin_px=bounds[:2], alpha_bounds_px=bounds,
                             face=face, head_anchor=dict(center_px=[(x0+x1)/2, (y0+y1)/2-25]))
                if new:
                    frame["prop_sockets"] = {socket+"_"+side: {"px": point(meta[bone+"."+side])}
                        for side in "rl" for bone, socket in [("hand","hand_socket"), ("foot","ankle_socket")]}
                    frame["prop_sockets"]["palm_support_r"] = frame["prop_sockets"]["hand_socket_r"]
                frames.append(frame)
        count = len(frames)
        mode = "loop" if loop else "once"
        segments = {mode: dict(start_frame=1, end_frame=count, playback=mode)}
        if name in ("poke_cheek", "greeting"):
            segments = clips[name]["segments"]
        if name == "thinking":
            segments = {
                "entry": dict(start_frame=1, end_frame=54, playback="once"),
                "loop": dict(start_frame=55, end_frame=150, playback="loop"),
                "exit": dict(start_frame=151, end_frame=192, playback="once"),
            }
        if name == "sit" and turn:
            segments["loop"]["end_frame"] = 96
            segments["turn_front"] = dict(start_frame=97, end_frame=96+front, playback="once")
            segments["turn_back"] = dict(start_frame=97+front, end_frame=96+front+back, playback="once")
        overlay = (dict(enabled=False, mode="baked", eligible_segments=[]) if baked else
                   dict(enabled=True, mode="uv/1", eligible_segments=list(segments)))
        clips[name] = dict(schema="chibi-clip/2" if baked else "chibi-clip/3", clip=name, status="rendered",
                           output=dict(fps=fps, frame_count=count, width=512, height=512),
                           face_overlay=overlay,
                           segments=segments, frames=frames, runtime_timing=True, authored_facing="front")
        path = f"stage/clips/{name}.json"
        data = dump(images)
        # F54 and F150 (zero-based) are the same authored seam in Think 02.
        # Keep both real renders and their independent facial tracks.
        unique = len(set(images.values()))
        if name == "thinking":
            if (unique != 191 or images[55] != images[151] or
                    frames[54]["face"]["uv"] != frames[150]["face"]["uv"] or
                    frames[54]["face"]["pose"] == frames[150]["face"]["pose"]):
                raise ValueError("Unexpected thinking seam")
        elif name == "greeting":
            # The fitted wave holds the endpoints and reverses six poses.
            # Require exactly the same repetitions as the pinned source take.
            def first_occurrences(sequence):
                seen = {}
                return [seen.setdefault(v, i) for i, v in enumerate(sequence)]
            original = json.loads(content[shards[name]["path"]])
            if count != 64 or first_occurrences(images.values()) != first_occurrences(original.values()):
                raise ValueError("Wave timing or branch differs from 1.0.22")
        elif unique < (count if new else count*.9):
            raise ValueError((name, len(data), len(set(images.values()))))
        if name == "thinking":
            # The 192 lossless WebPs exceed a 16 MiB shard. The existing inline
            # clip map supports this larger sequence without changing any limit.
            del content[shards.pop(name)["path"]]
            stage["clipPngUris"] = {"thinking": images}
        else:
            if len(data)>16*1024*1024:
                raise ValueError((name, len(data)))
            content[path] = data
            shards[name] = dict(path=path, sha256=digest(data))
        print(name, count, len(data), flush=True)

    idle = [] if retime else [("idle", range(96))]
    if turn:
        idle.append(("turn", range(front+back)))
    if interactions:
        add_interactions(stage, content, work)
    elif rest:
        # Both compatibility IDs resolve to the complete sit animation at runtime.
        # Keep one verified fallback frame each instead of duplicating its UV index.
        for alias in ("write", "sleep"):
            doc = clips[alias]
            if not doc["standby_alias"] or shards[alias] != shards["sit"] or doc["frames"] != clips["sit"]["frames"]:
                raise ValueError(f"Unexpected non-alias {alias}")
            doc["frames"] = doc["frames"][:1]
            doc["output"]["frame_count"] = 1
            doc["segments"] = {"loop": dict(start_frame=1,end_frame=1,playback="loop")}
            doc["face_overlay"]["eligible_segments"] = ["loop"]
            frame = json.loads(content[shards[alias]["path"]])["1"]
            body = dump({"1": frame})
            path = f"stage/clips/{alias}.json"
            content[path] = body
            shards[alias] = dict(path=path, sha256=digest(body))
        for cut, tag, parts in [
                (8, "tired", [("enter",240,324), ("hold",324,420), ("exit",420,480)]),
                (9, "rest", [("lower",0,96), ("seat",96,144), ("recline",144,226), ("sleep",226,276),
                             ("wake",276,312), ("rise",312,396), ("stand",396,480)])]:
            take = read(ensemble/f"segments/{cut:02d}.json")
            if take["tag"] != ("focus" if cut == 8 else "rest") or take["fps"] != 24 or len(take["data"]) != 480-parts[0][1]:
                raise ValueError("Incomplete rest performance")
            for name, start, end in parts:
                add(f"{tag}_{name}", [(tag, range(start, end))], 24, name in ("hold","seat","sleep"), take["data"])
    elif social:
        letter = read(ensemble/"segments/01.json")
        if letter["tag"] != "letter" or letter["fps"] != 24 or len(letter["data"]) != 240:
            raise ValueError("Expected the complete 24 fps letter performance")
        for name, start, end in [("letter_enter", 0, 86), ("holding_letter", 86, 158), ("letter_exit", 158, 240)]:
            add(name, [("letter", range(start, end))], 24, name == "holding_letter", letter["data"])
        # Preserve the precise 1.0.22 entry, reversible loop, ack and retract.
        add("greeting", [("reply", [*range(18), *range(16,10,-1), *range(18,38)]),
                         ("return", range(18,38))], 12)
    elif daily:
        for cut, name, tag, start, count in [
                (0, "thinking", "think", 0, 192), (2, "nod", "standing", 96, 96),
                (3, "peek_side", "standing", 192, 96), (4, "idle_shift", "standing", 288, 96),
                (5, "stretch_yawn", "stretch", 0, 120), (6, "idle_tidy", "stretch", 120, 120)]:
            take = read(ensemble/f"segments/{cut:02d}.json")
            if take["tag"] != tag or take["fps"] != 24 or len(take["data"]) != count:
                raise ValueError(f"Wrong face track: {name}")
            add(name, [(tag, range(start, start+count))], 24, score=take["data"])
    else:
        add("sit", idle, 24, True)
        # Keep the required compatibility IDs, but never return to the raised-hand loop.
        for name in ("write", "sleep"):
            clips[name] = dict(clips["sit"], clip=name, standby_alias=True)
            shards[name] = shards["sit"]
    if not (retime or daily or social or rest or interactions):
        # Use one fixed ground alignment for the entire bow and its return.
        add("head_pat", [("pat", range(len(pat_pngs)))], 12)
        add("poke_cheek", [("cheekR", range(33)), ("cheekL", range(33))], 12)
        add("focus_enter", [("focus", range(72))], 24)
        add("focus_work", [("focus", range(72,168))], 24, True)
        add("focus_exit", [("focus", range(168,240))], 24)
    content["stage/chibi.json"] = dump(stage)
    if len(content["stage/chibi.json"]) > 64*1024*1024:
        raise ValueError("Chibi index exceeds 64 MiB")
    pkg["stage"]["chibi"]["sha256"] = digest(content["stage/chibi.json"])
    pkg["package_version"] = ("1.0.25" if interactions else "1.0.24" if rest else "1.0.23" if social
                              else "1.0.22" if daily else {0:"1.0.19", 7:"1.0.20", 15:"1.0.21"}[front])
    pkg["files"] = list(content)
    with zipfile.ZipFile(output, "x", zipfile.ZIP_DEFLATED, compresslevel=4) as z:
        z.writestr("package.json", dump(pkg))
        for key, data in content.items():
            z.writestr(key, data)
    print("index", len(content["stage/chibi.json"]), "package", digest(output.read_bytes()))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--turn", type=Path)
    parser.add_argument("--daily", action="store_true")
    parser.add_argument("--social", action="store_true")
    parser.add_argument("--rest", action="store_true")
    parser.add_argument("--interactions", action="store_true")
    parser.add_argument("--effects", action="store_true")
    parser.add_argument("--pat-forward", type=Path)
    for field in ("base", "work", "motion", "output"):
        parser.add_argument("--"+field, required=True, type=Path)
    build(**vars(parser.parse_args()))
