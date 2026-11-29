"""Render review boards from the exact transparent assets used by the WPF sample."""
import json
from functools import lru_cache
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageOps, ImageFilter

ROOT=Path(__file__).resolve().parents[3]/"artifacts/mash-desk-kit-desk-drawer-v-design"
CAT=json.loads((ROOT/"deskDrawerVAssets.json").read_text(encoding="utf-8"))
INK="#422f38"; DUST="#776c61"; LIGHT="#cdbfab"; PAPER="#f4eee4"; GREEN="#344b43"
SERIF="STZHONGS.TTF"; SANS="msyh.ttc"; BOLD="msyhbd.ttc"; LATIN="georgia.ttf"

@lru_cache(None)
def font(name,px):
    return ImageFont.truetype(str(Path("C:/Windows/Fonts")/name),px)

def txt(im,x,y,s,px=24,fill=INK,face=SANS,anchor="lm"):
    ImageDraw.Draw(im).text((x,y),s,fill=fill,font=font(face,px),anchor=anchor)

def rule(im,coords,fill=LIGHT,width=1):
    ImageDraw.Draw(im).line(coords,fill=fill,width=width,joint="curve")

def panel(im,box,fill,outline=None,radius=20):
    ImageDraw.Draw(im).rounded_rectangle(box,radius=radius,fill=fill,outline=outline,width=1)

def image_file(relative):
    return Image.open(ROOT/relative).convert("RGBA")

def tray(side="right",ids=None,detached=None):
    result=Image.new("RGBA",(440,1120))
    for l in CAT["sides"][side]["layers"]:
        if ids is not None and l["id"] not in ids: continue
        obj=image_file(l["file"])
        if l["id"]==detached: obj.putalpha(obj.getchannel("A").point(lambda a:round(a*.35)))
        x,y,*_=l["rect"]; result.alpha_composite(obj,(2*x,2*y))
    return result

