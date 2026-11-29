// Offline review player. All positions in the rig share a rest-space origin at the feet.
(async function () {
  "use strict";
  const $ = id => document.getElementById(id);
  const {rig, actions, images, zones} = JSON.parse($("pack").textContent);
  const clips = actions.clips, canvas = $("world");
  const gl = canvas.getContext("webgl", {alpha:true, premultipliedAlpha:true, antialias:true});
  if (!gl) throw Error("此浏览器无法创建 WebGL 画布。");
  function shader(type, source) {
    const item = gl.createShader(type);
    gl.shaderSource(item, source); gl.compileShader(item);
    if (!gl.getShaderParameter(item, gl.COMPILE_STATUS)) throw Error(gl.getShaderInfoLog(item));
    return item;
  }
  const program = gl.createProgram();
  gl.attachShader(program, shader(gl.VERTEX_SHADER, "attribute vec2 p;attribute vec2 uv;uniform vec2 viewport;varying vec2 v;void main(){v=uv;gl_Position=vec4(p.x/viewport.x*2.-1.,1.-p.y/viewport.y*2.,0.,1.);}"));
  gl.attachShader(program, shader(gl.FRAGMENT_SHADER, "precision mediump float;uniform sampler2D tex;uniform vec4 tint;varying vec2 v;void main(){vec4 c=texture2D(tex,v);gl_FragColor=vec4(c.rgb*tint.rgb*tint.a,c.a*tint.a);}"));
  gl.linkProgram(program);
  if (!gl.getProgramParameter(program,gl.LINK_STATUS)) throw Error(gl.getProgramInfoLog(program));
  gl.useProgram(program);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  for (const [attr, offset] of [["p",0],["uv",8]]) {
    const loc = gl.getAttribLocation(program, attr);
    gl.enableVertexAttribArray(loc); gl.vertexAttribPointer(loc,2,gl.FLOAT,false,16,offset);
  }
  const viewport = gl.getUniformLocation(program,"viewport"), tint = gl.getUniformLocation(program,"tint");
  gl.enable(gl.BLEND); gl.blendFunc(gl.ONE,gl.ONE_MINUS_SRC_ALPHA);
  gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL,true);
  const textures = {};
  function makeTexture(key, image) {
    const tex = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D,tex);
    for (const [opt,value] of [[gl.TEXTURE_MIN_FILTER,gl.LINEAR],[gl.TEXTURE_MAG_FILTER,gl.LINEAR],
          [gl.TEXTURE_WRAP_S,gl.CLAMP_TO_EDGE],[gl.TEXTURE_WRAP_T,gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D,opt,value);
    if (image) gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,gl.RGBA,gl.UNSIGNED_BYTE,image);
    else gl.texImage2D(gl.TEXTURE_2D,0,gl.RGBA,1,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([255,255,255,255]));
    textures[key]={tex,w:image?.width||1,h:image?.height||1};
  }
  await Promise.all(Object.entries(images).map(async ([name,src]) => {
    const image = new Image(); image.src = src; await image.decode(); makeTexture(name,image);
  }));
  makeTexture("solid");
  const clamp=(v,a,b)=>Math.min(b,Math.max(a,v)), lerp=(a,b,t)=>a+(b-a)*t;
  const smooth=v=>{v=clamp(v,0,1);return v*v*(3-2*v);};
  const identity=new DOMMatrix(), point=(m,x,y)=>[m.a*x+m.c*y+m.e,m.b*x+m.d*y+m.f];
  const around=(m,[x,y],deg=0,sx=1,sy=1)=>m.translate(x,y).rotate(deg).scale(sx,sy).translate(-x,-y);
  const rest=name=>rig.bones[name].rest;
  const meshPart=rig.parts.find(p=>p.id===rig.mesh.part);
  const quadUV=[[0,0],[1,0],[0,1],[1,1]], quadOrder=[0,1,2,1,3,2];
  function draw(key, screen, uv, indices, color=[1,1,1,1], mode=gl.TRIANGLES) {
    const data = new Float32Array(indices.length*4);
    indices.forEach((i,k)=>data.set([screen[i][0],screen[i][1],uv[i][0],uv[i][1]],k*4));
    gl.bufferData(gl.ARRAY_BUFFER,data,gl.STREAM_DRAW); gl.bindTexture(gl.TEXTURE_2D,textures[key].tex);
    gl.uniform4fv(tint,color);gl.drawArrays(mode,0,indices.length);
  }
  function box(key, m, [x,y,w,h], rgba) {
    draw(key,quadUV.map(([u,v])=>point(m,x+w*u,y+h*v)),quadUV,quadOrder,rgba);
  }
  const triIndices=rig.mesh.triangles.flat(), lineIndices=rig.mesh.triangles.flatMap(([a,b,c])=>[a,b,b,c,c,a]);
  const meshRest=rig.mesh.uv.map(([u,v])=>[meshPart.rect[0]+u*meshPart.rect[2],meshPart.rect[1]+v*meshPart.rect[3]]);
  function deformed(dx,dy,side) {
    const [cx,cy]=rest(side<0?"cheek_l":"cheek_r"), [rx,ry]=rig.mesh.radius;
    const length=Math.hypot(dx,dy), nx=length?-dy/length:0,ny=length?dx/length:0;
    return meshRest.map(([x,y],i)=>{
      const [u,v]=rig.mesh.uv[i];
      if (!u || !v || u===1 || v===1) return [x,y];
      const cosine=(d,r)=>(1+Math.cos(Math.PI*Math.min(1,Math.abs(d)/r)))/2;
      const weight=cosine(x-cx,rx)*cosine(y-cy,ry);
      const seam=smooth(Math.min(v,1-v)*5.7);
      const cross=((x-cx)*nx+(y-cy)*ny)*rig.mesh.contraction*length/rig.mesh.maxDelta[0];
      return [x+weight*seam*(dx-nx*cross),y+weight*seam*(dy-ny*cross)];
    });
  }
  const s={x:0,y:0,w:0,h:0,scale:1,facing:1,action:"idle",time:0,clock:0,blink:0,nextBlink:3,
    look:[0,0],pointer:null,target:null,turnTo:1,edge:"right",drawer:false,openAmt:0,
    prop:"focus",shown:null,marked:false,grip:null,landFrom:0,tilt:0,pat:0,lookDemo:0,
    cheek:{x:0,y:0,vx:0,vy:0,side:1},demo:false,events:[]};
  let matrices={}, mesh=[], activeButton="", hair=0, hairVelocity=0, observed={};
  const floor=()=>s.h*.82, direction=()=>s.edge==="right"?1:-1;
  const limits=()=>[58*s.scale,s.w-58*s.scale];
  function resize() {
    const r=canvas.getBoundingClientRect(), dpr=Math.min(devicePixelRatio,3);
    if (s.w===r.width && s.h===r.height && canvas.width===Math.round(r.width*dpr)) return;
    const previous=s.w;
    s.w=r.width;s.h=r.height;s.scale=s.w<530?.76:1;
    s.x=clamp(previous?s.x*s.w/previous:s.w*.38,...limits());s.y=floor();
    canvas.width=Math.round(s.w*dpr);canvas.height=Math.round(s.h*dpr);
    gl.viewport(0,0,canvas.width,canvas.height);gl.uniform2f(viewport,s.w,s.h);
  }
  function drawerLayout() {
    const side=direction(), shoulderY=floor()-90*s.scale;
    const scale=Math.min(.66,(shoulderY-4)/280,(s.h-4-shoulderY)/280), w=220*scale,h=560*scale;
    const [handleLeft,handleTop,handleWidth,handleHeight]=zones[s.edge].handle;
    const handleX=handleLeft+handleWidth/2, closedLeft=side>0?s.w-handleWidth*scale:-(220-handleWidth)*scale;
    const left=lerp(closedLeft,side>0?s.w-w:0,s.openAmt);
    const y=shoulderY-h/2;
    return {x:left,y,w,h,scale,handle:[left+handleX*scale,y+(handleTop+handleHeight/2)*scale]};
  }
  function note(type) {
    s.events.push({type,at:+s.clock.toFixed(3)});if(s.events.length>48)s.events.shift();
  }
  function enter(action) {
    s.action=action;s.time=0;s.marked=false;s.grip=null;note(action);
    $("status").textContent=clips[action].label;
  }
  function reset() {
    if(s.pointer && canvas.hasPointerCapture(s.pointer.id))canvas.releasePointerCapture(s.pointer.id);
    s.pointer=null;s.target=null;s.drawer=false;s.openAmt=0;s.shown=null;s.demo=false;
    Object.assign(s.cheek,{x:0,y:0,vx:0,vy:0});s.look=[0,0];s.lookDemo=0;s.blink=0;s.nextBlink=s.clock+3;
    s.x=s.w*.38;s.y=floor();s.facing=1;s.tilt=0;s.pat=0;hair=0;hairVelocity=0;s.events=[];enter("idle");
    $("message").textContent="";
    solve();render();
  }
  function startTravel(x,then=null) {
    x=clamp(x,...limits());
    const dx=x-s.x, facing=then==="reach_drawer"?direction():Math.sign(dx)||s.facing;
    // DOM pointer positions arrive as floats. Normalize subpixel noise at the exact threshold.
    const distance=Math.round(Math.abs(dx)*1024)/1024;
    const kind=distance>=actions.travelThresholdDip?"run":"walk";
    s.target={x,then,kind};
    if(Math.abs(dx)<.2 && facing===s.facing){s.target=null;enter(then||"idle");return;}
    const travelFacing=Math.abs(dx)<.2?facing:Math.sign(dx);
    if(travelFacing!==s.facing){s.turnTo=travelFacing;enter("turn");}else enter(kind);
  }
  function goDrawer() {
    if(s.drawer){s.drawer=false;s.shown=null;enter("idle");return;}
    const dock=drawerLayout().handle[0]-direction()*60*s.scale;
    startTravel(dock,"reach_drawer");
  }
  function land() {s.landFrom=s.y;s.demo=false;enter("land");}
  function request(id) {
    if(s.pointer)return;
    if(id==="blink"){s.blink=clips.blink.durationMs/1000;note("blink");return;}
    if(id==="look_at"){s.lookDemo=clips.look_at.durationMs/1000;note("look_at");return;}
    s.target=null;s.demo=false;
    if(s.action==="dragged" && id!=="land")s.y=floor();
    if(id==="reach_drawer"){goDrawer();return;}
    if(id==="walk"||id==="run"){
      const [lo,hi]=limits(), max=id==="walk"?90:235;
      const dir=(s.facing>0?hi-s.x:s.x-lo)>=Math.min(max,actions.travelThresholdDip)?s.facing:-s.facing;
      startTravel(s.x+dir*max);return;
    }
    if(id==="turn"){s.turnTo=-s.facing;enter(id);return;}
    if(id==="land"){if(s.y>=floor()-2)s.y=floor()-54;land();return;}
    if(id==="dragged"){s.y=floor()-54;s.demo=true;}
    if(id==="poke_cheek"){s.demo=true;s.cheek.side=1;}
    if(id==="present_prop")s.shown=null;
    enter(id);
  }
  const groups=[["基础动作",["idle","blink","look_at","sleep"]],["移动与道具",["walk","run","turn","reach_drawer","present_prop","sit_beside","writing_focus"]],["触碰反馈",["dragged","land","head_pat","poke_cheek"]]];
  for(const [title,ids] of groups){
    const field=document.createElement("fieldset"), legend=document.createElement("legend"), row=document.createElement("div");
    legend.textContent=title;row.className="actions";field.append(legend,row);$("banks").append(field);
    for(const id of ids){
      const b=document.createElement("button");b.textContent=clips[id].label;b.dataset.action=id;
      b.addEventListener("click",()=>request(id));row.append(b);
    }
  }
  $("edge").onchange=()=>{s.edge=$("edge").value;reset();};
  $("prop").onchange=()=>{s.prop=$("prop").value;if(s.drawer)request("present_prop");};
  $("reset").onclick=reset;
  function spring(dt){
    const c=s.cheek;
    for(let left=dt;left>0;left-=1/240){
      const step=Math.min(left,1/240);
      for(const [axis,vel] of [["x","vx"],["y","vy"]]){
        c[vel]+=(-rig.mesh.spring*c[axis]-rig.mesh.damping*c[vel])*step;
        c[axis]+=c[vel]*step;
        if(Math.abs(c[axis])+Math.abs(c[vel])<.005){c[axis]=0;c[vel]=0;}
      }
    }
  }
  function advance(dt) {
    s.clock+=dt;s.time+=dt;s.blink=Math.max(0,s.blink-dt);
    if(s.clock>=s.nextBlink){
      s.blink=clips.blink.durationMs/1000;const [a,b]=clips.blink.intervalMs;
      s.nextBlink=s.clock+(a+Math.random()*(b-a))/1000;
    }
    s.lookDemo=Math.max(0,s.lookDemo-dt);
    const id=s.action, clip=clips[id], phase=s.time*1000/clip.durationMs;
    if(id==="turn"){
      if(s.time*1000>=clip.flipMs)s.facing=s.turnTo;
      if(phase>=1){
        if(s.target && Math.abs(s.x-s.target.x)<.2){const then=s.target.then;s.target=null;enter(then||"idle");}
        else enter(s.target?.kind||"idle");
      }
    }else if((id==="run"||id==="walk")&&s.target){
      const d=s.target.x-s.x, max=clip.speed*dt;
      if(Math.abs(d)<=max){
        s.x=s.target.x;
        if(s.target.then==="reach_drawer"&&direction()!==s.facing){s.turnTo=direction();enter("turn");}
        else {const then=s.target.then;s.target=null;enter(then||"idle");}
      }else s.x+=Math.sign(d)*max;
    }else if(id==="land"){
      s.y=lerp(s.landFrom,floor(),Math.min(1,(phase/clip.impactPhase)**2));
      if(phase>=1){s.y=floor();enter("idle");}
    }else if(id==="dragged"){
      s.tilt*=Math.exp(-dt*7);if(s.demo&&phase>=2)land();
    }else if(id==="poke_cheek"){
      if(s.demo && phase<.55){s.cheek.x=17*smooth(phase/.4);s.cheek.y=-2;}
      else if(s.demo){s.demo=false;enter("idle");}
    }else if(clip.playback==="once"&&phase>=1)enter("idle");
    if(s.pointer?.kind!=="cheek" && !(s.action==="poke_cheek"&&s.demo))spring(dt);
    s.openAmt+=(Number(s.drawer)-s.openAmt)*(1-Math.exp(-12*dt));
    const targetHair=(id==="run"?-10:0)+(id==="dragged"?-s.tilt*.65:0)+(id==="land"?5*Math.sin(phase*Math.PI*2):0);
    hairVelocity+=((targetHair-hair)*100-hairVelocity*13)*dt;hair+=hairVelocity*dt;
  }
  function track(clip,name,t,base=0){
    const values=clip.tracks?.[name];if(!values)return base;
    const n=(values.length-1)*clamp(t,0,1),a=Math.floor(n);
    return lerp(values[a],values[Math.min(values.length-1,a+1)],n-a);
  }
  function solve(){
    const id=s.action,clip=clips[id],raw=s.time*1000/clip.durationMs;
    const t=clip.playback==="once"?Math.min(1,raw):raw%1, v=(k,base)=>track(clip,k,t,base);
    const look=s.lookDemo?[Math.sin(s.clock*5),-.4]:s.look;
    const lean=v("lean",0)+(id==="dragged"?s.tilt:0), squash=v("squash",1);
    const head=v("head",0)+look[0]*clips.look_at.maxHeadDeg+(s.pointer?.kind==="pat"?s.pat:0);
    const changes={hip:[0],chest:[lean],hip_front:[v("frontLeg",0)],hip_back:[v("backLeg",0)],
      shoulder_back:[v("backArm",0)],shoulder_front:[v("frontArm",0)],head_pivot:[head]};
    const root=identity.translate(s.x,s.y+v("rise",0)*s.scale).scale(s.facing*s.scale,s.scale);
    matrices={root:around(root,[0,0],0,1/Math.sqrt(squash),squash)};
    for(const [bone,data] of Object.entries(rig.bones)){
      if(bone==="root")continue;
      const parent=matrices[data.parent];let angle=changes[bone]?.[0]||0;
      if(bone==="shoulder_front"&&id==="reach_drawer"){
        const [ax,ay]=data.rest,[bx,by]=rest("hand_socket"),[pullX,hy]=drawerLayout().handle;
        // Let go once the sliding drawer passes the hand's comfortable pull range.
        const hx=s.grip?s.grip[0]+clamp(pullX-s.grip[0],-14*s.scale,14*s.scale):pullX;
        const [tx,ty]=point(parent.inverse(),hx,hy);
        const aim=(Math.atan2(ty-ay,tx-ax)-Math.atan2(by-ay,bx-ax))*180/Math.PI;
        const reach=Math.hypot(tx-ax,ty-ay)/Math.hypot(bx-ax,by-ay);
        const blend=smooth(t/clip.contactPhase)*(1-smooth((t-.74)/.26));
        // Small bounded stretch closes the last pixels after arm rotation.
        const len=lerp(1,clamp(reach,.78,1.25),blend);
        matrices[bone]=around(parent,data.rest,aim*blend,len,len);continue;
      }
      matrices[bone]=around(parent,data.rest,angle);
    }
    const hand=point(matrices.hand_socket,...rest("hand_socket")), handle=drawerLayout().handle;
    if(id==="reach_drawer"&&!s.marked&&t>=clip.contactPhase && Math.hypot(hand[0]-handle[0],hand[1]-handle[1])<=clip.contactToleranceDip){
      s.marked=true;s.grip=handle;s.drawer=true;note("drawer.contact");$("message").textContent="手已碰到拉耳。点击抽屉内的道具即可托起展示。";
    }
    if(id==="present_prop"&&!s.marked&&t>=clip.showPhase){
      s.marked=true;s.shown=s.prop;note("prop.presented");$("message").textContent=$("prop").selectedOptions[0].text+"已在页内展示。";
    }
    mesh=deformed(s.cheek.x,s.cheek.y,s.cheek.side);
    observed={hand,handle,lean,head,squash,phase:t,look};
  }
  function render(){
    gl.clearColor(0,0,0,0);gl.clear(gl.COLOR_BUFFER_BIT);
    const drawer=drawerLayout();
    box("scene/"+s.edge,identity,[drawer.x,drawer.y,drawer.w,drawer.h]);
    const id=s.action,c=s.cheek,lift=Math.hypot(c.x,c.y)/rig.mesh.maxDelta[0];
    const protest=lift>.17||id==="poke_cheek", sleeping=id==="sleep", writing=id==="writing_focus",pat=id==="head_pat";
    for(const part of rig.parts){
      let m=matrices[part.bone],variant,key=part.image,opacity=1;
      const name=part.id;
      if(name==="cheek_mesh"){
        const positions=mesh.map(([x,y])=>point(m,x,y));
        draw(key,positions,rig.mesh.uv,triIndices);
        if($("mesh").checked)draw("solid",positions,rig.mesh.uv,lineIndices,[.11,.40,.29,.35],gl.LINES);
        continue;
      }
      if(name==="hair_back"||name==="hair_front")m=around(m,[0,-160],hair*(name==="hair_back"?.8:.32));
      if(name==="glasses_or_face_acc"&&!$("glasses").checked)continue;
      if(name==="blush"){opacity=clamp(.32+lift*.55+(pat?.62:0),0,1);m=m.translate(c.x*.23,c.y*.2);}
      if(name==="eye_l"||name==="eye_r"){
        const near=(name==="eye_l"?-1:1)===c.side;
        m=m.translate(c.x*(near?.16:.04),c.y*.1);
        variant=sleeping?"closed":pat?"happy":protest&&near?"half":writing?"focused":id==="dragged"?"surprise":null;
        if(s.blink>0&&!sleeping){
          const amount=Math.sin(Math.PI*s.blink/(clips.blink.durationMs/1000));
          if(amount>.88)variant="closed";else m=around(m,rest(part.bone),0,1,1-.68*amount);
        }
      }
      if(name==="brow")variant=protest?"sad":writing?"focused":sleeping?"sleep":id==="dragged"?"surprise":null;
      if(name==="mouth"){
        m=m.translate(c.x*.22,c.y*.16);
        variant=protest?"protest":sleeping?"sleep":writing?"think":id==="dragged"?"oh":pat||id==="present_prop"?"open":null;
      }
      if(variant)key=part.variants[variant];
      box(key,m,part.rect,[1,1,1,opacity]);
      const iris=part.pupil?.rects[variant||"open"];
      if(iris){
        const [x,y,w,h]=iris;
        box(part.pupil.image,m,[part.rect[0]+x+observed.look[0]*clips.look_at.pupilDip*.67,
            part.rect[1]+y+observed.look[1],w,h]);
      }
    }
    const [hx,hy]=observed.hand;
    if(id==="writing_focus"){
      const pen=identity.translate(hx,hy).rotate(s.facing*31);box("solid",pen,[-2,-19,4,26],[.62,.40,.18,1]);
    }
    if(id==="present_prop"){
      const tex=textures["scene/"+s.prop], w=36*s.scale;
      box("scene/"+s.prop,identity,[hx-w/2,hy-w*tex.h/tex.w,w,w*tex.h/tex.w]);
    }
    if(s.shown){
      const tex=textures["scene/"+s.shown],w=70*s.scale,h=w*tex.h/tex.w;
      box("scene/"+s.shown,identity,[clamp(s.x-direction()*115-w/2,8,s.w-w-8),floor()-h,w,h]);
    }
    if(sleeping)for(let i=0;i<3;i++){
      const a=(observed.phase+i/3)%1, size=5+4*a;
      box("solid",identity.translate(s.x+55*s.scale+13*a,s.y-168*s.scale-38*a).rotate(45),
        [-size/2,-size/2,size,size],[.62,.76,.71,.68*(1-a)]);
    }
    const shadow=$("shadow");shadow.style.left=(s.x-36)+"px";shadow.style.opacity=String(clamp(1-(floor()-s.y)/160,.2,1));
    if(activeButton!==id){
      document.querySelectorAll("[data-action]").forEach(b=>b.classList.toggle("active",b.dataset.action===id));activeButton=id;
    }
  }
  function coords(e){const rect=canvas.getBoundingClientRect();return [e.clientX-rect.left,e.clientY-rect.top];}
  function release(e){
    if(!s.pointer||s.pointer.id!==e.pointerId)return;
    const kind=s.pointer.kind;s.pointer=null;
    if(canvas.hasPointerCapture(e.pointerId))canvas.releasePointerCapture(e.pointerId);
    if(kind==="body")land();
    else if(kind==="cheek"){s.demo=false;enter("idle");}
    else if(kind==="pat")enter("head_pat");
  }
  canvas.onpointerdown=e=>{
    if(s.pointer||e.button!==0)return;
    const [x,y]=coords(e), [lx,ly]=point(matrices.head_pivot.inverse(),x,y);
    const cheekSide=lx<0?-1:1;
    const [cx,cy]=rest(cheekSide<0?"cheek_l":"cheek_r");
    let kind;
    if(((lx-cx)/17)**2+((ly-cy)/13)**2<=1)kind="cheek";
    else if(Math.abs(lx)<52&&ly>=-205&&ly<-158)kind="pat";
    else {
      const [bx,by]=point(matrices.root.inverse(),x,y);
      if(Math.abs(bx)<39 && by>-160 && by<0)kind="body";
    }
    if(kind){
      s.target=null;s.demo=false;s.pointer={kind,id:e.pointerId,start:[x,y],local:[lx,ly],offset:[s.x-x,s.y-y],lastX:x};
      canvas.setPointerCapture(e.pointerId);
      if(kind==="cheek"){Object.assign(s.cheek,{side:cheekSide,x:0,y:0,vx:0,vy:0});enter("poke_cheek");}
      if(kind==="body"){s.tilt=0;enter("dragged");}
      if(kind==="pat"){s.pat=0;enter("head_pat");}
      return;
    }
    const d=drawerLayout();
    if(x>=d.x && x<=d.x+d.w && y>=d.y && y<=d.y+d.h){
      const u=(x-d.x)/d.scale,v=(y-d.y)/d.scale;
      const contains=([ax,ay,w,h])=>u>=ax && u<=ax+w && v>=ay && v<=ay+h;
      if(s.drawer){
        const slot=zones[s.edge].slots.find(item=>contains(item.rect));
        if(slot){s.prop=slot.id;$("prop").value=s.prop;request("present_prop");return;}
      }
      if(contains(zones[s.edge].handle))request("reach_drawer");
    }
  };
  canvas.onpointermove=e=>{
    const [x,y]=coords(e), p=s.pointer;
    if(!p){
      s.look=[clamp((x-s.x)*s.facing/160,-1,1),clamp((y-s.y+140*s.scale)/110,-1,1)];return;
    }
    if(p.id!==e.pointerId)return;
    if(p.kind==="body"){
      s.x=clamp(x+p.offset[0],...limits());s.y=clamp(y+p.offset[1],204*s.scale,floor());
      s.tilt=clamp((x-p.lastX)*s.facing*.7,-18,18);
    }else if(p.kind==="cheek"){
      const [lx,ly]=point(matrices.head_pivot.inverse(),x,y),[mx,my]=rig.mesh.maxDelta;
      s.cheek.x=clamp(lx-p.local[0],-mx,mx);s.cheek.y=clamp(ly-p.local[1],-my,my);
    }else {s.pat=clamp((x-p.lastX)*.4,-5,5);if(s.action!=="head_pat")enter("head_pat");}
    p.lastX=x;
  };
  canvas.onpointerup=release;canvas.onpointercancel=release;canvas.onlostpointercapture=release;
  canvas.onpointerleave=()=>{if(!s.pointer)s.look=[0,0];};
  window.addEventListener("blur",()=>{if(s.pointer)release({pointerId:s.pointer.id});});
  resize();reset();
  // Read-only telemetry for the isolated browser verifier, in CSS pixels.
  window.rigReview=()=>({
    action:s.action, x:s.x,y:s.y, floor:floor(),facing:s.facing,drawer:s.drawer,open:s.openAmt,shown:s.shown,
    cheek:{...s.cheek},events:s.events.map(e=>({...e})),target:s.target?.x??null, pointer:s.pointer?.kind??null,
    hand:observed.hand,handle:observed.handle,lean:observed.lean,head:observed.head,phase:observed.phase,
    vertices:mesh,localMesh:meshRest,eyes:observed.look,scale:s.scale,drawerRect:drawerLayout(),
    probes:Object.fromEntries(Object.entries({body:[0,-74],pat:[0,-179],left:[-43,-121],right:[43,-121]})
      .map(([k,p])=>[k,point(k==="body"?matrices.chest:matrices.head_pivot,...p)]))
  });
  let last=performance.now();
  function frame(now){
    resize();
    for(let t=Math.min((now-last)/1000,.16);t>0;t-=1/60)advance(Math.min(t,1/60));
    last=now;solve();render();requestAnimationFrame(frame);
  }
  solve();render();requestAnimationFrame(frame);
})().catch(err=>{document.getElementById("status").textContent=err.message;console.error(err);});
