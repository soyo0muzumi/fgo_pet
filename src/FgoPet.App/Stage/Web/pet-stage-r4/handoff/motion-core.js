export const NODES=Array.from({length:9},(_,i)=>30*i+7), FRONT=NODES[4], IDLE=120;
export const clamp=(v,a,b)=>Math.min(b,Math.max(a,v)), add=(a,b)=>a.map((x,i)=>x+b[i]), sub=(a,b)=>a.map((x,i)=>x-b[i]), mul=(a,s)=>a.map(x=>x*s), norm=a=>Math.hypot(...a), dot=(a,b)=>a.reduce((s,x,i)=>s+x*b[i],0), cross=(a,b)=>[a[1]*b[2]-a[2]*b[1],a[2]*b[0]-a[0]*b[2],a[0]*b[1]-a[1]*b[0]], mean=a=>mul(a.reduce(add),1/a.length), mix=(a,b,u)=>add(mul(a,1-u),mul(b,u));
const unit=a=>mul(a,1/Math.max(norm(a),1e-7)), limit=(a,r)=>mul(a,Math.min(1,r/Math.max(.00001,norm(a)))), ease=u=>{let v=clamp(u,0,1);return v*v*(3-2*v)};
const xy=a=>a.slice(0,2), range=(a,b)=>Array.from({length:b-a},(_,i)=>a+i);
const nearest=a=>a.reduce((k,v,i)=>v<a[k]?i:k,0);
const round=v=>Math.abs(v-Math.floor(v)-.5)<1e-12?(Math.floor(v)%2===0?Math.floor(v):Math.ceil(v)):Math.round(v);
function interp(x,a,b){if(x<=a[0])return b[0];if(x>=a.at(-1))return b.at(-1);let i=0;while(a[i+1]<x)i++;return b[i]+(b[i+1]-b[i])*(x-a[i])/(a[i+1]-a[i]);}
function solve(s,target,pole,ab){
 let [a,b]=ab,v=sub(target,s),d=clamp(norm(v),Math.abs(a-b)+.001,a+b-.001),u=unit(v);
 let k=(d*d+a*a-b*b)/(2*d),q=sub(pole,mul(u,dot(pole,u)));
 if(norm(q)<1e-5)q=cross(u,Math.abs(u[2])<.95?[0,0,1]:[0,1,0]);
 return [add(add(s,mul(u,k)),mul(unit(q),Math.sqrt(Math.max(0,a*a-k*k)))),add(s,mul(u,d))];
}
export function makeMotion(data){
 const frames=data.timeline.slice(); frames[37]={...frames[37],paper:data.overhead};
 function record(i){
  if(!Array.isArray(i))return frames[i];
  let [a,b,u]=i,f=frames[a],g=frames[b],r=u<=.5?f:g;
  return {...r,plate:i,rig:f.rig.map((line,j)=>line.map((v,k)=>mix(v,g.rig[j][k],u))),paper:f.paper.map((v,k)=>mix(v,g.paper[k],u))};
 }
 function chains(i,drag=null){
  const f=record(i); if(f.baked)return null;
  const delta=drag===null?[0,0]:mul(sub(drag,mean(f.paper)),2);
  return f.rig.map((line,side)=>{
   let [s,w,t,ab,pole]=line.map((x,k)=>k<4?mul(x,2):x.slice());
   let target=w.slice();
   if(drag!==null){
    let mid=(f.rig[0][0][0]+f.rig[1][0][0])*.5;
    let bias=clamp((drag[0]-mid)/(.24*256),-1,1)*(side===0?-1:1);
    let leader=.60+.40*bias*(1.5-.5*bias*bias);
    let shift=mul(delta,Math.min(.64,.080*512/Math.max(norm(delta),.001))*leader);
    target[0]+=shift[0];target[1]+=shift[1];
    let radius=Math.max(norm(sub(w,s)),(ab[0]+ab[1])*.974);
    if(norm(sub(target,s))>radius)target=add(s,mul(unit(sub(target,s)),radius));
    let start=unit(sub(w,s)),desired=target.slice(),lo=0,hi=1,[e0]=solve(s,w,pole,ab),pp=pole;
    for(let step=0;step<12;step++){
     let enddir=unit(sub(target,s)),axis=cross(start,enddir);
     pp=add(add(pole,cross(axis,pole)),mul(cross(axis,cross(axis,pole)),1/Math.max(.001,1+dot(start,enddir))));
     let [e1,w1]=solve(s,target,pp,ab),fpart=step===0?1:(lo+hi)*.5;
     let ratios=[[sub(e1,s),sub(e0,s)],[sub(w1,e1),sub(w,e0)]].map(([a,b])=>norm(xy(a))/Math.max(.001,norm(xy(b))));
     if(Math.min(...ratios)>.66&&Math.max(...ratios)<1.42){lo=fpart;if(step===0)break;}else hi=fpart;
     target=add(w,mul(sub(desired,w),.5*(lo+hi)));
    }
    pole=pp;
   }
   let [e,end]=solve(s,target,pole,ab);
   return [s,e,end,add(end,sub(t,w))];
  });
 }
 return {data,frames,record,chains,fingers(i,aim){return chains(i,aim).map(c=>mul(xy(c[3]),.5));}};
}
export class Session{
 constructor(p,emit=()=>{}){
  this.p=p;this.emit=emit;this.graph=new Map;
  for(let [a,b,lo,hi] of p.data.routes){
   let strand=[NODES[a],...range(lo,hi),NODES[b]];
   for(let j=0;j<strand.length-1;j++){let x=strand[j],y=strand[j+1];if(!this.graph.has(x))this.graph.set(x,new Set);if(!this.graph.has(y))this.graph.set(y,new Set);this.graph.get(x).add(y);this.graph.get(y).add(x);}
  }
  this.xy=new Map([...this.graph.keys()].map(i=>[i,mean(p.frames[i].paper)]));
  this.xy.set(NODES[1],mean(p.data.overhead));this.rows=[];
  for(let row=0;row<3;row++){
   let ids=[NODES[3*row]];
   for(let node of NODES.slice(3*row+1,3*row+3)){
    let a=NODES.indexOf(ids.at(-1)),b=NODES.indexOf(node);
    let [u,v,lo,hi]=p.data.routes.find(e=>(e[0]===a&&e[1]===b)||(e[0]===b&&e[1]===a));
    ids.push(...(u===a?range(lo,hi):range(lo,hi).reverse()),node);
   }
   let xs=ids.map(i=>this.xy.get(i)[0]);if(xs.some((x,i)=>i>0&&x<=xs[i-1]))throw Error('non-monotonic row');
   this.rows.push([ids,xs]);
  }
  this.ids=[...this.graph.keys()].sort((a,b)=>a-b);this.coords=this.ids.map(i=>this.xy.get(i));this.next=new Map;
  for(let goal of this.graph.keys()){
   let todo=[goal],next=new Map([[goal,goal]]);
   for(let k=0;k<todo.length;k++){let v=todo[k];for(let n of [...this.graph.get(v)].sort((a,b)=>a-b)){if(!next.has(n)){next.set(n,v);todo.push(n);}}}
   if(next.size!==this.graph.size)throw Error('disconnected graph');this.next.set(goal,next);
  }
  this.reset();
 }
 get display(){return this.sample??this.pose}
 get active(){return this.phase==='drag'||this.phase==='outside'}
 clear_track(){this.row=null;this.sample=null;this.progress=null;this.offset=[0,0];this.heading=[0,0];this.origin_y=null}
 set_phase(v){if(this.phase!==v){this.phase=v;this.emit('phase',v)}}
 reset(){this.clear_track();this.pose=IDLE;this.phase='idle';this.result=null;this.caught=0;this.paper=null;this.aim=null;this.age=0;this.scale=1;this.vel=[0,0];this.last=null;this.prev=null;this.focus=FRONT}
 begin(){if(this.phase!=='idle')return false;this.result=null;this.age=0;this.scale=1;this.aim=null;this.focus=FRONT;this.prev=this.last=null;this.vel=[0,0];this.clear_track();this.set_phase('outside');return true}
 move(point,inside){if(!this.active)return;this.paper=point.slice();this.set_phase(inside?'drag':'outside')}
 cancel(reason){if(this.active){this.result='cancel';this.paper=null;this.age=0;this.emit('cancel',reason);this.set_phase('withdraw')}}
 release(point,inside){
  if(!this.active)return;if(!inside){this.cancel('outside');return}
  this.move(point,true);this.start=this.paper.slice();this.lead=+(this.start[0]>=128);this.age=0;this.scale=1;this.set_phase('catch');this.reach=this.aim?.slice()??null;this.delay=0;
  if(this.pose<FRONT&&this.pose>=IDLE)this.delay=Math.min(4,FRONT-this.pose);
  let g=this.fingers().map(p=>sub(p,this.start).map(Math.abs)),close=g.some(([x,y])=>x<18&&y<15);
  this.flight=close?2:Math.max(4+this.delay,Math.min(10,Math.trunc(Math.min(...g.map(norm))/22)+3));if(close)this.vel=[0,0];
 }
 fingers(){return this.p.fingers(this.display,this.aim)}
 frontward(){this.sample=null;this.pose=this.graph.has(this.pose)?this.next.get(FRONT).get(this.pose):Math.min(FRONT,this.pose+1);this.aim=null}
 lane(p,delta){
  this.heading=add(mul(this.heading,.79),delta);let [dx,dy]=this.heading.map(Math.abs);
  if(this.row!==null){let drift=Math.abs(p[1]-this.origin_y);if((dy>Math.max(5,dx*.68)&&drift>8)||drift>17){this.row=null;this.progress=null;this.sample=null}}
  if(this.row===null&&dx>Math.max(.35,dy*1.55)){this.row=p[1]<97?0:p[1]>174?2:1;this.origin_y=p[1]}
  if(this.row===null)return false;
  let [ids,xs]=this.rows[this.row],indices=range(0,xs.length);
  if(!ids.includes(this.pose)){this.focus=ids[nearest(xs.map(x=>Math.abs(x-p[0])))];return false}
  if(this.progress===null)this.progress=ids.indexOf(this.pose);
  let old=this.progress,at=interp(old,indices,xs),dest=interp(p[0],xs,indices),target=interp(clamp(p[0],at-9,at+9),xs,indices);
  this.progress=old+clamp(target-old,-1,1);this.focus=ids[round(dest)];this.pose=ids[round(this.progress)];this.prev=null;
  let j=Math.min(Math.trunc(this.progress),ids.length-2),left=ids[j],right=ids[j+1],u=this.progress-j;
  this.sample=.00001<u&&u<.99999?[left,right,round(u*1e5)/1e5]:null;
  let origin=mix(this.xy.get(left),this.xy.get(right),u),wanted=limit([0,p[1]-origin[1]],17);
  this.offset=add(this.offset,limit(sub(wanted,this.offset),2.5));this.aim=norm(this.offset)>.05?add(origin,this.offset):null;return true;
 }
 follow(){
  if(this.paper===null)return;let delta=this.last===null?[0,0]:sub(this.paper,this.last);
  if(this.last!==null)this.vel=limit(add(mul(this.vel,.42),mul(delta,.58)),14);
  this.last=this.paper.slice();
  if(!this.graph.has(this.pose)){this.pose=Math.min(FRONT,this.pose+(this.pose<124?2:1));return}
  let p=[clamp(this.paper[0],30,226),clamp(this.paper[1],18,224)];if(this.lane(p,delta))return;
  if(this.row===null){let d=this.coords.map(x=>norm(sub(x,p))),best=nearest(d);if(d[best]+1.7<norm(sub(this.xy.get(this.focus),p)))this.focus=this.ids[best]}
  let old=this.pose,nxt=this.next.get(this.focus).get(old);
  if(nxt!==old&&nxt===this.prev)this.prev=null;else{this.prev=old!==nxt?old:null;this.pose=nxt}
  let wanted=limit(sub(p,this.xy.get(this.pose)),17),bias=add(this.offset,limit(sub(wanted,this.offset),5));
  this.offset=bias;this.aim=norm(bias)>.05?add(this.xy.get(this.pose),bias):null;
 }
 grip(){
  let tips=this.fingers(),hand=this.lead;
  if(norm(sub(tips[1-hand],this.start))+12<norm(sub(tips[hand],this.start)))hand=1-hand;
  let delta=norm(sub(this.xy.get(this.pose)??this.xy.get(FRONT),this.xy.get(FRONT))),blend=ease(1-delta/46),hold=add(tips[hand],[hand===0?8:-8,-5]);
  return mix(hold,sub(mean(tips),[0,8]),blend);
 }
 step(){
  if(this.phase==='idle')return;this.age++;
  if(this.active)this.follow();
  else if(this.phase==='catch'){
   if(!this.graph.has(this.pose))this.pose=Math.min(FRONT,this.pose+2);
   if(this.reach!==null){let origin=this.xy.get(this.pose);if(this.sample!==null){let [a,b,u]=this.sample;origin=mix(this.xy.get(a),this.xy.get(b),u)}this.aim=add(origin,mul(sub(this.reach,origin),1-ease(this.age/this.flight)))}
   let u=Math.min(1,this.age/this.flight),hold=this.grip();this.paper=add(mix(this.start,hold,ease(u)),mul(this.vel,3*u*(1-u)**2));this.scale=1+.34*ease(u);
   if(this.age>=this.flight){this.set_phase('carry');this.age=0}
  }else if(this.phase==='carry'){
   if(this.age>2)this.frontward();this.paper=this.grip();
   if(this.pose===FRONT&&this.age>=4){this.age=0;this.caught++;this.set_phase('settle')}
  }else if(this.phase==='settle'){
   let f=Math.trunc(this.age/2);this.pose=Math.min(352,334+f);this.aim=null;
   if(f>=12)this.paper=null;else{this.paper=mean(this.p.frames[this.pose].paper);this.scale=1.34*(1-ease((this.age-18)/6))}
   if(f>=18){this.result='ok';this.rest()}
  }else if(this.phase==='withdraw'){
   if(this.age<=2)return;
   if(this.graph.has(this.pose)&&this.pose!==FRONT)this.frontward();
   else{this.sample=null;this.aim=null;this.pose=Math.max(IDLE,this.pose-1);if(this.pose===IDLE)this.rest()}
  }
 }
 rest(){this.clear_track();this.aim=this.paper=null;this.pose=IDLE;this.scale=1;this.set_phase('idle')}
}
