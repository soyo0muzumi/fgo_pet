"""Build the non-production desk drawer art from the approved local masters."""
import hashlib
import json
import math
import random
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont, ImageOps, ImageFilter

ART = Path(__file__).resolve().parents[3] / "artifacts"
OUT = ART / "mash-desk-kit-desk-drawer-v-design"
ARCH = ART / "mash-desk-kit-archival-v-design" / "layers"
S = 4
W, H = 220, 560
INK = "#4e2640"
GOLD = "#c89658"
NAMES = {"focus":"专注", "todo":"待办", "chat":"信笺", "journal":"手记", "settings":"设置"}
CENTERS = [87, 184, 281, 378, 475]
FONT = Path("C:/Windows/Fonts")


def fit(im, size):
    return ImageOps.contain(im, tuple(map(int, size)), Image.Resampling.LANCZOS)


def center(dest, im, x, y):
    dest.alpha_composite(im, (round(x - im.width/2), round(y - im.height/2)))


class Layer:
    def __init__(self):
        self.im = Image.new("RGBA",(W*S,H*S))
        self.pen = ImageDraw.Draw(self.im)

    def box(self, bounds, fill, edge=None, r=0, width=1):
        self.pen.rounded_rectangle(tuple(round(v*S) for v in bounds), radius=round(r*S),
                                   fill=fill, outline=edge, width=max(1,round(width*S)))

    def line(self, points, color, width=1):
        self.pen.line([(round(x*S),round(y*S)) for x,y in points], fill=color, width=max(1,round(width*S)),joint="curve")

    def ellipse(self, bounds, fill, edge=None, width=1):
        self.pen.ellipse(tuple(round(v*S) for v in bounds),fill,edge,max(1,round(width*S)))

    def text(self, x, y, text, size, fill, font="msyhbd.ttc"):
        self.pen.text((round(x*S),round(y*S)),text,font=ImageFont.truetype(str(FONT/font),round(size*S)),
                      anchor="mm",fill=fill)


def metal(layer,x,y,w,h):
    layer.box((x,y+1,x+w,y+h+1),"#694332",INK,3,.8)
    layer.box((x,y,x+w,y+h),"#b4874f",INK,3,.8)
    layer.box((x+1,y+1,x+w-1,y+h-1),"#dfb975",None,2)
    layer.line([(x+3,y+1.5),(x+w-4,y+1.5)],"#ffdf9d",.7)


def rivet(layer,x,y,r=2):
    layer.ellipse((x-r,y-r,x+r,y+r),"#b9945e",INK,.65)
    layer.line([(x-r/2,y+r/2),(x+r/2,y-r/2)],"#70533d",.48)
    layer.ellipse((x-r/2,y-r/2,x-.2,y-.2),"#ffe9aa")


def shell():
    case, liner, rack, hardware, pull = [Layer() for _ in range(5)]
    case.box((36,2,225,558),"#503335",INK,12,1.8)
    case.box((37.3,1.5,225,554.8),"#a16b48",INK,11,1)
    case.box((39.7,4,224,552.3),"#815139","#d79d67",9,1)
    case.box((44,9,222,547),"#643b32","#472d32",7,.8)
    # Grain is confined to the wood surround; long arcs avoid noisy photographic texture.
    random.seed(425)
    for x in [38.5,40.7,42,43,214.5,216.3,218.2]:
        for start in range(16,528,56):
            pts=[(x+.58*math.sin((start+k)/15+x),start+k) for k in range(0,random.randint(30,52),2)]
            case.line(pts,random.choice(["#915e44","#a77553","#704737"]),.4)
    for y in [9,11.5,14,541,544,547]:
        case.line([(x,y+.58*math.sin(x/11+y)) for x in range(49,213,2)],"#b58259",.45)
    liner.box((45.8,18,213,540),"#312b30",INK,6,1.4)
    liner.box((48,20,211.5,537.5),"#565d52","#bc9970",5,.8)
    for x in range(51,209,4):
        liner.line([(x,24),(x,534)],"#5a6054",.35)
    for y in range(24,533,5):
        liner.line([(50,y),(209,y)],"#51594e",.36)
    for cy in CENTERS:
        rack.box((53,cy-40,207,cy+43),"#353e38","#999880",7,.65)
        rack.box((54,cy-38.5,206,cy+41),"#475448","#313c35",6,.7)
        rack.box((57,cy-35,203,cy+37.5),None,"#667060",4,.55)
        # A shallow front lip and stitched leather name pocket sit below the object.
        rack.box((52.5,cy+32,207.5,cy+42.5),"#77513f",INK,3,.8)
        rack.line([(55,cy+33),(205,cy+33)],"#c39467",.95)
        for x in range(57,202,5):
            rack.line([(x,cy+39),(x+2,cy+39)],"#b89370",.48)
    metal(hardware,88,12.5,82,19.5)
    hardware.box((97,15,161,29.5),"#604236","#ae895b",2,.65)
    rivet(hardware,93,22,1.55); rivet(hardware,165,22,1.55)
    for x in (44,212):
        for y in (9.2,548):
            rivet(hardware,x,y,2.1)
    for cy in CENTERS:
        metal(hardware,65,cy+31.2,52,12.8)
        rivet(hardware,69,cy+37.8,1); rivet(hardware,113,cy+37.8,1)
    hardware.line([(97,535),(124,535),(129,531),(134,535),(161,535)],"#c6a471",.85)
    hardware.line([(124,535),(129,539),(134,535)],"#c6a471",.85)
    # Closed-state grip occupies exactly the 36 × 110 interaction envelope.
    pull.box((18,225.5,35.8,334.5),"#885936",INK,5,1.2)
    pull.box((19.5,227.7,35.8,332.1),"#be9354","#e6bf80",3,.8)
    pull.box((4,233,33,327),"#483039",INK,11,1.2)
    pull.box((2,230.5,30.8,326),"#8d5947",INK,11,1.35)
    pull.box((4.2,233,28.7,323.5),None,"#c89b73",9,.75)
    for y in range(242,316,4):
        pull.line([(5.8,y),(5.8,y+1.6)],"#ddba94",.58)
    for y in (241,316):
        metal(pull,11,y-3.2,15,6.4); rivet(pull,18.5,y,1.5)
    pull.box((8.7,249,26.6,310),"#684b3b",INK,7,1.05)
    pull.box((8,247.5,24.2,307.6),"#dcb879","#684631",7,.9)
    pull.box((12.3,252.5,20.3,302.5),"#674738","#f3d69a",3.8,.72)
    pull.line([(10.5,257),(10.5,299)],"#ffdf9c",1.1)
    return {"case":case.im,"liner":liner.im,"rack":rack.im,"hardware":hardware.im,"pull":pull.im}


