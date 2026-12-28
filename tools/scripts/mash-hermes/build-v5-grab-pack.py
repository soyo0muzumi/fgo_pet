import argparse,base64,hashlib,io,json,math,zipfile
from pathlib import Path
from PIL import Image
import numpy as np
p=argparse.ArgumentParser()
p.add_argument('--base',type=Path,required=True);p.add_argument('--work',type=Path,required=True);p.add_argument('--pilots',type=Path,required=True);p.add_argument('--output',type=Path,required=True);p.add_argument('--version',required=True)
a=p.parse_args();r=a.pilots;o=a.work
def js(x):return json.dumps(x,ensure_ascii=False,separators=(',',':')).encode()
def sha(b):return hashlib.sha256(b).hexdigest()
def asset(path,b):return {'path':path,'sha256':sha(b)}
def seg(start,end,loop=False):return {'start_frame':start,'end_frame':end,'playback':'loop' if loop else 'once'}
with zipfile.ZipFile(a.base) as z:contents={n:z.read(n) for n in z.namelist()}
pkg=json.loads(contents.pop('package.json')); data=json.loads(contents['stage/chibi.json']); clips=data['clips'];shards=data['clipFiles']
def drop(id):
 old=shards.pop(id,None);clips.pop(id,None)
 if old and not any(v['path']==old['path'] for v in shards.values()):contents.pop(old['path'],None)
for id in ('drag-land','ankle-drag','drag_head','drag_collar','drag_torso','drag_hand','drag_leg','land_dizzy'):drop(id)
def enc(im):
 box=im.getbbox();assert box and all(0<=v<=512 for v in box)
 crop=im.crop(box);b=io.BytesIO();crop.save(b,format='WEBP',lossless=True,method=3)
 raw=b.getvalue();x=np.asarray(crop);y=np.asarray(Image.open(io.BytesIO(raw)).convert('RGBA'))
 assert np.array_equal(x[:,:,3],y[:,:,3]) and np.array_equal(x[x[:,:,3]>0],y[x[:,:,3]>0])
 return 'data:image/webp;base64,'+base64.b64encode(raw).decode(),list(box[:2]),list(box)
def midpoint(x,y):return [(x[0]+y[0])/2,(x[1]+y[1])/2]
def anchor(b,kind,side=None):
 if kind=='head':
  a,z=b['head.x'];return [z[0]+(z[0]-a[0])*.18,z[1]+(z[1]-a[1])*.18]
 if kind=='collar':return b['c_neck.x'][0]
 if kind=='wrist':return b['hand.'+side[0]][0]
 if kind=='ankle':return b['foot.'+(side or 'r')][0]
def load(name):return json.loads((o/(name+'-projections.json')).read_text())
def files(name,folder):return sorted((r/name/folder).glob('*.png'))
def imagebox(im):return im.getbbox()
def align(frames,projection,kind,side=None,reference=None):
 # Fixed character scale. Remove only the global scripted translation between the take's
 # start/end (mouse owns the movement), preserve the pose and vertical descent.
 root=Image.open(reference or frames[0]).convert('RGBA'); ref=root.getbbox(); initial=Image.open(frames[0]).getbbox(); last=Image.open(frames[-1]).getbbox()
 k=416/(ref[3]-ref[1]); ox=250-(ref[0]+ref[2])/2*k;oy=464-ref[3]*k
 endx=250-(last[0]+last[2])/2*k;endy=464-last[3]*k
 startx=ox;starty=oy
 if kind=='dizzy':startx=endx;starty=endy
 # For inverted / angled takes, retain camera trajectory and interpolate the final
 # ground alignment gradually. Only when bounds require it, nudge the crop into canvas.
 for i,f in enumerate(frames):
  im=Image.open(f).convert('RGBA')
  zoom=(round(im.width*k),round(im.height*k)); rz=im.resize(zoom,Image.Resampling.LANCZOS)
  sx=zoom[0]/im.width;sy=zoom[1]/im.height
  b=rz.getbbox();assert b[2]-b[0]<=504 and b[3]-b[1]<=504,(f,b)
  t=i/max(1,len(frames)-1)
  tt=t*t*(3-2*t)
  x=round(startx+(endx-startx)*tt);y=round(starty+(endy-starty)*tt)
  x=max(4-b[0],min(508-b[2],x));y=max(4-b[1],min(508-b[3],y))
  canvas=Image.new('RGBA',(512,512));canvas.alpha_composite(rz,(x,y))
  def mappt(v):return [round(v[0]*sx+x,3),round(v[1]*sy+y,3)]
  m={}
  if projection:
   bones=projection[str(i)]
   grab=mappt(anchor(bones,kind,side));m['grab_anchor_px']=grab
   if kind=='ankle':m['grab_alt_px']=mappt(anchor(bones,kind,'l'))
   m['head_anchor']={'center_px':mappt(midpoint(*bones['head.x']))}
   m['prop_sockets']={'hand_socket_l':{'px':mappt(bones['hand.l'][0])},'hand_socket_r':{'px':mappt(bones['hand.r'][0])}}
  yield canvas,m
