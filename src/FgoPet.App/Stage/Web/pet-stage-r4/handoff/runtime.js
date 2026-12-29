import {makeMotion,Session,NODES,FRONT,IDLE,add,sub,mul,norm,clamp} from './motion-core.js';
const pet=document.querySelector('#pet');
const canvas=document.createElement('canvas');canvas.id='handoffCanvas';canvas.width=canvas.height=512;canvas.hidden=true;pet.append(canvas);
const ctx=canvas.getContext('2d',{alpha:true});
const card=document.createElement('img');card.id='handoffPaper';card.hidden=true;card.alt='';pet.append(card);
const loading={textContent:''};
const N=512;
function surface(){const c=document.createElement('canvas');c.width=c.height=N;return c;}
function compile(gl,type,source){let s=gl.createShader(type);gl.shaderSource(s,source);gl.compileShader(s);if(!gl.getShaderParameter(s,gl.COMPILE_STATUS))throw Error(gl.getShaderInfoLog(s));return s;}
const vert=`#version 300 es
in vec2 position;void main(){gl_Position=vec4(position,0.,1.);}`;
const frag=`#version 300 es
precision highp float;precision highp sampler2D;
uniform sampler2D a,b,forwardFlow,backwardFlow;uniform float u;out vec4 color;
vec2 vecAt(sampler2D f,vec2 p){
 vec2 q=(p+vec2(.5))*.5-vec2(.5);ivec2 lo=ivec2(floor(q));vec2 t=fract(q);
 ivec2 x=clamp(lo,ivec2(0),ivec2(255)),y=clamp(lo+ivec2(1),ivec2(0),ivec2(255));
 vec2 v00=texelFetch(f,x,0).rg,v10=texelFetch(f,ivec2(y.x,x.y),0).rg;
 vec2 v01=texelFetch(f,ivec2(x.x,y.y),0).rg,v11=texelFetch(f,y,0).rg;
 return 2.*mix(mix(v00,v10,t.x),mix(v01,v11,t.x),t.y);
}
vec4 at(sampler2D im,sampler2D f,vec2 p,float t){
 vec2 v=vecAt(f,p);vec2 m=vecAt(f,p-t*v);vec2 q=p-t*m;
 if(any(lessThan(q,vec2(-1.)))||any(greaterThan(q,vec2(512.))))return vec4(0.);
 return texture(im,(q+vec2(.5))/512.);
}
void main(){vec2 p=vec2(gl_FragCoord.x-.5,511.5-gl_FragCoord.y);
 float w=u*u*(3.-2.*u);color=mix(at(a,forwardFlow,p,u),at(b,backwardFlow,p,1.-u),w);}
`;
class BodyGPU{
 constructor(){
  this.canvas=surface();let gl=this.gl=this.canvas.getContext('webgl2',{alpha:true,premultipliedAlpha:true,antialias:false,preserveDrawingBuffer:true});
  if(!gl)throw Error('WebGL2 unavailable');
  let prog=this.prog=gl.createProgram();gl.attachShader(prog,compile(gl,gl.VERTEX_SHADER,vert));gl.attachShader(prog,compile(gl,gl.FRAGMENT_SHADER,frag));gl.linkProgram(prog);if(!gl.getProgramParameter(prog,gl.LINK_STATUS))throw Error(gl.getProgramInfoLog(prog));
  gl.useProgram(prog);let buf=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,buf);gl.bufferData(gl.ARRAY_BUFFER,new Float32Array([-1,-1,1,-1,-1,1,1,1]),gl.STATIC_DRAW);
  let attr=gl.getAttribLocation(prog,'position');gl.enableVertexAttribArray(attr);gl.vertexAttribPointer(attr,2,gl.FLOAT,false,0,0);
  this.tex=Array.from({length:4},(_,i)=>{let t=gl.createTexture();gl.activeTexture(gl.TEXTURE0+i);gl.bindTexture(gl.TEXTURE_2D,t);
   for(let p of [gl.TEXTURE_WRAP_S,gl.TEXTURE_WRAP_T])gl.texParameteri(gl.TEXTURE_2D,p,gl.CLAMP_TO_EDGE);
   for(let p of [gl.TEXTURE_MIN_FILTER,gl.TEXTURE_MAG_FILTER])gl.texParameteri(gl.TEXTURE_2D,p,i<2?gl.LINEAR:gl.NEAREST);
   gl.uniform1i(gl.getUniformLocation(prog,['a','b','forwardFlow','backwardFlow'][i]),i);return t;});
  this.u=gl.getUniformLocation(prog,'u');this.plates=[surface(),surface()];this.pair=null;
  gl.disable(gl.BLEND);gl.viewport(0,0,N,N);
 }
 setPair(a,b,motion,assets){
  const gl=this.gl,key=a+'-'+b;if(this.pair===key)return;
  const flow=assets.flow(key);if(!flow)throw Error('Missing flow '+key);
  for(let i=0;i<2;i++){
   let p=this.plates[i],c=p.getContext('2d');c.clearRect(0,0,N,N);let [ref,[x,y]]=motion.frames[[a,b][i]].plate;c.drawImage(assets.im(ref),x,y);
   gl.activeTexture(gl.TEXTURE0+i);gl.bindTexture(gl.TEXTURE_2D,this.tex[i]);gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,true);gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,p);
   gl.activeTexture(gl.TEXTURE0+2+i);gl.bindTexture(gl.TEXTURE_2D,this.tex[2+i]);gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,false);gl.texImage2D(gl.TEXTURE_2D,0,gl.RG32F,256,256,0,gl.RG,gl.FLOAT,flow[i]);
  }
  this.pair=key;
 }
 draw(a,b,u,motion,assets){this.setPair(a,b,motion,assets);let gl=this.gl;gl.uniform1f(this.u,u);gl.drawArrays(gl.TRIANGLE_STRIP,0,4);return this.canvas;}
}
// Asset lifetime is one appearance. Prewarm the complete reachable graph (including
// reverse, overshoot, catch and withdrawal) before advertising native readiness.
// Unused authoring poses never consume decoded memory; no texture decode in rAF.
const MAX_DECODED=72*1024*1024, MAX_FLOW=32*1024*1024;
async function load(key,signal){
 const get=async p=>{let url=new URL('../character.bundle',import.meta.url);url.search='?handoff='+p+'&key='+key;let r=await fetch(url,{signal});if(!r.ok)throw Error(p+': '+r.status);return r;};
 const [data,meta,buffer,fi,fg]=await Promise.all([
  get('timeline.json').then(r=>r.json()),get('textures.json').then(r=>r.json()),
  get('textures.bin').then(r=>r.arrayBuffer()),get('flows.json').then(r=>r.json()),get('flows.gz').then(r=>r.arrayBuffer())]);
 if(data.size!==256||data.timeline?.length!==516||data.routes?.length!==16||Object.keys(meta).length>4000||
    buffer.byteLength>20*1024*1024||fg.byteLength>8*1024*1024)throw Error('Invalid handoff schema');
 const presentation=data.presentation??{scale:1,dx:0,dy:0};
 if(!presentation||!Number.isFinite(presentation.scale)||presentation.scale<.85||presentation.scale>1.2||
    !Number.isFinite(presentation.dx)||!Number.isFinite(presentation.dy)||Math.abs(presentation.dx)>64||Math.abs(presentation.dy)>64)throw Error('Invalid handoff presentation');
 data.presentation=presentation;
 const poses=new Set([...NODES,...Array.from({length:8},(_,i)=>120+i),...Array.from({length:19},(_,i)=>334+i)]);
 for(const route of data.routes){
  const [a,b,lo,hi]=route;
  if(route.length!==4||!route.every(Number.isInteger)||a<0||b<0||a>8||b>8||lo<377||hi>516||hi<=lo)throw Error('Invalid route');
  for(let i=lo;i<hi;i++)poses.add(i);
 }
 const refs=new Set([data.page]);
 for(const i of poses){const f=data.timeline[i];if(f.baked)refs.add(f.baked[0]);
  else {refs.add(f.plate[0]);if(f.pieces.length!==8)throw Error('Invalid pieces');for(const part of f.pieces)refs.add(part[0]);}}
 const entries=[...refs].map(n=>{const e=meta[n];if(!Array.isArray(e)||e.length!==4||!e.every(Number.isSafeInteger))throw Error('Missing texture');
  const [start,len,w,h]=e;if(start<0||len<20||start+len>buffer.byteLength||w<1||w>512||h<1||h>512)throw Error('Invalid texture extent');return [n,e];});
 let bytes=entries.reduce((a,[,[,,w,h]])=>a+w*h*4,0);
 if(bytes>MAX_DECODED)throw Error('Decoded texture budget exceeded');
 let flowSize=0;const fe=Object.entries(fi);
 if(fe.length!==52)throw Error('Invalid flow count');
 for(const [k,e] of fe){if(!/^\d+-\d+$/.test(k)||e.length!==2||e[0]!==flowSize||e[1]!==524288)throw Error('Invalid flow extent');flowSize+=e[1];}
 if(flowSize>MAX_FLOW)throw Error('Flow budget exceeded');
 // Do not let compressed input expand without a limit.
 let packed=new Uint8Array(flowSize),offset=0;const fr=new Blob([fg]).stream().pipeThrough(new DecompressionStream('gzip')).getReader();
 try{while(true){const {done,value}=await fr.read();if(done)break;if(offset+value.length>flowSize)throw Error('Flow expansion exceeded');packed.set(value,offset);offset+=value.length;}}
 finally{await fr.cancel().catch(()=>{});}
 if(offset!==flowSize)throw Error('Truncated flow');
 const pics=new Map;let index=0,failed=null;
 async function worker(){try{while(index<entries.length&&!failed&&!signal.aborted){let [n,[start,len,w,h]]=entries[index++],
  im=await createImageBitmap(new Blob([new Uint8Array(buffer,start,len)],{type:'image/webp'}),{premultiplyAlpha:'premultiply',colorSpaceConversion:'none'});
  if(signal.aborted||failed||im.width!==w||im.height!==h){im.close();throw Error('Decoded texture mismatch');}pics.set(n,im);}}
  catch(e){failed=e;}}
 await Promise.all(Array.from({length:8},worker));
 if(failed||signal.aborted||pics.size!==entries.length){for(const im of pics.values())im.close();throw failed||Error('Cancelled handoff preload');}
 const cachedFlow=new Map;
 return {data,im(n){let im=pics.get(n);if(!im)throw Error('Missing texture '+n);return im},
 flow(key){if(cachedFlow.has(key))return cachedFlow.get(key);let e=fi[key];if(!e)return null;let q=new Int16Array(packed.buffer,e[0],e[1]/2),n=256*256*2;
 let f=[Float32Array.from(q.subarray(0,n),v=>v/64),Float32Array.from(q.subarray(n),v=>v/64)];cachedFlow.set(key,f);if(cachedFlow.size>3)cachedFlow.delete(cachedFlow.keys().next().value);return f;},
 count:pics.size,bytes,flowSize,dispose(){for(const im of pics.values())im.close();pics.clear();cachedFlow.clear();packed=null;}};
}
function armTransform(points,k,offset,vec){
 let j=[0,1,2,0][k%4],b=points[j].slice(0,2),src=vec.slice(0,2),out=sub(points[j+1].slice(0,2),b);
 let da=k%4===3?0:Math.atan2(out[1],out[0])-Math.atan2(src[1],src[0]),c=Math.cos(da),s=Math.sin(da),m=[c,-s,s,c];
 if(k%4<2){let n=mul(src,1/Math.max(norm(src),1e-7)),f=clamp(norm(out)/Math.max(.01,norm(src)),.6,1.5)-1;
  let A=1+n[0]*n[0]*f,B=n[0]*n[1]*f,D=1+n[1]*n[1]*f;
  m=[c*A-s*B,c*B-s*D,s*A+c*B,s*B+c*D];}
 let [a,c2,b2,d]=m,x=b[0]+a*offset[0]+c2*offset[1]+.5-.5*(a+c2),y=b[1]+b2*offset[0]+d*offset[1]+.5-.5*(b2+d);
 return [a,b2,c2,d,x,y];
}
class Renderer{
 constructor(assets,motion){this.a=assets;this.m=motion;this.gpu=new BodyGPU;this.bones=false}
 render(index,aim=null,bones=this.bones){
  const f=this.m.record(index);ctx.setTransform(1,0,0,1,0,0);ctx.clearRect(0,0,N,N);
  if(f.baked){let [n,[x,y]]=f.baked;ctx.drawImage(this.a.im(n),x,y);return;}
  if(Array.isArray(index)){let [a,b,u]=index;ctx.drawImage(this.gpu.draw(a,b,u,this.m,this.a),0,0);}
  else{let [n,[x,y]]=f.plate;ctx.drawImage(this.a.im(n),x,y);}
  const chains=this.m.chains(index,aim);
  for(let k of this.m.data.order){let [n,offset,vec]=f.pieces[k];ctx.setTransform(...armTransform(chains[Math.floor(k/4)],k,offset,vec));ctx.drawImage(this.a.im(n),0,0);}
  ctx.setTransform(1,0,0,1,0,0);
  if(bones)for(let i=0;i<2;i++){let points=chains[i].slice(0,3);ctx.lineCap='round';ctx.lineJoin='round';
   for(let [w,c] of [[6,'#fff'],[2,i?'#d9448c':'#1aa082']]){ctx.strokeStyle=c;ctx.lineWidth=w;ctx.beginPath();points.forEach(([x,y],j)=>j?ctx.lineTo(x+.5,y+.5):ctx.moveTo(x+.5,y+.5));ctx.stroke();}
   for(let [x,y] of points){for(let [r,c] of [[8,'#fff'],[6,i?'#d9448c':'#1aa082']]){ctx.fillStyle=c;ctx.beginPath();ctx.arc(x+.5,y+.5,r,0,2*Math.PI);ctx.fill();}}}
 }
}