def legends(side):
    t=Layer()
    def at(x): return x if side=="right" else W-x
    t.text(at(129),22,"文 具 匣",9,"#f2dfb3")
    for cy,name in zip(CENTERS,NAMES.values()):
        t.text(at(91),cy+37.1,name,7.8,"#543c31")
    return t.im


def read_masters(temp):
    imgs = {k:Image.open(temp/(k+".png")).convert("RGBA") for k in ("focus","todo","chat")}
    imgs["journal"] = Image.open(ARCH/"journal-closed-shell.png").convert("RGBA")
    # The archival master supplies a spread. Fold it at the spine and retain the
    # approved right cover, five coloured tabs and clasp for this closed thumbnail.
    base = Image.open(ARCH/"settings-folio-shell.png").convert("RGBA")
    panel = base.crop((base.width//2-40,0,base.width,base.height))
    closed = Image.new("RGBA",(panel.width+96,panel.height))
    for i in range(5):
        tab=Image.open(ARCH/f"settings-tab-{i+1}.png").convert("RGBA")
        closed.alpha_composite(tab,(panel.width-55,120+i*205))
    closed.alpha_composite(panel)
    clasp=Image.open(ARCH/"settings-clasp.png").convert("RGBA")
    closed.alpha_composite(clasp,(panel.width-clasp.width+33,panel.height//2-clasp.height//2))
    imgs["settings"]=closed
    return {k:fit(im.crop(im.getbbox()),(520,520)) for k,im in imgs.items()}


def export_art(temp):
    layers=OUT/"layers"; layers.mkdir(parents=True,exist_ok=True)
    art=shell(); masters=read_masters(temp)
    manifest={"schema":"desk-drawer-v-design/1","unit":"DIP","rasterScale":2,
              "open":[220,560],"closed":[36,110],"dragOutDip":36,"props":[],"sides":{}}
    for k,im in masters.items():
        file=f"layers/{k}-preview.png"; im.save(OUT/file)
        manifest["props"].append({"id":k,"name":NAMES[k],"preview":file})
    def save_layer(sprites, ident, im, file):
        box=im.getbbox()
        x,y=box[0]//S,box[1]//S
        w,h=math.ceil(box[2]/S)-x, math.ceil(box[3]/S)-y
        im.crop((x*S,y*S,(x+w)*S,(y+h)*S)).resize((w*2,h*2),Image.Resampling.LANCZOS).save(OUT/file)
        sprites.append({"id":ident,"file":file,"rect":[x,y,w,h]})
    for side in ("right","left"):
        sprites=[]; slots=[]
        for key in ("case","liner","rack"):
            surface=art[key] if side=="right" else ImageOps.mirror(art[key])
            save_layer(sprites,key,surface,f"layers/{side}-{key}.png")
        for (key,im),cy,angle in zip(masters.items(),CENTERS,[-2,3,-5,3,-3]):
            sprite=Layer().im
            width,height={"focus":(112,66),"todo":(94,67),"chat":(109,65),"journal":(92,68),"settings":(92,67)}[key]
            reduced=fit(im,(width*S,height*S)).rotate(angle,Image.Resampling.BICUBIC,expand=True)
            cx=131 if side=="right" else W-131
            shadow=Image.new("RGBA",reduced.size,"#231b22"); shadow.putalpha(reduced.getchannel("A").point(lambda x:x*2//5))
            center(sprite,shadow.filter(ImageFilter.GaussianBlur(1.5*S)),cx*S+1.6*S,(cy-2)*S+2*S)
            center(sprite,reduced,cx*S,(cy-2)*S)
            save_layer(sprites,key,sprite,f"layers/{side}-{key}.png")
            slots.append({"id":key,"rect":[53 if side=="right" else W-207,cy-40,154,84]})
        for key,im in [("hardware",art["hardware"]),("pull",art["pull"])]:
            save_layer(sprites,key,im if side=="right" else ImageOps.mirror(im),f"layers/{side}-{key}.png")
        save_layer(sprites,"legends",legends(side),f"layers/{side}-legends.png")
        manifest["sides"][side]={"layers":sprites,"slots":slots,"handle":[0 if side=="right" else 184,225,36,110]}
    for f in layers.glob("*.png"):
        manifest.setdefault("sha256",{})["layers/"+f.name]=hashlib.sha256(f.read_bytes()).hexdigest()
    (OUT/"deskDrawerVAssets.json").write_text(json.dumps(manifest,ensure_ascii=False,indent=2)+"\n",encoding="utf-8")


if __name__ == "__main__":
    export_art(Path(sys.argv[1]))