def silhouette(im,point):
 # Comparison in grab-relative coordinates, low-res only for matching, not presentation.
 a=np.asarray(im); out=Image.new('RGBA',(512,512));out.alpha_composite(im,(round(256-point[0]),round(70-point[1])))
 return np.asarray(out.resize((64,64),Image.Resampling.BILINEAR),dtype=np.float32)/255
def make(id,takes,default,kind):
 frames=[];maps={};segments={};tracks={};comparisons=[];images=[]
 for name,seq,proj,side,cut,ref in takes:
  n=len(seq); lift,hs,he,land=cut;assert 0<=lift<=hs<=he<land<n
  first=len(frames)+1
  track={'first':first,'lift_end':first+lift,'hold_start':first+hs,'hold_end':first+he,'land_start':first+land,'last':first+n-1}
  tracks[name]=track
  for j,(im,meta) in enumerate(align(seq,proj,kind,side,ref)):
   idx=first+j; uri,origin,bbox=enc(im);maps[str(idx)]=uri
   if 'grab_anchor_px' in meta:
    assert all(0<=v<=512 for v in meta['grab_anchor_px']),(id,j,meta)
    comparisons.append((idx,silhouette(im,meta['grab_anchor_px'])))
   frames.append({'index':idx,'body_origin_px':origin,'alpha_bounds_px':bbox,**meta})
  segments[name+'_lift']=seg(first,track['lift_end']);segments[name+'_hold']=seg(track['hold_start'],track['hold_end'],True);segments[name+'_land']=seg(track['land_start'],track['last'])
 d=tracks[default];segments.update(lift=seg(d['first'],d['lift_end']),hold=seg(d['hold_start'],d['hold_end'],True),land=seg(d['land_start'],d['last']))
 # All candidate switches and release entry points are precomputed using the authored image
 # silhouettes, registered to the calibrated grip. Nearest valid frame -> continuous source.
 comp=dict(comparisons);matching={}
 for idx,im in comp.items():
  per={}
  for t,track in tracks.items():
   def best(start,end):
    return min(range(start,end+1),key=lambda j:float(np.mean((im-comp[j])**2)))
   per[t]=[best(track['hold_start'],track['hold_end']),best(max(track['hold_start'],track['land_start']-5),track['land_start']-1)]
  matching[str(idx)]=per
 authored={'schema':'stage-grab/1','kind':kind,'default_track':default,'tracks':tracks,'matches':matching}
 if kind=='ankle':authored['alternate_ankle']=True
 doc={'schema':'chibi-clip/2','clip':id,'status':'rendered','output':{'fps':12,'frame_count':len(frames),'width':512,'height':512},'face_overlay':{'enabled':False,'mode':'baked','eligible_segments':[]},'segments':segments,'frames':frames,'runtime_timing':True,'authored_facing':'front','authored_drag':authored}
 assert len(frames)<=240
 raw=js(maps);print(id,len(frames),'shard MiB',round(len(raw)/2**20,2),flush=True)
 assert len(raw)<16*1024*1024,(id,len(raw))
 path=f'stage/clips/{id}.json';contents[path]=raw;shards[id]=asset(path,raw);clips[id]=doc