def put(im,art,box,shadow=False):
    x,y,w,h=box
    obj=ImageOps.contain(art,(int(w),int(h)),Image.Resampling.LANCZOS)
    pos=(round(x+(w-obj.width)/2),round(y+(h-obj.height)/2))
    if shadow:
        mask=Image.new("L",im.size)
        mask.paste(obj.getchannel("A").point(lambda a:a//5),(pos[0]+4,pos[1]+6))
        sh=Image.new("RGBA",im.size,(48,36,37)); sh.putalpha(mask.filter(ImageFilter.GaussianBlur(7))); im.alpha_composite(sh)
    im.alpha_composite(obj,pos)
    return pos,obj.size

def arrow(im,start,end,color="#9b7653",width=3):
    import math
    x,y=start; ex,ey=end; theta=math.atan2(ey-y,ex-x)
    rule(im,[(x,y),(ex,ey)],color,width)
    for off in (-.55,.55):
        rule(im,[(ex,ey),(ex-15*math.cos(theta+off),ey-15*math.sin(theta+off))],color,width)

def sheet(title,sub,number):
    im=Image.new("RGBA",(1600,1000),PAPER)
    txt(im,64,47,"MASH  /  DESK KIT",20,DUST,LATIN)
    txt(im,1535,47,"DESK DRAWER V     /     "+number,18,DUST,LATIN,"rm")
    rule(im,[(64,75),(1536,75)])
    txt(im,64,140,title,61,INK,SERIF)
    txt(im,67,205,sub,23,DUST)
    rule(im,[(64,946),(1536,946)])
    txt(im,65,968,"STAGE 0     ·     桌面交互原型",17,DUST)
    txt(im,1535,968,"边缘文具抽屉",17,DUST,SANS,"rm")
    return im

def board_one():
    im=sheet("屏幕边上的文具匣","闭合时只露出黄铜拉耳。拉开木匣后，五件文具分别落在各自的毡衬槽位。","01")
    panel(im,(64,251,734,906),GREEN)
    txt(im,99,297,"闭合拉耳",31,"#f4eddb",SERIF)
    txt(im,99,339,"36 × 110 DIP",21,"#d3c6ac",LATIN)
    handle=tray(ids={"pull"}); handle=handle.crop(handle.getbbox())
    put(im,handle,(278,381,200,399),True)
    rule(im,[(418,499),(481,451),(579,451)],"#c9ad82",2)
    txt(im,487,425,"拉丝黄铜",19,"#f0dfc2")
    rule(im,[(316,681),(249,732),(142,732)],"#c9ad82",2)
    txt(im,143,761,"皮革缝边",19,"#f0dfc2")
    txt(im,99,853,"单击开合，沿水平方向拉动也可展开。",21,"#f5edde")
    panel(im,(757,251,1536,906),"#e6dac8","#d4c4ac")
    txt(im,791,301,"五槽展开",31,INK,SERIF)
    txt(im,791,342,"220 × 560 DIP",21,DUST,LATIN)
    pos,size=put(im,tray(),(1145,270,330,618),True)
    for cy,p in zip([87,184,281,378,475],CAT["props"]):
        y=round(pos[1]+cy*size[1]/560)
        txt(im,794,y,p["name"],25,INK,SERIF)
        rule(im,[(856,y),(1040,y),(1064,y+8),(pos[0]+36*size[0]/220-4,y+8)],"#b6a58a",1)
    return im

def board_two():
    im=sheet("从木匣到黄铜拉耳","绘制顺序与运行清单一致。道具缩影使用各自的定稿，切换贴边时保留原朝向。","02")
    groups=[("胡桃木匣",{"case"}),("织物内衬",{"liner"}),("五格槽与挡边",{"rack"}),
            ("五件道具",{p["id"] for p in CAT["props"]}),("黄铜件与铭牌",{"hardware","pull","legends"})]
    panel(im,(64,245,1536,687),"#e8e0d1","#d4c8b7")
    for i,(label,ids) in enumerate(groups):
        x=86+i*290
        if i: rule(im,[(x-13,266),(x-13,658)],"#cdbfa9")
        put(im,tray(ids=ids),(x+23,274,210,334),True)
        txt(im,x+128,644,label,23,INK,SERIF,"mm")
    txt(im,68,738,"闭合缩影",29,INK,SERIF)
    rule(im,[(204,739),(1532,739)])
    for i,p in enumerate(CAT["props"]):
        x=85+i*295
        put(im,image_file(p["preview"]),(x+8,769,238,103),True)
        txt(im,x+127,902,p["name"],21,INK,SANS,"mm")
    return im

def board_three():
    im=sheet("向桌面拖出，再松手","点一下槽位可打开道具。按住后向屏幕内侧移动超过 36 DIP，道具中心会贴着指针继续移动。","03")
    for i,(side,label,key,from_x,to_x) in enumerate([
        ("right","右侧贴边 · 向左拖出","chat",520,352),
        ("left", "左侧贴边 · 向右拖出","todo",997,1163)]):
        x=64+i*751; x2=x+721
        panel(im,(x,251,x2,751),"#e3e1d5" if i==0 else "#e8decd","#c7bcab")
        txt(im,x+26,291,label,28,INK,SERIF)
        rule(im,[(x+25,321),(x2-25,321)])
        edge=x2-27 if side=="right" else x+27
        rule(im,[(edge,346),(edge,719)],"#988e7d",2)
        art=tray(side,detached=key); w=145
        pos=edge-w if side=="right" else edge+1
        put(im,art,(pos,346,w,373),True)
        p=next(p for p in CAT["props"] if p["id"]==key)
        box=(x+109,423,215,167) if i==0 else (x+380,420,210,171)
        put(im,image_file(p["preview"]),box,True)
        arrow(im,(from_x,530),(to_x,530))
        txt(im,box[0]+box[2]/2,637,p["name"]+"外观窗",21,DUST,SANS,"mm")
    for i,(title,body) in enumerate([
        ("按住","从任一槽位开始，左右两侧采用相反的拖出方向。"),
        ("越过 36 DIP","达到 36 DIP 仍留在槽内，超过后生成或复用窗口。"),
        ("松手","道具停在落点。右键道具可将它收回抽屉。")]):
        x=65+i*497
        txt(im,x,812,title,30,INK,SERIF)
        # Split the caption at its natural pause for comfortable board-scale reading.
        a,b=body.replace("。右键","，右键").split("，",1)
        txt(im,x,860,a+"，",20,DUST)
        txt(im,x,893,b,20,DUST)
    return im

if __name__=="__main__":
    for name,make in [("01-闭合与展开",board_one),("02-分层与五件缩影",board_two),("03-左右贴边与连续拖出",board_three)]:
        make().convert("RGB").save(ROOT/(name+".png"),optimize=True)
