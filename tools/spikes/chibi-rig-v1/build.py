"""Build the offline Stage 0 fixture from the author's Kenney character pack."""
import argparse
import base64
import hashlib
import io
import json
from pathlib import Path
from zipfile import ZipFile

from PIL import Image, ImageDraw, ImageOps


HERE = Path(__file__).resolve().parent
ART = HERE.parents[2] / "artifacts"
OUT = ART / "mash-desk-kit-chibi-rig-v1-design"
DRAWER = ART / "mash-desk-kit-desk-drawer-v-design"
SOURCE_HASH = "ff08976d4b93c10cca1e2d67a99588fa82e63737676be543d6f5929606c13b93"
S = 3


def png_bytes(im):
    buf = io.BytesIO()
    im.save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def write_json(name, data):
    (OUT / name).write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def make_art(archive):
    textures = OUT / "textures"
    textures.mkdir(parents=True, exist_ok=True)
    used = set()
    parts = []

    def source(path):
        used.add(path)
        return Image.open(io.BytesIO(archive.read("PNG/" + path + ".png"))).convert("RGBA")

    def blank(w, h):
        return Image.new("RGBA", (w*S, h*S))

    def paste(im, sprite, box):
        x, y, w, h = box
        im.alpha_composite(sprite.resize((w*S, h*S), Image.Resampling.LANCZOS), (x*S, y*S))

    def shape(im, kind, box, color, width=1):
        draw = ImageDraw.Draw(im)
        xy = tuple(round(a*S) for a in box)
        if kind == "ring":
            draw.ellipse(xy, outline=color, width=width*S)
        elif kind == "line":
            draw.line(xy, fill=color, width=width*S)
        else:
            getattr(draw, kind)(xy, fill=color)

    def register(name, z, bone, x, y, im):
        im.save(textures / (name + ".png"), optimize=True)
        part = dict(id=name, zIndex=z, bone=bone, rect=[x, y, im.width//S, im.height//S],
                    image="textures/" + name + ".png")
        parts.append(part)
        return part

    def variants(part, images):
        part["variants"] = {}
        for key, im in images.items():
            dest = "textures/" + part["id"] + "-" + key + ".png"
            im.save(OUT / dest, optimize=True)
            part["variants"][key] = dest

    hair = source("Hair/Brown 1/brown1Woman3")
    im = blank(120, 131)
    paste(im, hair, (1, 0, 118, 131))
    register("hair_back", 10, "head_pivot", -62, -204, im)
    im = blank(45, 50)
    shape(im, "ellipse", (1, 3, 43, 47), "#ad713e")
    shape(im, "ellipse", (5, 5, 39, 35), "#d5a467")
    shape(im, "ellipse", (25, 27, 31, 33), "#f6da9d")
    register("cape_or_acc_back", 15, "chest", -46, -97, im)
    for side, z, x, y in [("back", 20, -39, -97), ("front", 80, 17, -97)]:
        im = blank(40, 50)
        paste(im, source("Skin/Tint 2/tint2_arm"), (4, 6, 29, 34))
        paste(im, source("Shirts/Pine/pineArm_short"), (1, 1, 30, 28))
        paste(im, source("Skin/Tint 2/tint2_hand"), (20, 30, 17, 17))
        register("arm_" + side, z, "shoulder_" + side, x, y, im)
    for side, z, x in [("back", 25, -30), ("front", 35, 3)]:
        im = blank(35, 53)
        paste(im, source("Skin/Tint 2/tint2_leg"), (4, 8, 20, 36))
        paste(im, source("Pants/Navy/pantsNavy_short"), (0, 0, 26, 35))
        paste(im, source("Shoes/Brown 2/brown2Shoe4"), (7, 37, 27, 15))
        register("leg_" + side, z, "hip_" + side, x, -53, im)
    im = blank(74, 67)
    paste(im, source("Shirts/Pine/pineShirt5"), (0, 0, 74, 61))
    paste(im, source("Pants/Navy/pantsNavy1"), (3, 49, 68, 18))
    shape(im, "line", (21, 4, 51, 52), "#dcc08a", 3)
    register("torso", 30, "chest", -37, -105, im)

    # A single continuous source is split across the seam. Only the moving mesh
    # owns the lower outline, so pulling inward cannot uncover a rigid duplicate.
    face = blank(180, 120)
    paste(face, source("Skin/Tint 2/tint2_head"), (28, 5, 124, 94))
    seam = 57*S
    upper = face.crop((0, 0, face.width, seam))
    lower = face.crop((0, seam-S, face.width, face.height))
    register("head_base", 40, "head_pivot", -90, -193, upper)
    register("cheek_mesh", 45, "head_pivot", -90, -137, lower)
    im = blank(92, 12)
    for x in (0, 72):
        shape(im, "ellipse", (x, 1, x+19, 10), "#ee9d92")
    register("blush", 48, "head_pivot", -45, -126, im)
    ink = "#483a36"
    for side, z, x in [("l", 50, -32), ("r", 52, 13)]:
        def eye(mode):
            im = blank(19, 20)
            if mode in ("closed", "happy"):
                for ax, ay, bx, by in [(2, 12, 8, 9), (8, 9, 16, 12)]:
                    shape(im, "line", (ax, ay, bx, by), ink, 2)
            else:
                top = {"half": 8, "focused": 6, "surprise": 0, "open": 3}[mode]
                shape(im, "ellipse", (1, top, 17, 19), "#fff6de")
            return im
        part = register("eye_"+side, z, "eye_socket_"+side, x, -150, eye("open"))
        variants(part, {k: eye(k) for k in ("closed", "happy", "half", "focused", "surprise")})
        part["pupil"] = {"image":"textures/pupil.png","rects":{
            k:[3,top,13,19-top] for k,top in {"open":3,"half":8,"focused":6,"surprise":0}.items()}}
    pupil = blank(16,18)
    paste(pupil,source("Face/Eyes/eyePine_large"),(0,0,16,18))
    shape(pupil,"ellipse",(3,2,7,6),"white")
    pupil.save(textures/"pupil.png",optimize=True)
    def brows(mode):
        im = blank(70, 16)
        brow = source("Face/Eyebrows/brown1Brow2")
        deg = {"calm": 0, "focused": -19, "sad": 20, "surprise": 8, "sleep": -5}[mode]
        stamp = brow.rotate(deg, Image.Resampling.BICUBIC, expand=True)
        paste(im, stamp, (4, 4, 17, 6 if not deg else 9))
        paste(im, ImageOps.mirror(stamp), (49, 4, 17, 6 if not deg else 9))
        return im
    part = register("brow", 55, "head_pivot", -35, -157, brows("calm"))
    variants(part, {k: brows(k) for k in ("focused", "sad", "surprise", "sleep")})
    def mouth(mode):
        im = blank(25, 15)
        if mode == "protest":
            shape(im, "line", (3, 8, 8, 5, 12, 9, 16, 5, 22, 8), ink, 2)
        else:
            name, box = {"smile": ("glad", (4, 4, 17, 8)), "open": ("teethUpper", (3, 3, 19, 10)),
                         "oh": ("oh", (9, 1, 9, 13)), "think": ("straight", (6, 6, 13, 3)),
                         "sleep": ("oh", (10, 6, 6, 6))}[mode]
            paste(im, source("Face/Mouth/mouth_"+name), box)
        return im
    part = register("mouth", 58, "head_pivot", -12, -125, mouth("smile"))
    variants(part, {k: mouth(k) for k in ("open", "oh", "protest", "think", "sleep")})
    im = blank(89, 30)
    for x in (2, 48):
        shape(im, "ring", (x, 1, x+36, 27), "#806d53", 1)
    shape(im, "line", (38, 12, 49, 12), "#806d53", 1)
    register("glasses_or_face_acc", 62, "head_pivot", -44, -151, im)
    im = blank(119, 60)
    paste(im, hair.crop((0, 0, 158, 120)), (0, 0, 119, 60))
    # A brass leaf clip distinguishes the neutral studio puppet.
    shape(im, "ellipse", (91, 25, 106, 31), "#dcb76e")
    register("hair_front", 70, "head_pivot", -60, -204, im)
    return sorted(parts, key=lambda p: p["zIndex"]), sorted(used)


def contracts(parts):
    bones = {}
    for name, parent, point in [
        ("root", None, [0, 0]), ("hip", "root", [0,-49]), ("chest", "hip", [0,-74]),
        ("hip_back", "hip", [-20,-48]), ("hip_front", "hip", [13,-48]),
        ("shoulder_back", "chest", [-29,-90]), ("shoulder_front", "chest", [26,-90]),
        ("hand_socket", "shoulder_front", [45,-58]), ("head_pivot","chest",[0,-104]),
        ("eye_socket_l","head_pivot",[-23,-140]), ("eye_socket_r","head_pivot",[22,-140]),
        ("cheek_l","head_pivot",[-43,-121]), ("cheek_r","head_pivot",[43,-121])]:
        bones[name] = {"parent": parent, "rest": point}
    cols, rows = 21, 11
    vertices = [[round(x/(cols-1),5),round(y/(rows-1),5)] for y in range(rows) for x in range(cols)]
    triangles = []
    for y in range(rows-1):
        for x in range(cols-1):
            k = y*cols+x
            triangles.extend([[k,k+1,k+cols],[k+1,k+cols+1,k+cols]])
    mesh = dict(part="cheek_mesh", uv=vertices, triangles=triangles,
                controls=["cheek_l","cheek_r"], radius=[47,40], maxDelta=[17,6],
                contraction=.22, spring=245, damping=15, fixedPerimeter=True)
    rig = dict(schema="chibi-rig/1", units="DIP", coordinates="rest-space-x-right-y-down",
               rootOrigin="ground", bones=bones, parts=parts, mesh=mesh)
    def clip(label, ms, mode, **kwargs):
        return dict(label=label, durationMs=ms, playback=mode, **kwargs)
    clips = {
        "idle":clip("呼吸",2400,"loop",tracks={"rise":[0,-2,0],"head":[0,1,0]}),
        "blink":clip("瞬目",120,"overlay",intervalMs=[2500,5000]),
        "look_at":clip("追视",1200,"overlay",maxHeadDeg=6,pupilDip=3),
        "sleep":clip("小憩",3500,"loop",tracks={"rise":[0,-3,0],"head":[3,6,3]}),
        "turn":clip("转身",160,"once",flipMs=60,tracks={"squash":[1,.89,.96,1]}),
        "walk":clip("走路",640,"travel",speed=105,tracks={"frontLeg":[-20,0,20,0,-20],
                    "backLeg":[20,0,-20,0,20],"frontArm":[15,0,-15,0,15],
                    "backArm":[-15,0,15,0,-15],"rise":[0,-3,0,-3,0]}),
        "run":clip("跑步",380,"travel",speed=272,tracks={"frontLeg":[-43,0,42,0,-43],
                    "backLeg":[42,0,-43,0,42],"frontArm":[33,0,-34,0,33],"backArm":[-34,0,33,0,-34],
                    "rise":[0,-8,0,-8,0],"lean":[10,10]}),
        "reach_drawer":clip("去拉抽屉",720,"once",contactPhase=.60,contactToleranceDip=4),
        "present_prop":clip("托起道具",1100,"once",showPhase=.55,
                            tracks={"frontArm":[0,-78,-91,-71,0],"backArm":[0,-63,-72,-64,0],"rise":[0,3,-4,-2,0]}),
        "sit_beside":clip("坐靠",1800,"loop",tracks={"frontLeg":[-65,-66,-65],"backLeg":[-59,-60,-59],
                         "rise":[11,12,11],"head":[-5,-3,-5]}),
        "writing_focus":clip("书写",1200,"loop",tracks={"frontArm":[-53,-61,-54,-63,-53],"backArm":[-18,-18],
                             "head":[6,8,6],"frontLeg":[-58,-58],"backLeg":[-53,-53],"rise":[10,10]}),
        "dragged":clip("拎起",430,"held",tracks={"frontLeg":[-20,16,-20],"backLeg":[16,-20,16],
                       "frontArm":[-33,-23,-33],"backArm":[26,39,26]}),
        "land":clip("落地",520,"once",impactPhase=.48,tracks={"squash":[1,1,.83,1.045,1]}),
        "head_pat":clip("摸头",760,"once",tracks={"head":[0,-4,4,-2,0],"squash":[1,.97,1,.98,1]}),
        "poke_cheek":clip("捏脸",800,"held")
    }
    return rig, dict(schema="chibi-actions/1",rig="chibi-rig/1",travelThresholdDip=140,
                     props=["focus","todo","chat","journal","settings"],clips=clips)


def scene_images():
    data = json.loads((DRAWER / "deskDrawerVAssets.json").read_text(encoding="utf-8-sig"))
    images = {}
    for side, desc in data["sides"].items():
        im = Image.new("RGBA", (440,1120))
        for layer in desc["layers"]:
            x,y,w,h = layer["rect"]
            sprite = Image.open(DRAWER / layer["file"]).convert("RGBA")
            im.alpha_composite(sprite.resize((2*w,2*h)), (2*x,2*y))
        im.thumbnail((220,560), Image.Resampling.LANCZOS)
        images["scene/"+side] = png_bytes(im)
    for prop in data["props"]:
        im = Image.open(DRAWER / prop["preview"]).convert("RGBA")
        im.thumbnail((110,110),Image.Resampling.LANCZOS)
        images["scene/"+prop["id"]] = png_bytes(im)
    zones = {s: {k: v[k] for k in ("handle","slots")} for s,v in data["sides"].items()}
    return images, zones


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("zip", type=Path)
    archive = parser.parse_args().zip
    if hashlib.sha256(archive.read_bytes()).hexdigest() != SOURCE_HASH:
        raise ValueError("Unexpected source archive SHA-256")
    OUT.mkdir(parents=True,exist_ok=True)
    with ZipFile(archive) as src:
        parts, used = make_art(src)
        (OUT/"Kenney-license.txt").write_bytes(src.read("license.txt"))
    rig, actions = contracts(parts)
    write_json("rig.json", rig)
    write_json("actions.json", actions)
    write_json("source.json", {"author":"Kenney Vleugels","license":"CC0-1.0",
               "url":"https://opengameart.org/content/modular-character-pack",
               "archiveSha256":SOURCE_HASH,"sourceSprites":used,
               "adaptations":"Resized and split sprites, added testing expressions, pack, glasses, clip and blush.",
               "scene":"Separate DeskDrawer-V preview art from sibling local design pack."})
    paths = set()
    for part in parts:
        paths.add(part["image"])
        paths.update(part.get("variants", {}).values())
        if "pupil" in part:
            paths.add(part["pupil"]["image"])
    images = {name:(OUT/name).read_bytes() for name in sorted(paths)}
    scene, zones = scene_images()
    images.update(scene)
    packed = {k:"data:image/png;base64,"+base64.b64encode(v).decode() for k,v in images.items()}
    page = (HERE/"studio.html").read_text(encoding="utf-8")
    for token, value in [("%%DATA%%",json.dumps(dict(rig=rig,actions=actions,images=packed,zones=zones),ensure_ascii=False)),
                         ("%%PLAYER%%",(HERE/"player.js").read_text(encoding="utf-8"))]:
        page = page.replace(token,value)
    (OUT/"index.html").write_text(page,encoding="utf-8")
    print(f"{len(parts)} parts, {len(actions['clips'])} clips, {len(rig['mesh']['triangles'])} triangles")


if __name__ == "__main__":
    main()
