import argparse,base64,hashlib,io,json,pathlib,zipfile
from PIL import Image
import numpy as np
P=pathlib.Path
p=argparse.ArgumentParser()
p.add_argument('--base',type=P,required=True);p.add_argument('--work',type=P,required=True);p.add_argument('--motion',type=P,required=True);p.add_argument('--pilots',type=P,required=True);p.add_argument('--output',type=P,required=True);p.add_argument('--version',required=True)
a=p.parse_args()
r=a.pilots; o=a.work
def js(x):return json.dumps(x,ensure_ascii=False,separators=(',',':')).encode()
def sha(x):return hashlib.sha256(x).hexdigest()
def asset(path,data):return {'path':path,'sha256':sha(data)}
def read(path):return Image.open(path).convert('RGBA')
with zipfile.ZipFile(a.base) as z:
    contents={n:z.read(n) for n in z.namelist()}
pkg=json.loads(contents.pop('package.json')); data=json.loads(contents['stage/chibi.json'])
timeline=json.loads(contents['stage/handoff/timeline.json'])['timeline']
maps=data.pop('clipPngUris'); clips=data['clips']
def seg(start,end,loop=False):return {'start_frame':start,'end_frame':end,'playback':'loop' if loop else 'once'}
def normalized(paths,first=None):
    base=read(first or paths[0]); x0,y0,x1,y1=base.getbbox(); k=416/(y1-y0)
    dx=250-(x0+x1)/2*k; dy=464-y1*k
    print('align',str(paths[0]),base.getbbox(),round(k,4),round(dx,2),round(dy,2))
    for path in paths:
        im=read(path); assert im.size==base.size,(path,im.size,base.size)
        im=im.resize((round(im.width*k),round(im.height*k)),Image.Resampling.LANCZOS)
        dest=Image.new('RGBA',(512,512))
        bx0,by0,bx1,by1=im.getbbox()
        x,y=round(dx),round(dy)
        if bx0+x<0 or by0+y<0 or bx1+x>512 or by1+y>512:
            raise ValueError(f'clipped motion {path}: {(bx0+x,by0+y,bx1+x,by1+y)}')
        dest.alpha_composite(im,(x,y));yield dest
def encode(im):
    box=im.getbbox(); assert box is not None
    crop=im.crop(box);b=io.BytesIO();crop.save(b,format='WEBP',lossless=True,method=4)
    raw=b.getvalue(); decoded=Image.open(io.BytesIO(raw)).convert('RGBA')
    assert np.array_equal(np.array(decoded)[:,:,3],np.array(crop)[:,:,3])
    # RGB of fully transparent pixels is intentionally discarded; visible color remains exact.
    x=np.asarray(crop);y=np.asarray(decoded); assert np.array_equal(x[x[:,:,3]>0],y[x[:,:,3]>0])
    return 'data:image/webp;base64,'+base64.b64encode(raw).decode(),list(box[:2])
def make(id,images,segments,front=False,anchors=None,timing=False):
    frames=[];uris={}
    for idx,im in enumerate(images,1):
        uri,origin=encode(im);uris[str(idx)]=uri
        f={'index':idx,'body_origin_px':origin}
        if anchors:f.update(anchors[idx-1])
        frames.append(f)
    doc={'schema':'chibi-clip/2','clip':id,'status':'rendered','output':{'fps':12,'frame_count':len(frames),'width':512,'height':512},'face_overlay':{'enabled':False,'mode':'baked','eligible_segments':[]},'segments':segments,'frames':frames}
    if front:doc['authored_facing']='front'
    if timing:doc['runtime_timing']=True
    clips[id]=doc;maps[id]=uris
    print(id,len(frames),'%.2f MiB'%(sum(len(x) for x in uris.values())/1048576))
def pilot(name,folder):return sorted((r/name/folder).glob('*.png'))
idleidx=list(range(120,128))+list(range(126,120,-1))
idle=[read(o/f'handoff-{i}.png') for i in idleidx]
anchors=[]
for i in idleidx:
    f=timeline[i]
    assert f
    def pt(side,j):return [round(float(x)*2,3) for x in f['rig'][side][j][:2]]
    anchors.append({'head_anchor':{'center_px':[250,150]},'prop_sockets':{'hand_socket_l':{'px':pt(1,1)},'hand_socket_r':{'px':pt(0,1)},'palm_support_r':{'px':pt(0,2)}}})
make('sit',idle,{'loop':seg(1,len(idle),True)},True,anchors)
pat=pilot('Mash-V5-Pat-Natural-1222','frames_r3');assert len(pat)==66
make('head_pat',normalized(pat),{'once':seg(1,66)},True,timing=True)
# Both sides retain the original authored geometry; the non-mirrored take is re-rendered with the same facial state as the other.
right=sorted((o/'cheek/frames_equal').glob('*.png'));left=pilot('Mash-V5-Cheek-Cover-1222','frames_both')[33:]
assert len(right)==len(left)==33
make('poke_cheek',[*normalized(right),*normalized(left)],{'once':seg(1,33),'right':seg(1,33),'left':seg(34,66)},True,timing=True)
# Same approved opening, a reversible wave loop, then authored response / no-response exits.
reply=pilot('Mash-V5-Wave-Pilot-1222','frames/reply');leave=pilot('Mash-V5-Wave-Pilot-1222','frames/return'); assert len(reply)==len(leave)==38
entry=reply[:10]; loop=reply[10:18]+reply[11:17][::-1]; ack=reply[18:]; exit=leave[18:]
parts=[entry,loop,ack,exit]; start=1; segments={}
for id,part in zip(['entry','loop','ack','exit'],parts):
    segments[id]=seg(start,start+len(part)-1,id=='loop');start+=len(part)
make('greeting',normalized(sum(parts,[]),reply[0]),segments,True,timing=True)
# Original V5 migrated body clips; no alternate character or relighting.
walk=sorted((a.motion/'work/frames').glob('Walk-*.png')); assert len(walk)==17
make('run',normalized(walk),{'loop':seg(1,len(walk),True)})
make('walk-drawer',normalized(walk),{'walk_loop':seg(1,len(walk),True)})
tap=sorted((a.motion/'work/frames').glob('Tap-*.png')); assert len(tap)==31
make('react_touch',normalized(tap),{'once':seg(1,len(tap))},timing=True)
# Preserve other accepted legacy data until its grab point/transition is calibrated.
# Use the already-supported external clip shards to avoid reading the entire frame-map at startup.
data['clipFiles']={}
for id,uris in maps.items():
    path=f'stage/clips/{id}.json'; raw=js(uris); assert len(raw)<16*1024*1024,(path,len(raw))
    contents[path]=raw;data['clipFiles'][id]=asset(path,raw)
contents['stage/chibi.json']=js(data);pkg['stage']['chibi']=asset('stage/chibi.json',contents['stage/chibi.json'])
preview=io.BytesIO();idle[0].save(preview,format='PNG');contents['preview.png']=preview.getvalue()
pkg['package_version']=a.version;pkg['files']=list(contents)
assert not a.output.exists()
with zipfile.ZipFile(a.output,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=4) as z:
    z.writestr('package.json',js(pkg))
    for n,b in contents.items():z.writestr(n,b)
print('pack',a.output,a.output.stat().st_size,sha(a.output.read_bytes()))