# head
h=files('Mash-V5-HeadLift-Pilot-1222','natural_frames');make('drag_head',[('main',h,load('head')['natural_frames'],None,(8,9,42,43),None)],'main','head')
# The collar takes deliberately retain the approved angled camera. All use the same
# scale measured from the right take, while each final standing pose aligns to P5A.
c=load('collar');cr=files('Mash-V5-Collar-Pilot-1222','frames_angle/right')
ct=[]
for name,cuts in [('right',(11,12,36,37)),('left',(0,0,19,20)),('up',(0,0,21,22)),('down',(0,0,18,19))]:
 f=files('Mash-V5-Collar-Pilot-1222','frames_angle/'+name);assert len(c[name])==len(f)
 ct.append((name,f,c[name],None,cuts,cr[0]))
make('drag_collar',ct,'right','collar')
# Required legacy alias points to identical data; no duplicate frame bytes.
import copy
clips['drag-land']=copy.deepcopy(clips['drag_collar']);clips['drag-land']['clip']='drag-land';shards['drag-land']=dict(shards['drag_collar'])
w=load('wrist');wt=[]
for name in ['right','left']:
 f=files('Mash-V5-Wrist-Pilot-1222','frames_'+name);wt.append((name,f,w['frames_'+name],name,(8,9,37,38),None))
make('drag_hand',wt,'right','wrist')
ank=files('Mash-V5-Ankle-Pilot-1222','frames');make('drag_leg',[('main',ank,load('ankle')['frames'],None,(21,22,52,53),None)],'main','ankle')
# Dizzy recovery after the normal landing, use the already approved wobble from its standing portion.
d=files('Mash-V5-Dizzy-Pilot-1222','frames')[12:]; ds={};df=[]
for idx,(im,meta) in enumerate(align(d,None,'dizzy',reference=d[-1]),1):
 u,origin,bbox=enc(im);ds[str(idx)]=u;df.append({'index':idx,'body_origin_px':origin,'alpha_bounds_px':bbox})
id='land_dizzy';path=f'stage/clips/{id}.json';raw=js(ds);contents[path]=raw;shards[id]=asset(path,raw)
clips[id]={'schema':'chibi-clip/2','clip':id,'status':'rendered','output':{'fps':12,'frame_count':len(df),'width':512,'height':512},'face_overlay':{'enabled':False,'mode':'baked','eligible_segments':[]},'segments':{'once':seg(1,len(df))},'frames':df,'authored_facing':'front','runtime_timing':True}
# Add actual foot sockets to the idle metadata using the frontend reference alignment.
# These are the projected V5 front ankle bones, not old normalized bounds.
for f in clips['sit']['frames']:
 f['prop_sockets']['ankle_socket_l']={'px':[282,442]}
 f['prop_sockets']['ankle_socket_r']={'px':[226,442]}
# Preserve the separately approved red anger mark on ankle recovery.
fxFolder=r/'Mash-V5-Ankle-Pilot-1222'
base=Image.open(fxFolder/'frames/000.png').getbbox();k=416/(base[3]-base[1])
for item in json.loads((fxFolder/'anger_fx_timing.json').read_text()):
    i=item['frame'];f=clips['drag_leg']['frames'][i]
    im=Image.open(fxFolder/'frames'/f'{i:03}.png').convert('RGBA')
    zoom=(round(im.width*k),round(im.height*k));rz=im.resize(zoom,Image.Resampling.LANCZOS);box=rz.getbbox()
    dx=f['alpha_bounds_px'][0]-box[0];dy=f['alpha_bounds_px'][1]-box[1]
    sx=zoom[0]/im.width;sy=zoom[1]/im.height
    x=round(item['x']*sx+dx,3);y=round(item['y']*sy+dy,3);size=round(item['size']*sx,3)
    assert 0<=x<=512-size and 0<=y<=512-size
    f['approved_fx']={'id':'anger_fx','origin_px':[x,y],'size_px':size}
data['propUris']['anger_fx']='data:image/png;base64,'+base64.b64encode((fxFolder/'anger_fx.png').read_bytes()).decode()
contents['stage/chibi.json']=js(data);pkg['stage']['chibi']=asset('stage/chibi.json',contents['stage/chibi.json']);pkg['package_version']=a.version;pkg['files']=list(contents)
assert not a.output.exists()
with zipfile.ZipFile(a.output,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=4) as z:
 z.writestr('package.json',js(pkg))
 for n,b in contents.items():z.writestr(n,b)
print(a.output,a.output.stat().st_size,sha(a.output.read_bytes()),flush=True)
