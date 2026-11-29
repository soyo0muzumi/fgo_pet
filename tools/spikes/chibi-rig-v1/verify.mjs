// Exercise the shipped file through Chromium's normal DOM and pointer input paths.
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {mkdir,mkdtemp,readFile,writeFile} from 'node:fs/promises';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {fileURLToPath,pathToFileURL} from 'node:url';
import {setTimeout as delay} from 'node:timers/promises';
import {createHash} from 'node:crypto';

const dir=fileURLToPath(new URL('../../../artifacts/mash-desk-kit-chibi-rig-v1-design/',import.meta.url));
const evidence=path.join(dir,'verification');
await mkdir(evidence,{recursive:true});
const profile=await mkdtemp(path.join(tmpdir(),'chibi-rig-inspection-'));
const chrome=process.env.CHROME_PATH||path.join(process.env.ProgramFiles,'Google/Chrome/Application/chrome.exe');
const browser=spawn(chrome,['--headless','--remote-debugging-pipe','--no-first-run','--disable-sync',
  '--disable-background-networking','--disable-background-timer-throttling','--user-data-dir='+profile,'about:blank'],
  {windowsHide:true,stdio:['ignore','ignore','ignore','pipe','pipe']});
const requests=[],errors=[],pending=new Map(),checks=[];
let buf=Buffer.alloc(0),serial=0,sessionId;
browser.stdio[4].on('data',chunk=>{
  buf=Buffer.concat([buf,chunk]);let end;
  while((end=buf.indexOf(0))>=0){
    const m=JSON.parse(buf.subarray(0,end));buf=buf.subarray(end+1);
    if(m.method==='Network.requestWillBeSent')requests.push(m.params.request.url.split(':')[0]);
    if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.text);
    if(m.method==='Runtime.consoleAPICalled'&&m.params.type==='error')errors.push('console.error');
    const done=pending.get(m.id);if(done){pending.delete(m.id);done(m);}
  }
});
function call(method,params={},scoped=true){
  return new Promise((resolve,reject)=>{
    const id=++serial,timer=setTimeout(()=>{pending.delete(id);reject(Error('Timeout '+method));},12000);
    pending.set(id,m=>{clearTimeout(timer);m.error?reject(Error(m.error.message)):resolve(m.result);});
    browser.stdio[3].write(JSON.stringify({id,method,params,...(scoped&&sessionId?{sessionId}:{})})+'\0');
  });
}
async function evalPage(expression){
  const r=await call('Runtime.evaluate',{expression,returnByValue:true});
  if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);
  return r.result.value;
}
async function state(){
  return evalPage('(()=>{const {vertices,localMesh,...s}=rigReview();return s})()');
}
async function until(fn,label,timeout=5500){
  const start=Date.now();
  while(Date.now()-start<timeout){const s=await state();if(fn(s))return s;await delay(25);}
  throw Error(label+' '+JSON.stringify(await state())+' '+JSON.stringify(await evalPage('window.inputTrace')));
}
function check(ok,label){assert.ok(ok,label);checks.push(label);}
let offset={x:0,y:0};
async function mouse(type,p,held=false){
  await call('Input.dispatchMouseEvent',{type,x:p[0]+offset.x,y:p[1]+offset.y,
    button:type==='mouseMoved'&&!held?'none':'left',buttons:type==='mousePressed'||held?1:0,clickCount:type==='mouseMoved'?0:1});
}
async function click(p){await mouse('mousePressed',p);await mouse('mouseReleased',p);}
async function selectButton(selector){
  const r=await evalPage('(()=>{const e=document.querySelector('+JSON.stringify(selector)+');e.scrollIntoView({block:"nearest"});const r=e.getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()');
  await call('Input.dispatchMouseEvent',{type:'mousePressed',x:r[0],y:r[1],button:'left',buttons:1,clickCount:1});
  await call('Input.dispatchMouseEvent',{type:'mouseReleased',x:r[0],y:r[1],button:'left',buttons:0,clickCount:1});
  await origin();
}
const action=id=>selectButton('[data-action="'+id+'"]');
async function origin(){offset=await evalPage('(()=>{const r=world.getBoundingClientRect();return {x:r.x,y:r.y}})()');}
async function screenshot(name){
  const r=await call('Page.captureScreenshot',{format:'png'});
  await writeFile(path.join(evidence,name+'.png'),Buffer.from(r.data,'base64'));
}
async function reset(){await selectButton('#reset');await until(s=>s.action==='idle'&&!s.drawer,'reset');}
async function edge(value){
  await evalPage('document.querySelector("#edge").value='+JSON.stringify(value)+';document.querySelector("#edge").dispatchEvent(new Event("change"))');
  await delay(60);
}
const seen=(s,event)=>s.events.some(e=>e.type===event);
const digest=b=>createHash('sha256').update(b).digest('hex');
try{
  const target=await call('Target.createTarget',{url:'about:blank'},false);
  ({sessionId}=await call('Target.attachToTarget',{targetId:target.targetId,flatten:true},false));
  for(const name of ['Network','Runtime','Page'])await call(name+'.enable');
  await call('Emulation.setDeviceMetricsOverride',{width:1100,height:830,deviceScaleFactor:1,mobile:false});
  const version=(await call('Browser.getVersion',{},false)).product;
  await call('Page.navigate',{url:pathToFileURL(path.join(dir,'index.html')).href});
  for(let i=0;i<100&&!await evalPage('typeof rigReview==="function"');i++)await delay(100);
  check(await evalPage('typeof rigReview==="function"'),'offline player initialized');
  await evalPage('window.inputTrace=[];for(const type of ["blur","pointerdown","pointerup","pointercancel","lostpointercapture","gotpointercapture","pointermove"]){window.addEventListener(type,e=>{inputTrace.push([type,e.target.id||e.target.nodeName,e.pointerId,e.buttons]);if(inputTrace.length>14)inputTrace.shift()},true)}');
  const rig=JSON.parse(await readFile(path.join(dir,'rig.json'))),actions=JSON.parse(await readFile(path.join(dir,'actions.json')));
  const embedded=await evalPage('(()=>{const {images,...data}=JSON.parse(pack.textContent);return {...data,imageKeys:Object.keys(images)}})()');
  assert.deepEqual(embedded.rig,rig);assert.deepEqual(embedded.actions,actions);
  check(rig.parts.length===16 && Object.keys(actions.clips).length===15,'embedded pure-data contracts match disk: 16 parts and 14 actions plus land');
  const images=await evalPage('JSON.parse(pack.textContent).images');
  for(const p of rig.parts){
    check(p.bone in rig.bones && [p.image,...Object.values(p.variants||{})].every(k=>embedded.imageKeys.includes(k)),'loaded part '+p.id);
    for(const k of [p.image,...Object.values(p.variants||{}),...(p.pupil?[p.pupil.image]:[])]){
      assert.equal(digest(await readFile(path.join(dir,k))),digest(Buffer.from(images[k].split(',')[1],'base64')));
    }
  }
  check(rig.mesh.uv.length===231&&rig.mesh.triangles.length===400,'400 triangles and 231 vertices');
  await origin();await screenshot('01-studio');
  for(const id of ['blink','look_at','sleep','sit_beside','writing_focus','head_pat','poke_cheek','dragged','land','walk','run','turn']){
    await reset();await action(id);const s=await until(s=>seen(s,id),'action '+id);
    check(seen(s,id),'UI action '+id);
    if(id==='run'){const r=await until(s=>s.action==='run'&&s.lean===10,'run lean');
      await until(s=>Math.abs(s.x-r.x)>12,'running displacement');check(true,'run leans and advances');}
    if(id==='walk'){const w=await until(s=>s.action==='walk','walk');
      await until(s=>Math.abs(s.x-w.x)>6&&s.lean===0,'walking displacement');check(true,'walk advances upright');}
  }
  for(const e of ['right','left']){
    await edge(e);await reset();let s=await state();
    await click(s.handle);
    await until(s=>s.action==='run','click pull started navigation');
    const reached=await until(s=>s.drawer&&seen(s,'drawer.contact'),'hand contact '+e);
    const ids=reached.events.map(x=>x.type);
    check(ids.indexOf('run')<ids.indexOf('reach_drawer') && ids.indexOf('reach_drawer')<ids.indexOf('drawer.contact'),'travel then hand contact before drawer opens '+e);
    check(reached.facing===(e==='right'?1:-1),'faces drawer '+e);
    if(e==='left')check(ids.indexOf('turn')<ids.indexOf('run'),'turn precedes leftward run');
    await until(s=>s.open>.99 && s.action==='idle','drawer open');
    for(const slot of embedded.zones[e].slots){
      s=await state();
      const d=s.drawerRect,[x,y,w,h]=slot.rect, u=e==='right'?x+w*.92:x+w*.08;
      await click([d.x+u*d.scale,d.y+(y+h/2)*d.scale]);
      await until(s=>s.shown===slot.id,'prop '+e+' '+slot.id);
      check(true,'drawer slot '+e+' '+slot.id);
    }
    if(e==='right')await screenshot('02-prop');
  }
  await edge('right');await reset();
  await click((await state()).handle);
  let s=await until(s=>s.action==='run','interruptible navigation');
  await mouse('mousePressed',s.probes.body);await until(s=>s.action==='dragged','grab preemption');
  s=await state();const to=[s.probes.body[0]-65,s.probes.body[1]-48];
  await mouse('mouseMoved',to,true);const lifted=await until(s=>s.y<s.floor-25,'lift');
  check(lifted.target===null&&!lifted.drawer,'grab cancels pending drawer command');
  await mouse('mouseReleased',to);await until(s=>s.action==='land','release');
  s=await until(s=>s.action==='idle'&&Math.abs(s.floor-s.y)<.1,'settled on floor');
  check(!seen(s,'drawer.contact')&&!s.drawer,'release lands without stale drawer event');
  for(const distance of [139,140]){
    await reset();s=await state();
    const dock=s.handle[0]-60*s.scale, desired=dock-distance, p=s.probes.body;
    const drop=[p[0]+desired-s.x,p[1]];
    await mouse('mousePressed',p);await mouse('mouseMoved',drop,true);await mouse('mouseReleased',drop);
    s=await until(s=>s.action==='idle'&&seen(s,'land'),'placement');
    assert.ok(Math.abs(s.x-desired)<.1,'placement wanted '+desired+' got '+s.x+' from handle '+dock);
    check(true,'positioned '+distance+' DIP from dock');
    await click(s.handle);await until(s=>s.action===(distance===140?'run':'walk'),'travel threshold '+distance);
    check(true,'travel at '+distance+' DIP');
  }
  for(const side of ['left','right']){
    await reset();s=await state();const p=s.probes[side],sign=side==='right'?1:-1;
    await mouse('mousePressed',p);await until(s=>s.pointer==='cheek','cheek hit');
    const stretched=[p[0]+sign*26,p[1]-5];await mouse('mouseMoved',stretched,true);
    s=await until(s=>Math.abs(s.cheek.x)>12,'pointer coupled cheek');
    const {vertices,localMesh}=await evalPage('rigReview()');
    const dist=([x,y],[a,b])=>Math.hypot(x-a,y-b);
    const perimeter=rig.mesh.uv.map(([u,v],i)=>!u||!v||u===1||v===1?i:-1).filter(i=>i>=0);
    check(perimeter.every(i=>dist(vertices[i],localMesh[i])<.001),'fixed mesh boundary '+side);
    check(vertices.some((p,i)=>dist(p,localMesh[i])>11),'interior vertices follow drag '+side);
    check(rig.mesh.triangles.every(([a,b,c])=>{
      const [p,q,r]=[vertices[a],vertices[b],vertices[c]];
      return (q[0]-p[0])*(r[1]-p[1])-(q[1]-p[1])*(r[0]-p[0])>0;
    }),'positive triangle winding '+side);
    if(side==='right')await screenshot('03-cheek');
    await mouse('mouseReleased',stretched);
    await until(s=>s.cheek.x*sign<-.15,'release overshoot');
    await until(s=>Math.abs(s.cheek.x)<.08&&Math.abs(s.cheek.vx)<.4,'spring settled');
    check(true,'damped overshoot and return '+side);
  }
  for(const face of [1,-1]){
    await reset();
    if(face<0){await action('turn');await until(s=>s.action==='idle'&&s.facing===-1,'left facing');}
    for(const side of ['right','left']){
      s=await state();const p=s.probes[side];await mouse('mousePressed',p);
      for(const dx of [-32,32]){
        for(const dy of [-18,18]){
          await mouse('mouseMoved',[p[0]+dx,p[1]+dy],true);await delay(40);
          const report=await evalPage(`(()=>{const s=rigReview(),tri=JSON.parse(pack.textContent).rig.mesh.triangles;
            const area=([a,b,c])=>{const [p,q,r]=[s.vertices[a],s.vertices[b],s.vertices[c]];
            return (q[0]-p[0])*(r[1]-p[1])-(q[1]-p[1])*(r[0]-p[0]);};
            return {min:Math.min(...tri.map(area)),side:s.cheek.side,dx:s.cheek.x,dy:s.cheek.y};})()`);
          check(report.min>0 && report.side===(side==='right'?1:-1) && Math.sign(report.dx)===Math.sign(dx)*face
            && Math.abs(report.dy)>5,'corner stretch stays oriented '+[face,side,dx,dy].join('/'));
        }
      }
      await mouse('mouseReleased',p);await until(s=>Math.abs(s.cheek.x)<.1&&Math.abs(s.cheek.vx)<.5,'settle before side change');
    }
  }
  await reset();const pat=(await state()).probes.pat;
  await mouse('mousePressed',pat);await mouse('mouseMoved',[pat[0]+8,pat[1]],true);
  check((await state()).pointer==='pat','head hotspot');await mouse('mouseReleased',pat);
  await call('Emulation.setDeviceMetricsOverride',{width:440,height:790,deviceScaleFactor:2,mobile:false});
  await delay(250);await reset();await origin();await click((await state()).handle);
  await until(s=>s.drawer,'narrow viewport contact');check(true,'440px viewport at 2x DPR routes the handle');
  check(!requests.some(x=>['http','https','ws','wss'].includes(x)),'no page-originated network requests');
  check(errors.length===0,'no browser runtime errors');
  const report={browser:version,entry:'index.html',sha256:digest(await readFile(path.join(dir,'index.html'))),
    rigSha256:digest(await readFile(path.join(dir,'rig.json'))),actionsSha256:digest(await readFile(path.join(dir,'actions.json'))),
    passed:checks.length,checks};
  await writeFile(path.join(evidence,'browser-checks.json'),JSON.stringify(report,null,2)+'\n');
  console.log(version+': '+checks.length+' passed');
}finally{await call('Browser.close',{},false).catch(()=>browser.kill());}
