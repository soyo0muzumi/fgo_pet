'use strict';
// Analytic six-layer shader from the approved V5 face rig. Input UV coordinates
// refer to its 2400 x 1920 face material. All executable code stays in the host.
const StageFace = (() => {
const clamp=x=>Math.min(1,Math.max(0,x));
const smooth=x=>{x=clamp(x);return x*x*(3-2*x)};
const fade=(t,start,end)=>smooth((t-start)/(end-start));
const mix=(a,b,k)=>a+(b-a)*k;
const visible=(distance,w=4)=>smooth(.5+distance/(w*2));
const lower=[1129,1133,1165,1188,1205,1222,1230,1237,1242,1244,1245,1245,1243,1239,1234,1227,1214,1199,1175,1147,1089,1085,1076];
const upper=[1122,1090,1069,1055,1044,1035,1028,1024,1021,1019,1017,1017,1018,1020,1022,1027,1033,1042,1050,1059,1069,1074,1075];
const lash=[6,18,22,24,26,30,31,32,33,34,37,37,37,37,37,37,37,34,36,36,21,10,0];
function lookup(table,x){
 const f=clamp((x-1320)/330)*22, i=Math.min(21,Math.floor(f)), a=f-i;
 const p=table[i],q=table[i+1],l=table[Math.max(i-1,0)],r=table[Math.min(22,i+2)];
 return p+.5*a*((q-l)+a*((2*l-5*p+4*q-r)+a*(3*(p-q)+r-l)));
}
function rig(state,moodImages,layer=-1){
 const {joy:j,shy:s,surprise:e,x:gaze,y:gazeV,blink:b,light,breathe}=state;
 const [j0,s0,e0]=state.cheeks;
 const [jm,sm,em]=state.lips;
 const smile=smooth(j),lowered=smooth(s);
 const lookX=19*Math.min(1.7,Math.max(-1.7,gaze))*(1-.38*e);
 const lookY=12*Math.min(1.5,Math.max(-1.4,gazeV))*(1-.39*e);
 const radius=(1-.327*e-.022*s);
 const irisY=1142+lookY+13*s-8*e-3*j;
 const curveLift=smile*.97;
 let r=0,g=0,blue=0,alpha=0;
 const sample=new Float32Array(4);
 function over(rr,gg,bb,a){
  if(a<=0)return;
  a=Math.min(a,1);
  r=r*(1-a)+a*rr;g=g*(1-a)+a*gg;blue=blue*(1-a)+a*bb;alpha+=a*(1-alpha);
 }
 function pigment(id,x,y,w){
  if(w<=.0001)return;
  // Sample the paired cheek paints in the fitted UV frame.
  let u=Math.max(0,(x-1200)*.5-.5),v=(y-804)*.5-.5;
  if(u<0||u>=254||v<0||v>=319)return;
  const i=u|0,l=v|0,sx=u-i,sy=v-l,pix=moodImages[id];
  const f=(l*256+i)*4;
  for(let ch=0;ch<4;ch++){
   const at=f+ch;
   sample[ch]=mix(mix(pix[at],pix[at+4],sx),mix(pix[at+1024],pix[at+1028],sx),sy);
  }
  over(sample[0],sample[1],sample[2],sample[3]*w/255);
 }
 function glint(x,y,rx,ry,a=1){
  if(a<.001)return;
  const d=1-((x/rx)**2+(y/ry)**2);
  over(255,254,255,visible(d,.43)*a)
 }
 function gem(dx,dy){
  let x=dx/108,y=dy/129,d=Math.sqrt(x*x+y*y);
  if(d>1.07)return;
  const k=visible(1-d,.042);
  const a=fade(y,-1,-.13),p=fade(y,-.12,.75);
  const ray=fade(y,.08,.51)*fade(y,1,.7)*Math.sin(Math.atan2(x,y)*30);
  const rim=fade(d,.89,1.);
  let cr=80+a*28+p*122+ray*10, cg=42+a*23+p*136+ray*17, cb=118+a*37+p*91+ray*7;
  cr=mix(cr,64+62*p,rim);cg=mix(cg,30+48*p,rim);cb=mix(cb,91+46*p,rim);
  const pupils=Math.sqrt((x/.214)**2+((y-.054)/.321)**2);
  if(pupils<1.15){
   const q=fade(pupils,1.13,.91),inner=fade(pupils,.836,.691),t=fade(y,-.25,.28)*inner;
   cr=mix(cr,74+126*t,q);cg=mix(cg,39+112*t,q);cb=mix(cb,107+118*t,q)
  }
  over(cr,cg,cb,k);
  glint(dx+45,dy+38,15.6,16.5);
  glint(dx-39,dy+33,7.3,7.8,.92);
  glint(dx-55,dy-47,6.5,8,.94);
  glint(dx+65,dy-61,5,9,.92);
  glint(dx+24,dy-56,4,5,.83*s);
  if(j>.001){
   const size=48*(.72+.28*light)*Math.sqrt(j);
   const d0=Math.abs(dx+.5)/size,d1=Math.abs(dy-28)/size;
   const star=1-(d0+d1+4.3*d0*d1);
   over(255,223,249,.47*j*fade(star,-2.7,.8));
   over(255,252,230,j*visible(star,.27));
   const xx=Math.abs(dx-50),yy=Math.abs(dy+36);
   over(255,255,255,.98*j*visible(18-xx-yy-xx*yy*.25,6))
  }
 }
 function pixel(u,v,output){
  r=g=blue=alpha=0;
  const side=u>1200?1:-1,x=1200+Math.abs(u-1200);
  if((layer<0||layer===0)&&v>807&&v<1419){
   pigment(0,x,v-15,j0*.65);pigment(1,x,v-13,s0*.92*fade(v,1218,1288));pigment(2,x,v,e0*.64);
  }
  if(v>829&&v<1010&&x>=1316&&x<=1630&&(layer<0||layer===1)){
   const t=(x-1333)/289,q=2*t-1;
   const center=949+23*q*q-24*j-48*e+5*s;
   const y=center+q*(2+6*j-2*e+27*s)+s*6*Math.sin(t*3);
   const thick=(5.8+1.65*s+2.35*e+1.2*j)*(.12+.88*Math.sqrt(Math.max(0,1-q*q)));
   over(125,81,106,visible(thick-Math.abs(v-y),4.3)*fade(t,-.014,.073)*fade(t,1,.91)*.94)
  }
  if(x>=1304&&x<=1661&&v>925&&v<1294&&(layer<0||layer>=2&&layer<=4)){
   const q=clamp((x-1319)/300),zone=4*q*(1-q);
   // Shape varies analytically, the same single lash closes over a moving iris.
   const upper0=lookup(upper,x),bottom0=lookup(lower,x);
   // Soften the outer third of a downcast lid. Do not rotate the lash as the iris glances aside.
   const downLid=1105-13*zone+9*q-12*fade(x,1590,1648);
   let top=mix(upper0+zone*(14*j-24*e+1.6*breathe),downLid,.87*lowered);
   let bottom=bottom0+zone*(-15*j-4*s+3*e);
   const shutLine=1139+zone*(78-134*curveLift)-11*q;
   const wing=fade(x,1580,1648);
   const width=lookup(lash,x)*(1+s*(-.13)+j*.04)*(1-.21*b);
   const center=mix(top+.5*width,shutLine-9*wing,b);
   const lashTop=center-width*.5;
   const lashBottom=center+width*.5;
   bottom=mix(bottom,shutLine,b);
   const gate=visible(x-1326,4)*visible(1606-x,6);
   const hole=gate*visible(v-lashBottom+4,4)*visible(bottom-v,4)*fade(bottom-lashBottom,0,9);
   if(hole>0){
    if(layer<0||layer===2){
     const dark=fade(v-lashBottom,64,0);
     over(251-43*dark,248-51*dark,253-33*dark,hole);
    }
    if(layer<0||layer===3){
     const savedR=r,savedG=g,savedB=blue,savedA=alpha;
     gem((x-1477-side*lookX)/radius,(v-irisY)/radius);
     r=mix(savedR,r,hole);g=mix(savedG,g,hole);blue=mix(savedB,blue,hole);alpha=mix(savedA,alpha,hole);
    }
   }
   if(layer<0||layer===4){
    const w=visible(x-1317,5)*visible(1649-x,4);
    const strip=visible(Math.min(v-lashTop,lashBottom-v),4.1);
    const tail=fade(x,1606,1597)*fade(x,1580,1604)*(1-b);
    const curl=visible(bottom-v,5)*visible(v-lashBottom+7,3)*tail;
    over(58,33,54,w*Math.max(strip,curl));
    const crease=visible(2.45-Math.abs(v-lashTop+21),4.1);
    over(148,93,103,crease*(1-.94*b)*.60*fade(q,.11,.22)*fade(q,.97,.86));
    const line=visible(1.9-Math.abs(v-bottom),4.7);
    over(142,82,105,line*(1-b)*.71*fade(q,.16,.36)*fade(q,.87,.73))
   }
  }
  if((layer<0||layer===5)&&v>1351&&v<1541&&x<1337){
   const dx=u-(1198+sm*7), w=67+41*jm-5*sm-19*em;
   let f=dx/w,t=1-f*f;
   if(t>-.13){
    const h=Math.sqrt(Math.max(0,t));
    const wave=Math.sin(f*4.95)*9.6*sm;
    const top=1435-16*f*f*(1-em)+wave-sm*9-jm*23-em*(3+51*h)+(1.2*breathe)*(sm+jm+em);
    // The smile shapes the corners. While voicing, the envelope owns the aperture.
    const rest=jm*(80*h+9*t)+em*(102*h);
    const bot=top+mix(rest,(state.speech||0)*95*h,state.talking||0);
    const stroke=(2.3+3.1*h)*(.79+.21*(jm+sm+em));
    const mask=visible((1-Math.abs(f))*w,5.3);
    const ink=visible(stroke-Math.min(Math.abs(v-top),Math.abs(v-bot)),4.55);
    const inner=visible(Math.min(v-top,bot-v),4)*mask*fade(bot-top,0,6);
    over(179,66,92,inner);
    const tongue=fade(v-mix(top,bot,.38+.33*f*f+.14*em),-4,8);
    over(255,179,189,inner*tongue*(1-.35*em));
    over(255,248,241,inner*jm*fade(v-top,20,9)*fade(Math.abs(f),.91,.68));
    over(132-9*sm,77-15*sm,83-5*sm,ink*mask*(.63+.32*(jm+sm+em))*(.49+.51*h))
   }
  }
  output[0]=r;output[1]=g;output[2]=blue;output[3]=alpha
 }
 return pixel
}

const step=(t,a,b)=>smooth((t-a)/(b-a));
 function ink(state,palette){
  if(state.press===undefined)return rig(state,palette);
  const s=state,eyes={...s,blink:s.blink+(1-s.blink)*s.calm*.35};
  const draw=rig(eyes,palette),sep=s.squeeze>.001||s.dizzy>.001;
  const eyebrow=s.slant||s.stern?rig(eyes,palette,1):null;
  const base=eyebrow||sep?rig(eyes,palette,0):null;
  const lip=rig(s,palette,5),part=new Float64Array(4);
  const cover=(c,r,g,b,a)=>{
   c[0]=mix(c[0],r,a);c[1]=mix(c[1],g,a);c[2]=mix(c[2],b,a);c[3]+=a*(1-c[3])
  };
  function stack(c,p){
   const a=1-p[3];for(let i=0;i<4;i++)c[i]=p[i]+a*c[i]
  }
  return function(u,v,c){
   const x=Math.abs(u-1200),dx=x-277;
   if(v>1323&&x<170){
    c.fill(0);
    const scale=1-s.press*.225+s.squeeze*.53;
    const mx=(u-1200)/scale;
    const my=v+13*s.press*(1-Math.min(1,mx*mx/4600))+8*s.squeeze;
    lip(1200+mx,my,part);stack(c,part);
    return
   }
   if(eyebrow&&v<993&&x>95){
    base(u,v,c);
    eyebrow(u,v+s.slant*(dx*.168-8)-7*s.stern,part);
    stack(c,part);
    if(v<955)return;
    if(!part[3])draw(u,v,c)
   }else draw(u,v,c);
   if(!sep||v<953||v>1305||x<95||x>489)return;
   if(s.squeeze>.001){
    base(u,v,part);for(let i=0;i<4;i++)c[i]=mix(c[i],part[i],s.squeeze);
    const d=Math.abs(Math.abs(v-1139)-.315*(dx+123));
    const alpha=step(d,20,5)*step(dx,-143,-110)*step(dx,155,111);
    cover(c,57,34,60,alpha*s.squeeze)
   }
   if(s.dizzy>.001){
    const y=v-1145,r=Math.hypot(dx,y*1.08),a=Math.atan2(y*1.08,dx);
    const m=step(r,104,92)*s.dizzy;
    const line=step(Math.abs(Math.sin((r*.139-a+s.spin)*.5)),.93,.42);
    cover(c,193-113*line,161-117*line,237-112*line,m);
    cover(c,69,35,100,s.dizzy*.93*step(Math.abs(r-96),13,4))
   }
  }
 }

const empty={joy:0,shy:0,surprise:0,cheeks:[0,0,0],lips:[0,0,0],blink:0,x:0,y:0,
  light:1,breathe:0,press:0,slant:0,stern:0,squeeze:0,dizzy:0,calm:0,spin:0};
const levels={mouth_slight:.25,mouth_open:.64,mouth_round:1};
const moods=['happy','shy','surprised','thinking','sleepy'];
class FaceTrack {
  weights=[0,0,0,0,0];
  cheeks=[0,0,0];
  gaze=0;
  speech=0;
  talking=0;
  get neutral() {
    return this.gaze<.01 && this.weights.every(w=>w<.01) && this.cheeks.every(w=>w<.01);
  }
  intensity(mood) {
    return mood==='ordinary' ? +this.neutral : this.weights[moods.indexOf(mood)] ?? 0;
  }
  sample(pose,emotion,mouth,now,free,speaking=false,idle=free) {
    const dt=Math.min(500,Math.max(0,now-(this.time??now-16)));
    this.time=now;
    const approach=(a,b,ms)=>a+Math.sign(b-a)*Math.min(Math.abs(b-a),dt/ms);
    const s={...empty,...pose};
    // Authored touch and work performances own their gaze, lids and expression.
    const target=free?moods.indexOf(emotion):-1;
    // Keep the fitted rise and fall times, but give the outgoing expressions
    // only the space left by the incoming one. Speech runs independently.
    const blend=(weights,rise,fall)=>{
      if(!free)return weights.fill(0);
      const next=weights.map((w,i)=>approach(w,+(i===target),i===target?rise:fall));
      const incoming=next[target]??0;
      const outgoing=next.reduce((a,b)=>a+b,0)-incoming;
      if(outgoing>1-incoming) {
        const scale=(1-incoming)/outgoing;
        for(let i=0;i<next.length;i++)if(i!==target)next[i]*=scale;
      }
      return next;
    };
    this.weights=blend(this.weights,target===2?110:220,380);
    this.cheeks=blend(this.cheeks,350,800);
    this.gaze=free?approach(this.gaze,+(target===1),180):0;
    const [j,h,e,r,z]=this.weights;
    const add=(v,i)=>clamp(v+this.weights[i]);
    s.cheeks=s.cheeks.map((v,i)=>clamp(v+this.cheeks[i]));
    s.lips=s.lips.map(add);
    s.joy=clamp(s.joy+j);s.shy=clamp(s.shy+h);s.surprise=clamp(s.surprise+e);
    s.x-=this.gaze*.96;s.y+=this.gaze*.72+z*.6;
    // Follow the fitted stern pose with a softer brow and lip press for focus.
    s.stern=Math.max(s.stern,r);s.slant+=r*.85;
    s.press=Math.max(s.press,r*.65);
    s.calm=Math.max(s.calm,z,r*.4);
    if(idle){
      if(this.blinkAt==null)this.blinkAt=now+3000+Math.random()*4000;
      const t=now-this.blinkAt;
      if(t>=0 && t<180)s.blink=Math.max(s.blink,Math.sin(t*Math.PI/180));
      if(t>=180)this.blinkAt=now+3000+Math.random()*4000;
    }
    const open=levels[mouth]||0;
    this.speech=approach(this.speech,open,open?60:100);
    this.talking=approach(this.talking,+(speaking||open>0),speaking||open?55:180);
    return {...s,speech:this.speech,talking:this.talking};
  }
}

// The last drawn pose, not the host timestamp, determines the return path.
// Wait F86 and offer F158 share a seam. On dismissal we retrace the grip.
class LetterTrack {
  finish(opened) {
    if (!this.last || this.ending) return;
    const holding=this.last.clip==='holding_letter';
    const phase=holding ? this.last.index-1 : 0;
    this.ending={offer:holding && opened, from:holding ? 86 : this.last.index,
      phase, direction:phase<36 ? -1 : 1, distance:Math.min(phase,72-phase)};
    this.start=null;
  }
  step(now,active,resume=false) {
    if(!this.ending && !active)this.finish(false);
    if(this.start==null){
      if(!this.ending && !active)return null;
      this.start=now;
      this.skip=resume ? 86 : 0;
    }
    const frame=Math.max(0,Math.floor((now-this.start)*24/1000+1e-7));
    const end=this.ending;
    if(end){
      if(frame<end.distance)return {clip:'holding_letter',index:1+end.phase+frame*end.direction};
      const n=frame-end.distance;
      if(end.offer && n<82)return {clip:'letter_exit',index:n+1};
      if(!end.offer && n<end.from)return {clip:'letter_enter',index:end.from-n};
      this.start=this.ending=this.last=null;
      return active ? this.step(now,true,resume) : null;
    }
    const i=frame+this.skip;
    this.last=i<86 ? {clip:'letter_enter',index:1+i} : {clip:'holding_letter',index:1+(i-86)%72};
    return this.last;
  }
}

// Absolute source frame numbers are zero based. The split clips contain each
// authored pose once, including the 19 waist joins. Only holds may turn around.
const napCuts = [['tired_enter',0],['tired_hold',84],['tired_exit',180]];
const restCuts = [['rest_lower',0],['rest_seat',96],['rest_recline',144],
  ['rest_sleep',226],['rest_wake',276],['rest_rise',312],['rest_stand',396]];

class RestTrack {
  static group(goal) { return (goal==='Nap'?napCuts:restCuts).map(([name])=>name); }
  constructor() { this.phase='idle'; }
  get active() { return this.phase!=='idle'; }
  step(now,goal) {
    if (!this.active) {
      if(goal==='Stand')return null;
      this.nap=goal==='Nap';
      this.phase=this.nap?'nap':'lower';
      this.pos=0;
      this.direction=1;
      this.clock=now;
    }
    // Never jump past the exit on a stalled presentation clock.
    const frames=Math.min(12,Math.floor((now-this.clock)*.024+1e-6));
    for(let i=0;i<frames && this.active;i++)this.advance(goal);
    if(!this.active)return null;
    if(frames>0)this.clock=frames===12?now:this.clock+frames*1000/24;
    const [clip,start]=(this.nap?napCuts:restCuts).findLast(([,n])=>n<=this.pos);
    return {clip,index:this.pos-start+1};
  }
  bounce(first,last) {
    if(this.pos>=last)this.direction=-1;
    if(this.pos<=first)this.direction=1;
    this.pos+=this.direction;
  }
  advance(goal) {
    const p=this.pos, up=goal==='Stand' || goal==='Nap';
    switch(this.phase){
      case 'nap':
        if(goal!=='Nap'){
          if(p<84){this.phase='reverse';break;}
          // F324 and F420 meet at the same shoulder and head pose.
          this.direction=p<132?-1:1;
          this.phase='napSeam';
        }else { this.pos=p===179?84:p+1;return; }
        break;
      case 'lower':
        if(up){this.phase='reverse';break;}
        if(p<143){this.pos++;return;}
        this.phase='seated';
        break;
      case 'recline':
        if(up && p<195){this.phase='reverse';break;}
        if(p<275){this.pos++;return;}
        this.phase='asleep';
        break;
      case 'peek':
        if(goal==='Sleep'){
          this.pos--;
          if(this.pos===275)this.phase='asleep';
        }else if(up || p<297){
          this.pos++;
          if(this.pos===312)this.phase='rise';
        }else this.bounce(297,307);
        return;
    }
    switch(this.phase){
      case 'reverse':
        if(--this.pos<0)this.phase='idle';
        return;
      case 'napSeam':
        this.pos+=this.direction;
        if(this.pos<84 || this.pos>=180){this.pos=180;this.phase='napExit';}
        return;
      case 'napExit':
        if(++this.pos>=240)this.phase='idle';
        return;
      case 'seated':
        if(up){this.phase='reverse';this.pos--;}
        else if(goal==='Seat')this.bounce(116,143);
        else if(++this.pos===144)this.phase='recline';
        return;
      case 'asleep':
        if(goal==='Sleep')this.bounce(232,275);
        else if(p<275)this.pos=Math.min(275,p+3);
        else {this.pos=276;this.direction=1;this.phase='peek';}
        return;
      case 'rise':
        if(++this.pos>=480)this.phase='idle';
        return;
    }
  }
}

// Source frames [0,72), [72,168), [168,240) live in bounded image shards.
// Leave through the closest point on the loop, or retrace a partial entry.
class FocusTrack {
  step(now,active) {
    if(this.start==null){
      if(!active)return null;
      this.start=now;
    }
    const frame=(now-this.start)*24/1000;
    if(!active && this.exit==null){
      this.exit=frame;
      if(frame<72)this.reverse=frame;
      else {
        // 72 and 168 share the same hand, neck and prop pose. Finish a late
        // stroke or trace an early stroke back, never snap to frame 168.
        const phase=(frame-72)%96;
        this.back=phase<48;
        this.exit+=this.back ? phase : 96-phase;
      }
    }
    if(this.exit!=null){
      const dt=frame-this.exit;
      if(dt<0)return {clip:'focus_work',index:1+Math.min(95,Math.floor(this.back?-dt:96+dt))};
      if(this.reverse!=null && dt<=this.reverse)return {clip:'focus_enter',index:Math.floor(this.reverse-dt)+1};
      if(this.reverse==null && dt<72)return {clip:'focus_exit',index:Math.floor(dt)+1};
      this.start=this.exit=this.reverse=null;
      return active?this.step(now,true):null;
    }
    return frame<72?{clip:'focus_enter',index:Math.floor(frame)+1}:
      {clip:'focus_work',index:1+Math.floor(frame-72)%96};
  }
}

async function inflate(encoded,size){
  const src=Uint8Array.from(atob(encoded),x=>x.charCodeAt(0));
  const reader=new Blob([src]).stream().pipeThrough(new DecompressionStream('deflate')).getReader();
  const result=new Uint8Array(size);
  let i=0;
  for(;;){
    const {value,done}=await reader.read();
    if(done)break;
    if(i+value.length>size){await reader.cancel();throw Error('UV overflow');}
    result.set(value,i);i+=value.length;
  }
  if(i!==size)throw Error('UV length');
  return result;
}

async function palette(atlas){
  if(!atlas.uv_palette)return null;
  const values=await inflate(atlas.uv_palette,983040);
  return [0,1,2].map(i=>values.subarray(i*327680,(i+1)*327680));
}

async function prepare(doc){
  if(doc?.schema!=='chibi-clip/3')return;
  const frames=doc.frames;
  for(let i=0;i<frames.length;i+=8)await Promise.all(frames.slice(i,i+8).map(async ({face})=>{
    if(face.data)return;
    const n=face.width*face.height,raw=await inflate(face.uv,5*n);
    let u=0,v=0;
    const map=new Uint16Array(3*n);
    for(let k=0;k<n;k++){
      if(!(k%face.width))u=v=0;
      u=(u+raw[k]+256*raw[k+n])&65535;
      v=(v+raw[k+2*n]+256*raw[k+3*n])&65535;
      map[3*k]=u;map[3*k+1]=v;map[3*k+2]=raw[k+4*n];
    }
    face.data=map;
    delete face.uv;
  }));
}

class Painter {
  track=new FaceTrack();
  tile=document.createElement('canvas');
  ctx=this.tile.getContext('2d');
  draw(ctx,face,palette,snapshot,now,dy){
    const {width,height,box:[x,y,right,bottom],data,pose}=face;
    const [emotion,...rest]=snapshot.faceVariant.split('_');
    const idle=snapshot.clip==='sit' && !snapshot.reduced;
    // Social actions own the blink and gaze timing. Allow an explicit mood
    // without turning the default thinking pose into a stern expression.
    const social=snapshot.socialMood && !snapshot.reduced &&
      ['thinking','nod','greeting','letter_enter','holding_letter','letter_exit'].includes(snapshot.clip);
    const mood=social ? snapshot.socialMood : emotion;
    const s=this.track.sample(pose,mood,rest.join('_'),now,idle || social,snapshot.speaking,idle);
    if(this.tile.width<width||this.tile.height<height){
      this.tile.width=Math.max(width,this.tile.width);
      this.tile.height=Math.max(height,this.tile.height);
    }
    const tile=this.ctx.createImageData(width,height),out=tile.data;
    const pixel=ink(s,palette),c=new Float64Array(4);
    let painted=false;
    for(let p=0,k=0;p<data.length;p+=3,k+=4){
      if(!data[p+2])continue;
      const u=data[p]/16,v=data[p+1]/16;
      if(v<790||v>1560||Math.abs(u-1200)>520)continue;
      pixel(u,v,c);
      if(c[3]<=0)continue;
      out[k]=c[0]/c[3];out[k+1]=c[1]/c[3];out[k+2]=c[2]/c[3];
      out[k+3]=data[p+2]*c[3];painted ||= out[k+3]>0;
    }
    this.ctx.putImageData(tile,0,0);
    ctx.drawImage(this.tile,0,0,width,height,x,y+dy,right-x,bottom-y);
    return painted && (idle || social) ? mood : null;
  }
}
return {prepare,palette,Painter,FaceTrack,FocusTrack,LetterTrack,RestTrack,ink};
})();
if(typeof module!=='undefined')module.exports=StageFace;
