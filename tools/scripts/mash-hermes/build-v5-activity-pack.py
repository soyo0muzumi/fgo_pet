import argparse,base64,copy,hashlib,io,json,pathlib,zipfile
from PIL import Image
import numpy as np
P=pathlib.Path
p=argparse.ArgumentParser();p.add_argument('--base',type=P,required=True);p.add_argument('--work',type=P,required=True);p.add_argument('--output',type=P,required=True);p.add_argument('--version',required=True);a=p.parse_args()
def js(x):return json.dumps(x,ensure_ascii=False,separators=(',',':')).encode()
def sha(x):return hashlib.sha256(x).hexdigest()
def asset(n,b):return {'path':n,'sha256':sha(b)}
def seg(lo,hi,loop=False):return {'start_frame':lo,'end_frame':hi,'playback':'loop' if loop else 'once'}
with zipfile.ZipFile(a.base) as z: contents={n:z.read(n) for n in z.namelist()}
pkg=json.loads(contents.pop('package.json')); data=json.loads(contents['stage/chibi.json']);clips=data['clips']; shards=data['clipFiles']
projections=json.loads((a.work/'thinking-projections.json').read_text(encoding='utf-8'))
paths=[a.work/'thinking'/f'{i:03}.png' for i in range(44)]
base=Image.open(paths[0]).convert('RGBA'); ref=base.getbbox(); k=416/(ref[3]-ref[1]); zoom=(round(512*k),round(512*k)); sx,sy=zoom[0]/512,zoom[1]/512
dx=round(250-(ref[0]+ref[2])/2*sx);dy=round(464-ref[3]*sy)
meta=[];uris={}
for i,f in enumerate(paths):
 orig=Image.open(f).convert('RGBA'); assert orig.size==(512,512)
 im=orig.resize(zoom,Image.Resampling.LANCZOS); box=im.getbbox();assert box and box[0]+dx>=0 and box[1]+dy>=0 and box[2]+dx<=512 and box[3]+dy<=512,(i,box,dx,dy)
 canvas=Image.new('RGBA',(512,512));canvas.alpha_composite(im,(dx,dy));b=canvas.getbbox();crop=canvas.crop(b);stream=io.BytesIO();crop.save(stream,format='WEBP',lossless=True,method=4);raw=stream.getvalue()
 arr=np.asarray(crop);dec=np.asarray(Image.open(io.BytesIO(raw)).convert('RGBA'));assert np.array_equal(arr[:,:,3],dec[:,:,3]) and np.array_equal(arr[arr[:,:,3]>0],dec[dec[:,:,3]>0])
 def pt(v):return [round(v[0]*sx+dx,3),round(v[1]*sy+dy,3)]
 pr=projections[str(i)];index=i+1
 uris[str(index)]='data:image/webp;base64,'+base64.b64encode(raw).decode()
 meta.append({'index':index,'body_origin_px':list(b[:2]),'alpha_bounds_px':list(b),'head_anchor':{'center_px':pt(pr['head_anchor']['center_px'])},'prop_sockets':{n:{'px':pt(x['px'])} for n,x in pr['prop_sockets'].items()}})
 assert all(0<=x<=512 for p in meta[-1]['prop_sockets'].values() for x in p['px'])
assert len(set(uris.values()))>=38
clips['thinking']={'schema':'chibi-clip/2','clip':'thinking','status':'rendered','output':{'fps':12,'frame_count':44,'width':512,'height':512},'face_overlay':{'enabled':False,'mode':'baked','eligible_segments':[]},'segments':{'entry':seg(1,10),'loop':seg(11,34,True),'exit':seg(35,44)},'frames':meta,'runtime_timing':True,'authored_facing':'front'}
path='stage/clips/thinking.json';contents[path]=js(uris);shards['thinking']=asset(path,contents[path])
# The accepted personal stage deliberately does not execute seated write/sleep.
# Required compatibility IDs now refer to the SAME standing rest shard, not stale appearances.
for clip in ['write','sleep']:
 old=shards[clip]['path'];assert old!=shards['sit']['path']
 del contents[old]
 doc=copy.deepcopy(clips['sit']);doc['clip']=clip;doc['standby_alias']=True
 if clip=='write':doc['segments']['rise']=seg(1,1)
 clips[clip]=doc;shards[clip]=copy.deepcopy(shards['sit'])
for act in pkg['stage']['actions']:
 if act['id']=='write_journal':act['description']='玛修在写入手记时保持安静站姿（不播放坐姿）'
contents['stage/chibi.json']=js(data);pkg['stage']['chibi']=asset('stage/chibi.json',contents['stage/chibi.json']);pkg['package_version']=a.version;pkg['files']=list(contents)
assert not a.output.exists()
with zipfile.ZipFile(a.output,'w',compression=zipfile.ZIP_DEFLATED,compresslevel=4) as z:
 z.writestr('package.json',js(pkg))
 for n,b in contents.items():z.writestr(n,b)
print('thinking',len(meta),'frames; shard',len(contents[path]),'bytes; alias',shards['sit']['path'])
print('pack',a.output.stat().st_size,sha(a.output.read_bytes()))