let A,M,R,S,sessionId=null,seq=0,verdict=null,clock=0,last='',raf=0,settled=false;
let geometrySent='',active=false,waiting=false,roleKey=null,loadAbort=null,epoch=0,suspended=false;
const command=(type,payload)=>StageHost.call(type,payload).catch(()=>null);
async function geometry(){
  if(!R||!roleKey||suspended)return;
  const rect=pet.getBoundingClientRect(),p=A.data.presentation;
  const registered=[rect.x+p.dx/512*rect.width,rect.y+p.dy/512*rect.height,rect.width*p.scale,rect.height*p.scale];
  const key=JSON.stringify([...registered,innerWidth,innerHeight,roleKey]);
  if(key===geometrySent)return;
  geometrySent=key;const current=epoch;
  try{await StageHost.call('character.handoff.geometry',{key:roleKey,rect:registered,viewport:[innerWidth,innerHeight]});
    if(current===epoch)pet.dataset.handoffReady='true';}
  catch{if(current===epoch){geometrySent='';pet.dataset.handoffReady='false';}}
}
let reached=false,gripped=false,stowed=false,side=0,lastSwitch=0;
function contact(){
  if(!sessionId||document.hidden||verdict===false||StageHost.motion?.matches)return;
  if(S.phase==='drag'){
    if(!reached && S.pose!==IDLE){
      reached=true;
      StageHost.propSound?.('reach',sessionId);
    }
    const x=S.aim?.[0]??S.xy.get(S.pose)?.[0];
    const next=x<112?-1:x>144?1:0;
    if(next && next!==side){
      const now=performance.now();
      if(side && now-lastSwitch>=250){
        StageHost.propSound?.('switch',sessionId);
        lastSwitch=now;
      }
      side=next;
    }
  }else if(S.phase==='carry' && !gripped && S.paper){
    gripped=true;
    StageHost.propSound?.('grip',sessionId);
  }else if(S.phase==='settle' && settled && verdict===true && !stowed && S.paper===null){
    stowed=true;
    StageHost.propSound?.('stow',sessionId);
  }
}
function draw(force=false){
  const confirm = S.phase==='settle' && verdict===true && !settled && !document.hidden;
  let key=JSON.stringify([S.display,S.aim]);if(force||confirm||key!==last){try{R.render(S.display,S.aim,false);last=key;}catch(e){broken(e);return;}}
  if(S.active||S.paper===null||S.scale<.05)card.hidden=true;
  else{card.hidden=false;const [x,y]=S.paper,p=A.data.presentation;card.style.width=29/256*100*S.scale*p.scale+'%';card.style.left=(x*p.scale+p.dx/2)/256*100+'%';card.style.top=(y*p.scale+p.dy/2)/256*100+'%';}
  pet.dataset.handoffPhase=S.phase;
  contact();
  if(confirm){settled=true;command('character.handoff.phase',{sessionId,phase:'settled'});}
}
function finish(){
  const id=sessionId;
  active=false;waiting=false;sessionId=null;verdict=null;clock=0;last='';card.hidden=canvas.hidden=true;pet.classList.remove('handoff-active');pet.dataset.handoffPhase='idle';
  if(id)command('character.handoff.phase',{sessionId:id,phase:'idle'});
  window.dispatchEvent(new Event('stage-handoff-end'));
}
function reject(reason){
  if(S.active)S.cancel(reason);
  else if(S.phase!=='idle'){S.result='cancel';S.paper=null;S.age=0;S.set_phase('withdraw');}
}
function loop(t){
  if(!active)return;
  const dt=1000/(S.phase==='settle'?24:32);
  if(!clock)clock=t;
  if(t>=clock){
    // Front carry pose holds without happy frames until native confirms draft transaction.
    if(S.phase==='settle'&&verdict===null){waiting=true;pet.dataset.handoffPhase='pending';}
    else {waiting=false;S.step();draw();}
    clock+=dt;if(t-clock>dt)clock=t+dt;
  }
  if(!active)return;
  if(S.phase==='idle'){finish();return;}
  raf=requestAnimationFrame(loop);
}
function start(m){
  if(active||!R||pet.dataset.handoffReady!=='true'||S.phase!=='idle')return;
  sessionId=m.sessionId;seq=m.seq;verdict=null;active=true;last='';settled=false;
  reached=gripped=stowed=false;side=lastSwitch=0;
  S.begin();S.move([m.x,m.y],m.inside);canvas.hidden=false;pet.classList.add('handoff-active');draw(true);clock=0;raf=requestAnimationFrame(loop);
}
StageHost.on('character.handoff',m=>{
  if(!R||!m.sessionId||!Number.isSafeInteger(m.seq))return;
  if(m.event==='enter'){start(m);return;}
  if(!active||m.sessionId!==sessionId||m.seq<=seq)return;seq=m.seq;
  if(m.event==='move'){S.move([m.x,m.y],m.inside);draw();}
  else if(m.event==='drop'){S.release([m.x,m.y],m.inside);draw();}
  else if(m.event==='result'){
    verdict=m.ok===true;
    if(!verdict)reject(m.reason||'attachment-failed');
  }else if(m.event==='cancel'){verdict=false;reject(m.reason||'cancel');}
});
function broken(e){pet.dataset.handoffFailure=String(e);const key=roleKey;dispose();if(key)command('character.handoff.unavailable',{key});console.warn('HANDOFF_UNAVAILABLE',String(e));}
function resetVisual(){if(active){cancelAnimationFrame(raf);S.reset();finish();}geometrySent='';pet.dataset.handoffReady='false';}
function dispose(){resetVisual();delete pet.dataset.handoffDecodedBytes;delete pet.dataset.handoffDecodedCount;delete pet.dataset.handoffFlowBytes;if(R){const gl=R.gpu.gl;gl.getExtension('WEBGL_lose_context')?.loseContext();}A?.dispose();A=M=R=S=null;card.removeAttribute('src');}
StageHost.on('character.handoff.reset',e=>{pet.dataset.handoffResetReason=e.reason||'';resetVisual();requestAnimationFrame(geometry);});
StageHost.on('character.suspend',e=>{suspended=e.suspended===true;if(suspended)resetVisual();else requestAnimationFrame(geometry);});
StageHost.on('character.preferences',()=>{geometrySent='';requestAnimationFrame(geometry);});
new ResizeObserver(geometry).observe(pet);window.addEventListener('resize',geometry);
export async function configure(key){
 if(roleKey===key&&(R||loadAbort)){if(R)geometry();return;}
 const current=++epoch;loadAbort?.abort();loadAbort=null;dispose();roleKey=key;
 if(!key)return;
 const controller=new AbortController();loadAbort=controller;
 try{
  const assets=await load(key,controller.signal);
  if(current!==epoch){assets.dispose();return;}
    A=assets;M=makeMotion(A.data);S=new Session(M);R=new Renderer(A,M);
  const pfx=A.data.presentation;canvas.style.transformOrigin='0 0';
  canvas.style.transform='translate('+pfx.dx/512*100+'%, '+pfx.dy/512*100+'%) scale('+pfx.scale+')';
  const gpu=R.gpu;gpu.canvas.addEventListener('webglcontextlost',()=>{if(R?.gpu===gpu)broken('WebGL context lost');});
  const p=A.im(A.data.page),c=document.createElement('canvas');c.width=p.width;c.height=p.height;c.getContext('2d').drawImage(p,0,0);card.src=c.toDataURL('image/png');
  pet.dataset.handoffDecodedBytes=String(A.bytes);pet.dataset.handoffDecodedCount=String(A.count);pet.dataset.handoffFlowBytes=String(A.flowSize);
  await geometry();
 }catch(e){if(current===epoch){pet.dataset.handoffFailure=String(e);dispose();console.warn('HANDOFF_UNAVAILABLE',String(e));}}
 finally{if(current===epoch)loadAbort=null;}
}
