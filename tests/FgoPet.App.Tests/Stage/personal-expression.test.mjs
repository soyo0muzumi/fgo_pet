import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import vm from 'node:vm';
import { pathToFileURL } from 'node:url';

const pinned = Boolean(process.argv[2]);
const web = process.env.FGO_PET_TEST_MASH_V5_WEB;
const root = pinned ? pathToFileURL(process.argv[2] + '/') : web ? pathToFileURL(web + '/') :
  new URL('../../../src/FgoPet.App/Stage/Web/pet-stage-r4/', import.meta.url);
function stage({ overlay = false, anchor = true, happy = true, fail = false } = {}) {
  const events = new Map(), receipts = [], draws = [], nodes = new Map(), diagnostics = [];
  const el = id => {
    if (!nodes.has(id)) nodes.set(id, {
      dataset: {}, hidden: true, style: { setProperty() {} },
      classList: { contains: () => false, remove() {}, toggle() {} },
      addEventListener() {}, animate() { return { cancel() {} }; }
    });
    return nodes.get(id);
  };
  const canvas = { getContext: () => new Proxy({
    drawImage(img) { if (fail) throw Error('draw failed'); draws.push(img); },
    fillText(text) { draws.push(text); }
  }, {get: (obj, name) => obj[name] ?? (() => {})}) };
  const env = vm.createContext({
    canvas, document: {querySelector: el, addEventListener() {}, hidden: false},
    performance: {now: () => 100}, console, addEventListener() {}, requestAnimationFrame() {},
    clearTimeout() {}, setTimeout() {}, AbortController, fetch: async () => ({status: 404}),
    StageHost: { on: (type, fn) => events.set(type, fn), ready() {}, refreshRegions() {}, motion: {matches:false},
      call: async (name, payload) => {
        if (name === 'character.expression') receipts.push({...payload});
        if (name === 'character.diagnostic') diagnostics.push({...payload});
      } }
  });
  env.window = env;
  const run = src => vm.runInContext(src, env);
  for (const file of [...(pinned ? [] : ['pet-interaction.js']), 'chibi-runtime.js', 'stage.js'])
    run(readFileSync(new URL(file, root), 'utf8'));
  const clip = {frames: [{index:1, head_anchor:anchor?{center_px:[25,25]}:null}],
    segments:{loop:{start_frame:1,end_frame:1,playback:'loop'}},
    face_overlay:{enabled:overlay,eligible_segments:['loop']}};
  env.bundle = {clips:{sit:clip,thinking:clip,greeting:clip},images:{clips:{sit:{1:'stand'},thinking:{1:'think'},greeting:{1:'wave'}},
    props:{},facePatches:{ordinary_closed:'ordinary',...(happy?{happy_closed:'happy'}:{})}},
    faceAtlas:{ref_head_anchor:{center_px:[0,0]},crop_origin_px:[0,0]}};
  run('model=bundle; player=new ChibiCanvasPlayer(canvas,model);');
  if (!pinned) run('availableClipIds=new Set(Object.keys(model.clips));');
  const frame = (expressionId, action='greet_proactive', emotion='happy', options={}) =>
    events.get('character.frame')({expressionId,action,emotion,mouth:'closed',facing:'right',...options});
  return {frame, receipts, draws, run, env, diagnostics, events};
}
const id = 'a'.repeat(32);

if (!pinned) {
  function turnStage(front=7,back=9) {
    const s=stage();
    const asset=s.env.bundle;
    const sit=asset.clips.sit;
    sit.output={fps:24};
    sit.segments.turn_front={start_frame:2,end_frame:1+front,playback:'once'};
    sit.segments.turn_back={start_frame:2+front,end_frame:1+front+back,playback:'once'};
    for(let i=2;i<=1+front+back;i++){
      sit.frames.push({index:i});
      asset.images.clips.sit[i]='turn'+i;
    }
    for (const name of ['head_pat','poke_cheek','react_touch']) {
      const frames=Array.from({length:12},(_,i)=>({index:i+1}));
      asset.clips[name]={frames,output:{fps:12},segments:{once:{start_frame:1,end_frame:12,playback:'once'}}};
      asset.images.clips[name]=Object.fromEntries(frames.map(f=>[f.index,name+f.index]));
    }
    s.run('availableClipIds=new Set(Object.keys(model.clips))');
    s.frame(null,'sit','neutral');
    return s;
  }

  test('a frontal reaction turns from the angled idle and back without losing the authored first or last frame',()=>{
    for(const name of ['head_pat','poke_cheek']){
      const {frame,run,draws,receipts}=turnStage();
      frame(id,name,'neutral');
      assert.equal(draws.at(-1),'turn2');
      assert.equal(receipts.length,0);
      run('paint(369,true)');
      assert.equal(draws.at(-1),'turn8');
      run('paint(402,true)');
      assert.equal(draws.at(-1),name+'1');
      assert.equal(receipts[0].body,true);
      run('paint(1370,true)');
      assert.equal(draws.at(-1),name+'12');
      run('paint(1400,true)');
      assert.equal(draws.at(-1),'turn9');
      run('paint(1760,true)');
      assert.equal(draws.at(-1),'turn17');
      run('paint(1801,true)');
      assert.equal(draws.at(-1),'stand');
    }
  });

  test('stand preload decodes both turns and skips unrelated sit poses',async()=>{
    const {env,run,diagnostics}=turnStage(15,19);
    const sit=env.bundle.clips.sit;
    sit.segments.unused={start_frame:36,end_frame:36,playback:'once'};
    sit.frames.push({index:36});
    const uri='data:image/png;base64,AA==';
    const bundle={clips:{sit},clipIds:['sit'],fgMaskUri:uri,faceAtlas:{},facePatchUris:{}};
    const poses=Object.fromEntries(sit.frames.map(f=>[f.index,uri]));
    env.fetch=async path=>({ok:true,json:async()=>path==='character.bundle'?bundle:poses});
    env.Image=class {async decode(){}};
    env.performance.clearMeasures=env.performance.measure=()=>{};
    run("$('#petCanvas').getContext=canvas.getContext; pet.classList.add=()=>{}");
    await run('hydrate()');
    assert.ok(run('!!model'),JSON.stringify(diagnostics));
    assert.deepEqual(Object.keys(run('model.images.clips.sit')),sit.frames.slice(0,35).map(f=>String(f.index)));
    const player=run('player');
    for(const {index} of sit.frames.slice(1,35)){
      assert.equal(player.resolveBodyFrame('sit',index,index<=16?'turn_front':'turn_back').frame.index,index);
    }
  });

  function loadingStage({fail=false,preload,brokenExpression=false}={}) {
    const s=stage({fail});
    const {env,run}=s;
    const sit=env.bundle.clips.sit;
    const uri='data:image/png;base64,AA==';
    const bundle={clips:{sit},clipIds:['sit'],fgMaskUri:uri,faceAtlas:{},facePatchUris:{}};
    if(preload || brokenExpression) {
      bundle.faceAtlas.uv_palette={};
      bundle.clips.head_pat=sit;
      bundle.clipIds.push('head_pat');
      if(brokenExpression) {
        for(const name of ['nod','thinking']) {
          bundle.clips[name]={...sit,schema:'chibi-clip/3'};
          bundle.clipIds.push(name);
        }
      }
      env.StageFace={palette:async()=>({}),prepare:async()=>{},Painter:class {}};
    }
    env.fetch=async path=>{
      if(path==='character.bundle?clip=head_pat')await preload?.();
      if(brokenExpression && path==='character.bundle?clip=thinking')throw Error('missing expression');
      return {ok:true,json:async()=>path==='character.bundle'?bundle:{1:uri}};
    };
    env.Image=class {async decode(){}};
    env.performance.clearMeasures=env.performance.measure=()=>{};
    run("$('#petCanvas').getContext=canvas.getContext; pet.classList.add=()=>{}");
    s.ready=()=>s.diagnostics.filter(d=>d.id==='STAGE_CHIBI_READY').length;
    return s;
  }

  test('a suspended first paint announces renderer readiness once on the first resumed draw',async()=>{
    const s=loadingStage();
    const suspend=suspended=>s.events.get('character.suspend')({suspended});
    suspend(true);
    await s.run('hydrate()');
    assert.equal(s.ready(),0);
    assert.equal(s.draws.length,0);
    suspend(false);
    assert.ok(s.draws.length>0);
    assert.equal(s.ready(),1);
    suspend(true);
    suspend(false);
    s.run('paint(300,true)');
    assert.equal(s.ready(),1);
  });

  test('a hidden first paint waits for a visible draw and resets on bundle replacement',async()=>{
    const s=loadingStage();
    s.env.document.hidden=true;
    await s.run('hydrate()');
    s.run('paint(150,true)');
    assert.equal(s.ready(),0);
    s.env.document.hidden=false;
    assert.equal(s.run('paint(300,true)'),true);
    assert.equal(s.ready(),1);
    await s.run('hydrate()');
    assert.equal(s.ready(),2);
  });

  test('a resumed draw failure never grants renderer readiness',async()=>{
    const s=loadingStage({fail:true});
    s.events.get('character.suspend')({suspended:true});
    await s.run('hydrate()');
    s.events.get('character.suspend')({suspended:false});
    assert.ok(s.diagnostics.some(d=>d.id==='STAGE_CHIBI_RENDER_FAILED'));
    assert.equal(s.ready(),0);
    assert.equal(s.run('paint(300,true)'),false);
  });

  test('a stale preload failure cannot revoke readiness of a newer player',async()=>{
    let rejectOld;
    const s=loadingStage({preload:()=>rejectOld ? undefined : new Promise((_,reject)=>{rejectOld=reject;})});
    const old=s.run('hydrate()');
    await new Promise(resolve=>setImmediate(resolve));
    assert.equal(s.ready(),1);
    assert.ok(rejectOld);
    await s.run('hydrate()');
    assert.equal(s.ready(),2);
    rejectOld(new Error('old bundle aborted'));
    await old;
    assert.equal(s.diagnostics.at(-1).id,'STAGE_CHIBI_READY');
  });

  test('a failed optional clip does not mark a working renderer as failed',async()=>{
    const s=loadingStage({preload:async()=>{throw Error('missing optional touch');}});
    await s.run('hydrate()');
    assert.equal(s.ready(),1);
    assert.equal(s.run('paint(300,true)'),true);
    assert.equal(s.diagnostics.at(-1).id,'STAGE_CHIBI_ACTION_ASSET_MISSING');
    assert.ok(!s.diagnostics.some(d=>d.id==='STAGE_CHIBI_DECODE_FAILED'));
  });

  test('a broken expression clip during suspension still blocks readiness on resume',async()=>{
    const s=loadingStage({brokenExpression:true});
    s.events.get('character.suspend')({suspended:true});
    await s.run('hydrate()');
    assert.equal(s.diagnostics.at(-1).id,'STAGE_CHIBI_DECODE_FAILED');
    s.events.get('character.suspend')({suspended:false});
    assert.ok(s.draws.length>0);
    assert.equal(s.ready(),0);
  });

  test('slower turns show all 34 poses while keeping the full 12 fps touch',()=>{
    const {frame,run,draws,receipts}=turnStage(15,19);
    frame(id,'head_pat','neutral');
    const check=(start,count,fps,prefix,first)=>{
      for(let i=0;i<count;i++){
        run('paint('+(start+(i+.4)*1000/fps)+',true)');
        assert.equal(draws.at(-1),prefix+(first+i));
      }
    };
    check(100,15,24,'turn',2);
    assert.equal(receipts.length,0);
    check(725,12,12,'head_pat',1);
    assert.equal(receipts[0].body,true);
    // The back turn starts on the first paint after the last body frame.
    run('paint(1725,true)');
    assert.equal(draws.at(-1),'turn17');
    check(1725,19,24,'turn',17);
    run('paint(2520,true)');
    assert.equal(draws.at(-1),'stand');
  });

  test('turns are interruptible, do not restart between front poses and skip angled touches and reduced motion',()=>{
    const {frame,run,draws,env}=turnStage();
    frame(null,'head_pat','neutral');
    run('paint(224,true)');
    env.performance.now=()=>225;
    frame(null,'idle','neutral');
    assert.ok(['turn14','turn15','turn16'].includes(draws.at(-1)));
    run('paint(440,true)');
    assert.equal(draws.at(-1),'stand');
    env.performance.now=()=>450;
    frame(null,'react_touch','neutral');
    assert.equal(draws.at(-1),'react_touch1');
    env.StageHost.motion.matches=true;
    frame(null,'head_pat','neutral');
    assert.equal(draws.at(-1),'head_pat1');
    env.StageHost.motion.matches=false;
    const other=turnStage();
    other.frame(null,'head_pat','neutral');
    other.run('paint(455,true)');
    other.env.performance.now=()=>460;
    other.frame(null,'poke_cheek','neutral');
    assert.equal(other.draws.at(-1),'poke_cheek1');
  });

  function dailyStage(){
    const s=turnStage(15,19);
    const {clips,images}=s.env.bundle;
    for(const [name,count] of [['thinking',192],['nod',96],['stretch_yawn',120]]){
      const frames=Array.from({length:count},(_,i)=>({index:i+1}));
      const once=(start_frame,end_frame,playback='once')=>({start_frame,end_frame,playback});
      clips[name]={schema:'chibi-clip/3',frames,output:{fps:24},segments:name==='thinking'
        ?{entry:once(1,54),loop:once(55,150,'loop'),exit:once(151,192)}:{once:once(1,count)}};
      images.clips[name]=Object.fromEntries(frames.map(f=>[f.index,name+f.index]));
    }
    s.run(`availableClipIds=new Set(Object.keys(model.clips));
      fidgetScheduler=new PetInteraction.IdleFidgetScheduler({},availableClipIds,()=>0,true);
      fidgetScheduler.reset(100);`);
    const cues=[];
    s.env.StageHost.call=async (kind,data)=>{if(kind==='character.reaction.frame')cues.push(data.phase)};
    const at=(ms,action,extra={})=>{
      s.env.performance.now=()=>ms;
      if(action)s.frame(null,action,'neutral',extra);
      else s.run('paint(performance.now(),true)');
      return s.draws.at(-1);
    };
    return {...s,at,cues};
  }

  function observedStage() {
    const s=dailyStage();
    const {clips,images}=s.env.bundle;
    const once=(start_frame,end_frame,playback='once')=>({start_frame,end_frame,playback});
    const poses=n=>Array.from({length:n},(_,i)=>({index:i+1}));
    clips.sit={schema:'chibi-clip/3',output:{fps:24},frames:poses(130),
      segments:{loop:once(1,96,'loop'),turn_front:once(97,111),turn_back:once(112,130)}};
    images.clips.sit=Object.fromEntries(clips.sit.frames.map(f=>[f.index,'stand'+f.index]));
    s.run('stance=null');
    clips.greeting={schema:'chibi-clip/3',output:{fps:12},
      frames:Array.from({length:64},(_,i)=>({index:i+1})),
      segments:{entry:once(1,10),loop:once(11,24,'loop'),exit:once(45,64)}};
    images.clips.greeting=Object.fromEntries(clips.greeting.frames.map(f=>[f.index,'wave'+f.index]));
    s.env.StageHost.call=async (name,data)=>{
      if(name==='character.expression')s.receipts.push({...data});
    };
    const samples=[];
    const at=(ms,...args)=>{
      s.at(ms,...args);
      const p=s.run('pet.dataset');
      samples.push([p.renderClip,p.renderSegment,+p.renderIndex]);
      return samples.at(-1);
    };
    const step=(start,end,interval=33)=>{for(let t=start;t<=end;t+=interval)at(t);};
    const begin=(ms,actionId,emotion=null,action=actionId??'sit')=>at(ms,action,{
      expressionId:id,expression:{id,actionId,emotion,releasing:false},emotion:emotion??'neutral',allowFidgets:false});
    const release=(ms,actionId,emotion=null,action='sit')=>at(ms,action,{
      expression:{id,actionId,emotion,releasing:true}});
    return {...s,at,step,begin,release,samples};
  }

  test('the host waits for the actual last nod frame and standing draw despite jitter',()=>{
    const {begin,at,step,release,receipts,samples}=observedStage();
    begin(100,'nod');
    assert.equal(receipts.length,1);
    step(140,4040,39);
    assert.ok(!samples.some(([c,,i])=>c==='nod' && i===96));
    assert.deepEqual(release(4110,'nod'),['nod','once',96]);
    assert.equal(receipts.length,1);
    assert.deepEqual(at(4152),['sit','loop',1]);
    assert.deepEqual(receipts[1],{id,phase:'ended',reason:'settled',body:true,face:false});
    at(4194,'sit');at(4300);
    assert.equal(receipts.length,2);
  });

  test('tracking a wave waits for its actual exit and the full turn back to standing',()=>{
    const {begin,at,step,release,receipts,samples}=observedStage();
    begin(100,'greet_proactive');
    step(130,700,30);
    assert.equal(receipts.length,0);
    at(725);
    step(755,3080,30);
    assert.equal(receipts[0].body,true);
    release(3100,'greet_proactive');
    step(3130,5000,30);
    assert.ok(samples.some(([c,,i])=>c==='greeting' && i===64));
    assert.equal(receipts.length,1);
    step(5030,6000,30);
    assert.ok(samples.some(([,seg,i])=>seg==='turn_back' && i===130));
    assert.deepEqual(receipts[1],{id,phase:'ended',reason:'settled',body:true,face:false});
    assert.equal(receipts.length,2);
  });

  test('release during a long thought waits for the actual lowering, not the first loop or slot expiry',()=>{
    const {begin,step,release,receipts,samples}=observedStage();
    begin(100,'thinking');
    step(133,3070);
    release(3100,'thinking',null,'thinking');
    step(3133,12580);
    assert.equal(receipts.length,1);
    release(12600,'thinking');
    step(12633,17100);
    assert.ok(samples.some(([c,,i])=>c==='thinking' && i===192));
    assert.deepEqual(receipts[1],{id,phase:'ended',reason:'settled',body:true,face:false});
  });

  test('from an active thought, lower the hand before turning for a wave and never confirm the turn',()=>{
    const {at,step,begin,release,receipts,samples}=observedStage();
    at(100,'thinking');
    step(133,4330);
    const last=samples.at(-1);
    assert.equal(last[1],'loop');
    assert.deepEqual(begin(4330,'greet_proactive'),last);
    step(4363,8300);
    assert.equal(receipts.length,0);
    step(8330,8850);
    assert.equal(receipts.length,1);
    assert.equal(receipts[0].body,true);
    const lowered=samples.findIndex(([c,,i])=>c==='thinking' && i===192);
    const turning=samples.findIndex(([,seg])=>seg==='turn_front');
    const waved=samples.findIndex(([c])=>c==='greeting');
    assert.ok(lowered>0 && turning>lowered && waved>turning);
    step(8880,11000);
    release(11010,'greet_proactive');
    step(11040,14000);
    assert.deepEqual(receipts[1],{id,phase:'ended',reason:'settled',body:true,face:false});
  });

  test('the selected standing fallback and neutral face cannot stand in for what the tool requested',()=>{
    const {at,receipts}=observedStage();
    at(100,'sit',{expressionId:id,expression:{id,actionId:'nod',emotion:'shy',releasing:false}});
    assert.equal(receipts[0].body,false);
    assert.equal(receipts[0].face,false);
  });

  test('an older host still receives exactly the original first-draw contract',()=>{
    const {at,step,receipts}=observedStage();
    at(100,'nod',{expressionId:id});
    step(130,4110,30);
    at(4130,'sit');
    step(4160,4750,30);
    assert.deepEqual(receipts,[{id,body:true,face:false,symbol:false}]);
  });

  test('a clock jump, hidden tab or missing final image cannot certify a playback',()=>{
    for(const problem of ['gap','hidden','fallback']){
      const {begin,step,at,release,receipts,env}=observedStage();
      begin(100,'nod');
      if(problem==='hidden'){env.document.hidden=true;at(115);env.document.hidden=false;}
      if(problem==='fallback')delete env.bundle.images.clips.nod[96];
      if(problem!=='gap')step(130,4099,30);
      release(4110,'nod');
      step(4140,4900,30);
      assert.equal(receipts.length,2,problem);
      assert.equal(receipts[1].phase,'ended');
      assert.equal(receipts[1].reason,problem==='hidden'?'unavailable':'gap',problem);
      assert.equal(receipts[1].body,false);
    }
  });

  test('cancellation to idle and resume cannot finish a cancelled nod or trigger its delayed voice',()=>{
    for(const mode of ['cancel','pause']){
      const {at,step,events,receipts,run}=observedStage();
      at(100,'nod',{expressionId:id,expression:{id,actionId:'nod',emotion:'happy',releasing:false},
        reactionId:'voice',reactionAction:'nod',emotion:'happy',allowFidgets:false});
      step(140,740,40);
      if(mode==='pause'){
        events.get('character.suspend')({suspended:true});
        events.get('character.suspend')({suspended:false});
      }
      assert.equal(at(780,'sit')[0],'sit',mode);
      assert.equal(at(1390)[0],'sit');
      assert.equal(run('reaction'),null);
      assert.equal(receipts.length,2);
      assert.equal(receipts[1].reason,mode==='cancel'?'preempted':'unavailable');
    }
  });

  test('a preempting touch or suspension ends only the matching monitor, never the next gesture',()=>{
    for(const suspend of [true,false]){
      const {begin,at,step,events,receipts}=observedStage();
      begin(100,'nod');
      step(130,600,30);
      if(suspend) {
        events.get('character.suspend')({suspended:true});
        events.get('character.suspend')({suspended:false});
      } else at(620,'head_pat');
      at(850,'sit');step(880,5000,30);
      assert.equal(receipts.length,2);
      assert.deepEqual(receipts[1],{id,phase:'ended',reason:suspend?'unavailable':'preempted',body:false,face:false});
    }
  });

  test('a pure expression finishes only after real face paint, sustained intensity and neutral recovery',()=>{
    for(const ink of [true,false]){
      const {env,run,begin,release,step,receipts}=observedStage();
      const doc=env.bundle.clips.sit;
      for(const f of doc.frames)
        f.face={width:1,height:1,box:[0,0,1,1],data:[1480*16,1120*16,ink?255:0],pose:{}};
      env.document.createElement=()=>({getContext:()=>({createImageData:()=>({data:new Uint8ClampedArray(4)}),putImageData(){}})});
      run(readFileSync(new URL('face-track.js',root),'utf8'));
      run('model.palette=[0,1,2].map(()=>new Uint8Array(327680));player.painter=new StageFace.Painter()');
      begin(100,null,'happy');
      step(133,3090);
      assert.equal(receipts[0].face,ink);
      release(3100,null,'happy');
      step(3133,3310);
      assert.equal(receipts.length,1);
      step(3340,4250);
      assert.deepEqual(receipts[1],{id,phase:'ended',reason:'settled',body:false,face:ink});
    }
  });

  test('a named mood on a zero-weight tick waits for face contribution before confirming',()=>{
    const {env,at,run,begin,receipts}=observedStage();
    for(const f of env.bundle.clips.sit.frames)
      f.face={width:1,height:1,box:[0,0,1,1],data:[1480*16,1120*16,255],pose:{}};
    env.document.createElement=()=>({getContext:()=>({createImageData:()=>({data:new Uint8ClampedArray(4)}),putImageData(){}})});
    run(readFileSync(new URL('face-track.js',root),'utf8'));
    run('model.palette=[0,1,2].map(()=>new Uint8Array(327680));player.painter=new StageFace.Painter()');
    at(200,'sit');
    begin(200,null,'happy');
    assert.equal(run("player.painter.track.intensity('happy')"),0);
    assert.equal(receipts.length,0);
    at(234);
    assert.equal(receipts.length,1);
    assert.equal(receipts[0].face,true);
  });

  test('face weights crossfade within one full expression, keep speech and release for authored contact',()=>{
    const s=stage();
    s.run(readFileSync(new URL('face-track.js',root),'utf8'));
    const track=s.run('new StageFace.FaceTrack()');
    let t=0;
    for(const emotion of ['happy','surprised','shy','thinking','sleepy','happy']){
      for(let i=0;i<32;i++){
        const pose=track.sample({},emotion,'mouth_open',t+=30,true,true);
        assert.ok(track.weights.reduce((x,y)=>x+y,0)<=1.000001,emotion);
        assert.ok(track.cheeks.reduce((x,y)=>x+y,0)<=1.000001,emotion);
        if(t>90)assert.equal(pose.speech,.64);
      }
      assert.ok(Math.max(...track.weights)>.999);
    }
    const contact=track.sample({joy:0,shy:.2},'happy','mouth_open',t+30,false,true);
    assert.equal(contact.joy,0);
    assert.equal(contact.shy,.2);
    assert.equal(contact.speech,.64);
  });

  test('proactive openings finish into one pickup without claiming a private expression or an early handover',()=>{
    for(const [opening,duration,wait,body,last] of [
      ['nod',4200,4200,'nod',96],
      ['thinking',2500,5000,'thinking',192],
      ['greet_proactive',2700,5300,'greeting',64]]){
      const {env,run,at,step,samples,receipts}=observedStage();
      const {images,clips}=env.bundle;
      for(const [name,n] of [['letter_enter',86],['holding_letter',72],['letter_exit',82]]){
        const seg=name==='holding_letter'?'loop':'once';
        const frames=Array.from({length:n},(_,i)=>({index:i+1}));
        clips[name]={schema:'chibi-clip/3',frames,output:{fps:24},
          segments:{[seg]:{start_frame:1,end_frame:n,playback:seg}}};
        images.clips[name]=Object.fromEntries(frames.map(f=>[f.index,name+f.index]));
      }
      run(readFileSync(new URL('face-track.js',root),'utf8'));
      run('availableClipIds=new Set(Object.keys(model.clips));letterTrack=new StageFace.LetterTrack()');
      const letter={emotion:'happy',allowFidgets:false};
      at(100,opening,letter);
      step(130,99+duration,30);
      if(wait>duration){
        at(100+duration,'sit',{...letter,allowFidgets:opening==='thinking'});
        step(130+duration,99+wait,30);
      }
      assert.ok(samples.some(([c,,i])=>c===body && i===last),opening);
      assert.deepEqual(at(100+wait,'holding_letter',letter),['letter_enter','once',1]);
      step(130+wait,100+wait+5400,30);
      assert.equal(samples.at(-1)[0],'holding_letter');
      assert.equal(samples.filter(([c],i)=>c==='letter_enter' && samples[i-1]?.[0]!==c).length,1);
      assert.ok(!samples.some(([c])=>c==='letter_exit'));
      assert.deepEqual(receipts,[]);
    }
  });

  function invitationStage(s=observedStage()) {
    const queued=[],signals=[];
    const {env,events}=s;
    env.requestAnimationFrame=fn=>queued.push(fn);
    env.innerWidth=320;
    env.innerHeight=480;
    const target=env.document.querySelector('#bubbleOpen');
    target.hidden=false;
    target.getBoundingClientRect=()=>({left:10,right:260,top:6,bottom:61,width:250,height:55});
    target.checkVisibility=()=>true;
    env.StageHost.call=async (name,data)=>{
      if(name==='proactive.presented')signals.push({...data});
    };
    const show=(ticket=id,proposal='proposal')=>events.get('proactive.bubble')({
      id:proposal,receipt:ticket,text:proposal?'fixture':''
    });
    const tick=()=>{for(const next of queued.splice(0))next();};
    return {...s,target,show,signals,tick};
  }

  test('an invitation waits for a visible preview across frames, without waiting for a voice or the pickup',()=>{
    const {show,signals,tick}=invitationStage();
    show();
    assert.deepEqual(signals,[]);
    tick();
    assert.deepEqual(signals,[]);
    tick();
    assert.deepEqual(signals,[{id,phase:'visible'}]);
    show();
    tick();tick();
    assert.equal(signals.length,1);
  });

  test('a stale preview, hidden target, pause or offscreen rectangle cannot establish delivery',()=>{
    for(const change of ['withdraw','hidden','suspend','transparent','outside','oldHost']){
      const {show,signals,tick,env,events,target}=invitationStage();
      show(change==='oldHost'?null:id);
      tick();
      if(change==='withdraw')show(null,null);
      if(change==='hidden')env.document.hidden=true;
      if(change==='suspend')events.get('character.suspend')({suspended:true});
      if(change==='transparent')target.checkVisibility=()=>false;
      if(change==='outside')target.getBoundingClientRect=()=>({left:-220,right:-20,top:8,bottom:68,width:200,height:60});
      tick();tick();
      assert.deepEqual(signals,[],change);
    }
    const {show,signals,tick}=invitationStage();
    show();tick();
    const next='b'.repeat(32);
    show(next,'other');tick();
    assert.deepEqual(signals,[]);
    tick();
    assert.deepEqual(signals,[{id:next,phase:'visible'}]);
  });

  test('one holding receipt requires the correlated letter loop on canvas, never a pickup, resume or stale letter',()=>{
    const {show,signals,tick,env,run,at,step}=invitationStage();
    const {images,clips}=env.bundle;
    for(const [name,n] of [['letter_enter',86],['holding_letter',72],['letter_exit',82]]){
      const seg=name==='holding_letter'?'loop':'once';
      const frames=Array.from({length:n},(_,i)=>({index:i+1}));
      clips[name]={schema:'chibi-clip/3',frames,output:{fps:24},
        segments:{[seg]:{start_frame:1,end_frame:n,playback:seg}}};
      images.clips[name]=Object.fromEntries(frames.map(f=>[f.index,name+f.index]));
    }
    run(readFileSync(new URL('face-track.js',root),'utf8'));
    run('availableClipIds=new Set(Object.keys(model.clips));letterTrack=new StageFace.LetterTrack()');
    show();tick();tick();
    at(100,'holding_letter',{invitationReceipt:id});
    step(130,3100,40);
    assert.deepEqual(signals,[{id,phase:'visible'}]);
    step(3130,5400,40);
    assert.deepEqual(signals,[{id,phase:'visible'},{id,phase:'held'}]);
    const next='c'.repeat(32);
    show(next,'later');tick();tick();
    step(5450,6600,40);
    assert.deepEqual(signals.at(-1),{id:next,phase:'visible'});
    assert.equal(signals.length,3);
  });

  test('a real preview click before the second paint is evidence once, a scripted click is not',()=>{
    for(const kind of ['open','dismiss','script','hidden']){
      const {show,env,tick,target}=invitationStage();
      const events=[];
      env.StageHost.call=async (name,data)=>events.push([name,data.id,data.phase]);
      show();tick();
      env.document.hidden=kind==='hidden';
      const node=kind==='dismiss'?env.document.querySelector('#bubbleDismiss'):target;
      node.onclick({isTrusted:kind!=='script'});
      if(kind==='open'||kind==='dismiss'){
        tick();
        assert.deepEqual(events,[['proactive.presented',id,'visible'],['proactive.'+kind,'proposal',undefined]]);
      } else assert.equal(events.some(([name])=>name==='proactive.presented'),false);
    }
  });

  test('preview samples on opposite sides of suspension do not count as consecutive',()=>{
    const {show,tick,events,signals}=invitationStage();
    show();tick();
    events.get('character.suspend')({suspended:true});
    events.get('character.suspend')({suspended:false});
    tick();
    assert.deepEqual(signals,[]);
    tick();
    assert.deepEqual(signals,[{id,phase:'visible'}]);
  });

  function transitionStage(){
    const s=observedStage();
    const {clips,images}=s.env.bundle;
    const lengths={focus_enter:72,focus_work:96,focus_exit:72,letter_enter:86,holding_letter:72,
      letter_exit:82,rest_lower:96,rest_seat:48,rest_recline:82,rest_sleep:50,
      rest_wake:36,rest_rise:84,rest_stand:84,tired_enter:84,tired_hold:96,tired_exit:60};
    for(const [name,n] of Object.entries(lengths)){
      const seg=['focus_work','holding_letter','tired_hold','rest_seat','rest_sleep'].includes(name)?'loop':'once';
      const frames=Array.from({length:n},(_,i)=>({index:i+1}));
      clips[name]={schema:'chibi-clip/3',frames,output:{fps:24},
        segments:{[seg]:{start_frame:1,end_frame:n,playback:seg}}};
      images.clips[name]=Object.fromEntries(frames.map(f=>[f.index,name+f.index]));
    }
    s.run(readFileSync(new URL('face-track.js',root),'utf8'));
    s.run(`availableClipIds=new Set(Object.keys(model.clips));
      restTrack=new StageFace.RestTrack();prepareRest=()=>true;
      focusTrack=new StageFace.FocusTrack();prepareFocus=()=>true;
      letterTrack=new StageFace.LetterTrack()`);
    return s;
  }

  test('a conversation during a nap waits for the real body instead of reporting the resting pose',()=>{
    const {at,step,begin,samples,receipts}=transitionStage();
    at(100,'sit',{restGoal:'Nap',allowFidgets:false});
    step(140,940,40);
    assert.equal(samples.at(-1)[0],'tired_enter');
    begin(950,'nod','happy');
    assert.deepEqual(receipts,[]);
    step(990,2400,25);
    assert.deepEqual(samples.find(([name])=>name==='nod'),['nod','once',1]);
    assert.equal(receipts.length,1);
    assert.equal(receipts[0].body,true);
  });

  test('focus finishes its current stroke before a letter, an explicit nod or a reply',()=>{
    for(const next of ['holding_letter','nod','thinking']){
      const {at,step,begin,samples,receipts}=transitionStage();
      at(100,'sit',{working:true,allowFidgets:false});
      step(140,3520,40);
      assert.equal(samples.at(-1)[0],'focus_work');
      if(next==='holding_letter')at(3530,next,{allowFidgets:false});
      else begin(3530,next);
      assert.equal(samples.at(-1)[0],'focus_work');
      step(3550,6200,25);
      assert.deepEqual(receipts,[]);
      step(6225,8000,25);
      const body=next==='holding_letter'?'letter_enter':next;
      const i=samples.findIndex(([clip])=>clip===body);
      assert.ok(i>0,body);
      assert.equal(samples[i-1][0],'focus_exit');
      assert.equal(samples[i-1][2],72);
      assert.equal(samples[i][2],1);
      if(next!=='holding_letter')assert.equal(receipts[0].body,true);
    }
  });

  test('entering focus settles a fidget, but direct contact still preempts an exit',()=>{
    const {at,step,run,samples}=transitionStage();
    run("fidgetScheduler.active={clipId:'stretch_yawn',startedAt:100,untilMs:5100}");
    at(1100);
    const before=samples.at(-1);
    assert.equal(before[0],'stretch_yawn');
    assert.deepEqual(at(1101,'sit',{working:true,allowFidgets:false}),before);
    step(1126,2300,25);
    assert.equal(samples.at(-1)[0],'focus_enter');
    at(2310,'thinking',{allowFidgets:false});
    assert.equal(samples.at(-1)[0],'focus_enter');
    at(2430,'poke_cheek',{allowFidgets:false});
    assert.equal(samples.at(-1)[1],'turn_front');
    step(2450,3190,20);
    assert.equal(samples.at(-1)[0],'poke_cheek');
    assert.equal(run('focusTrack.start'),undefined);
  });

  test('an opened letter finishes its handover if conversation starts, a shelved one retracts',()=>{
    for(const opened of [true,false]){
      const {at,step,begin,samples,receipts}=transitionStage();
      at(100,'holding_letter',{allowFidgets:false});
      step(140,3700,40);
      assert.equal(samples.at(-1)[0],'holding_letter');
      at(3710,'sit',{releaseLetter:opened});
      step(3735,4000,25);
      begin(4010,'nod');
      const exit=opened?'letter_exit':'letter_enter';
      assert.equal(samples.at(-1)[0],exit);
      assert.deepEqual(receipts,[]);
      step(4035,8100,25);
      const first=samples.findIndex(([c])=>c==='nod');
      assert.ok(first>0);
      assert.deepEqual(samples[first-1],[exit,'once',opened?82:1]);
      assert.equal(samples[first][2],1);
      assert.equal(samples.some(([c])=>c==='letter_exit'),opened);
      assert.equal(receipts[0].body,true);
    }
  });

  test('a turn superseded before waking cannot play later or claim a first draw',()=>{
    const {at,step,begin,receipts,samples}=transitionStage();
    at(100,'sit',{restGoal:'Sleep',allowFidgets:false});
    step(140,12200,40);
    assert.equal(samples.at(-1)[0],'rest_sleep');
    begin(12210,'thinking');
    at(12510,'sit');
    step(12550,23900,40);
    assert.deepEqual(receipts,[]);
    assert.ok(!samples.some(([c])=>c==='thinking'));
    assert.equal(samples.at(-1)[0],'sit');
  });

  test('the invitation call requires a visible matching hold and follows its receipt even after a skipped frame',()=>{
    for(const state of ['normal','gap','hidden','stale','occluded','question']){
      const {at,step,show,tick,env,target}=invitationStage(transitionStage());
      const phases=[];
      env.StageHost.call=async (name,data)=>{
        if(name==='proactive.presented'||name==='character.reaction.frame')phases.push(data.phase);
      };
      if(state!=='question'){
        show();
        if(state==='hidden')target.hidden=true;
        tick();tick();
      }
      if(state==='occluded')target.checkVisibility=()=>false;
      at(100,'holding_letter',{reactionId:'cue',reactionAction:state==='question'?'question':'invitation',
        invitationReceipt:state==='question'?null:state==='stale'?'b'.repeat(32):id,allowFidgets:false});
      step(140,3640,40);
      if(state==='gap')at(3880);
      step(state==='gap'?3920:3680,4300,40);
      if(state==='question')assert.deepEqual(phases,['question']);
      else if(state==='normal'||state==='gap')assert.deepEqual(phases,['visible','held','invitation']);
      else assert.deepEqual(phases,state==='hidden'?[]:['visible'],state);
    }
  });

  const realIndex=process.env.FGO_PET_TEST_MASH_V5_INDEX;
  if(realIndex)test('local V5 metadata, face maps and the actual paint cadence reach a single terminal result',async()=>{
    const pack=JSON.parse(readFileSync(realIndex,'utf8').replace(/^\uFEFF/,''));
    const prepare=observedStage();
    const installRig=s=>{
      Object.assign(s.env,{Blob,DecompressionStream,atob});
      s.env.document.createElement=()=>({getContext:()=>({
        createImageData:(w,h)=>({data:new Uint8ClampedArray(w*h*4)}),putImageData(){}
      })});
      // Keep per-pixel Math calls local in the VM when walking full-resolution UV maps.
      const shader=readFileSync(new URL('face-track.js',root),'utf8');
      s.run('const StageFace=((Math)=>{\n'+shader+'\nreturn StageFace;})(Math);');
    };
    installRig(prepare);
    const rig=prepare.run('StageFace');
    const palette=await rig.palette(pack.faceAtlas);
    for(const name of ['sit','nod','thinking','greeting'])await rig.prepare(pack.clips[name]);
    const cases=[
      ['nod','happy'],['greet_proactive','shy'],['thinking','serious'],
      ...['happy','shy','sleepy','surprised','serious','neutral'].map(e=>[null,e])
    ];
    for(const [action,emotion] of cases){
      const s=observedStage();
      installRig(s);
      const model=s.env.bundle;
      model.palette=palette;
      for(const name of ['sit','nod','thinking','greeting']){
        model.clips[name]=pack.clips[name];
        model.images.clips[name]=Object.fromEntries(pack.clips[name].frames.map(f=>[f.index,name+f.index]));
      }
      s.run('player.painter=new StageFace.Painter();letterTrack=new StageFace.LetterTrack()');
      const end=action==='nod'?4120:action==='thinking'?9510:3170;
      s.begin(100,action,emotion);
      const cadence=[16,17,20,15,17,35,16,24];
      let i=0;
      function advance(start,until){
        for(let now=start;now<until;now+=cadence[i++%cadence.length]){
          s.env.performance.now=()=>now;
          s.run('paint(performance.now())');
        }
      }
      advance(115,end);
      assert.equal(s.receipts.length,1,action??emotion);
      assert.equal(s.receipts[0].face,true,emotion);
      if(action)assert.equal(s.receipts[0].body,true,action);
      s.release(end,action,emotion);
      advance(end+17,end+5000);
      assert.equal(s.receipts.length,2,action??emotion);
      assert.deepEqual(s.receipts[1],{id,phase:'ended',reason:'settled',body:!!action,face:true},action??emotion);
      assert.ok(s.run('player.painter.track.neutral'));
    }
    // Use the same decoded face rig across activity boundaries. Canvas images
    // are fixture handles, while all timing, UVs and mouth weights come from V5.
    const tracks=['focus_enter','focus_work','focus_exit','letter_enter','holding_letter','letter_exit',
      'tired_enter','tired_hold','tired_exit'];
    for(const name of tracks)await rig.prepare(pack.clips[name]);
    const s=invitationStage();
    installRig(s);
    const model=s.env.bundle;
    model.palette=palette;
    for(const name of [...tracks,'sit','nod','thinking']){
      model.clips[name]=pack.clips[name];
      model.images.clips[name]=Object.fromEntries(pack.clips[name].frames.map(f=>[f.index,name+f.index]));
    }
    s.run(`availableClipIds=new Set(Object.keys(model.clips));
      player.painter=new StageFace.Painter();letterTrack=new StageFace.LetterTrack();
      focusTrack=new StageFace.FocusTrack();prepareFocus=()=>true;
      restTrack=new StageFace.RestTrack();prepareRest=()=>true`);
    const order=[];
    s.env.StageHost.call=async (name,data)=>{
      if(name==='proactive.presented'||name==='character.reaction.frame')order.push(data.phase);
      if(name==='character.expression')s.receipts.push({...data});
    };
    s.at(100,'sit',{working:true,allowFidgets:false});
    s.step(135,3420,39);
    s.show();s.tick();s.tick();
    const item={invitationReceipt:id,emotion:'shy',allowFidgets:false};
    s.at(3430,'holding_letter',item);
    s.step(3468,7140,38);
    assert.ok(s.samples.some(([c])=>c==='focus_exit'));
    assert.equal(s.samples.at(-1)[0],'letter_enter');
    assert.deepEqual(order,['visible']);
    s.step(7170,11100,38);
    assert.deepEqual(order,['visible','held']);
    assert.equal(s.samples.at(-1)[0],'holding_letter');
    assert.ok(s.run('player.painter.track.weights[1]>.95'));
    s.at(11110,'holding_letter',{...item,speaking:true,mouth:'mouth_slight'});
    s.step(11152,11310,40);
    assert.equal(s.run('player.painter.track.speech'),.25);
    s.at(11320,'holding_letter',item);
    s.step(11360,11600,40);
    assert.equal(s.run('player.painter.track.speech+player.painter.track.talking'),0);
    assert.ok(s.run('player.painter.track.weights[1]>.95'));
    s.show(null,null);
    s.at(11610,'sit',{releaseLetter:true,allowFidgets:false});
    s.step(11650,17500,40);
    assert.ok(s.samples.some(([c])=>c==='letter_exit'));
    assert.ok(s.run('player.painter.track.neutral'));
    s.at(17520,'sit',{restGoal:'Nap',allowFidgets:false});
    s.step(17560,18320,40);
    s.begin(18335,'nod','happy');
    assert.deepEqual(s.receipts,[]);
    s.step(18370,20200,36);
    assert.deepEqual(s.samples.find(([c])=>c==='nod'),['nod','once',1]);
    assert.equal(s.receipts[0].body,true);
  });

  test('daily thinking starts angled, loops for 60s, closes at the nearer seam and nods once',()=>{
    const {at}=dailyStage();
    assert.equal(at(100,'thinking'),'thinking1');
    assert.equal(at(2349),'thinking54');
    assert.equal(at(2350),'thinking55');
    for(let i=0;i<=1440;i++) assert.equal(at(2350+(i+.1)*1000/24),'thinking'+(55+i%96));
    assert.equal(at(62850),'thinking67');
    assert.equal(at(62850,'nod',{allowFidgets:false}),'thinking67');
    assert.equal(at(63100),'thinking61');
    assert.equal(at(63350),'thinking151');
    assert.equal(at(65090),'thinking192');
    assert.equal(at(65100),'nod1');
    assert.equal(at(65850,'sit'),'nod19');
    assert.equal(at(69099),'nod96');
    assert.equal(at(69100),'stand');
  });

  test('early reply lowers from the displayed hand and physical contact cancels a pending nod',()=>{
    const {at}=dailyStage();
    at(100,'thinking');
    assert.equal(at(1100),'thinking25');
    assert.equal(at(1100,'nod'),'thinking25');
    assert.equal(at(1600),'thinking13');
    assert.equal(at(1600,'head_pat'),'turn2');
    assert.equal(at(2225),'head_pat1');
    assert.equal(at(3450,'idle'),'turn17');
    assert.equal(at(4250),'stand');
  });

  test('only explicit nod and thinking entry receipts trigger short replies, once on the painted beat',()=>{
    const {at,cues}=dailyStage();
    at(100,'nod',{reactionId:'n',reactionAction:'nod'});
    assert.equal(at(1299),'nod29');
    assert.deepEqual(cues,[]);
    assert.equal(at(1310),'nod30');
    at(1330);at(1340);
    assert.deepEqual(cues,['nod']);
    at(4105,'sit');
    at(4300,'thinking',{reactionId:'t',reactionAction:'thinking'});
    at(5300);at(9300);
    assert.deepEqual(cues,['nod','thinking']);
  });

  test('a new conversation lets an idle stretch lower safely, but touch always wins',()=>{
    for(const [index,after] of [[25,13],[95,107]]){
      const {run,at}=dailyStage();
      run("fidgetScheduler.active={clipId:'stretch_yawn',startedAt:100,untilMs:5100}");
      const t=100+(index-.9)*1000/24;
      assert.equal(at(t),'stretch_yawn'+index);
      assert.equal(at(t,'sit',{allowFidgets:false}),'stretch_yawn'+index);
      assert.equal(at(t+500),'stretch_yawn'+after);
      at(t+610,'thinking',{allowFidgets:false});
      assert.equal(at(t+1200),'thinking1');
      assert.equal(at(t+1210,'head_pat'),'turn2');
    }
  });

  test('touch cancels an in-flight return, including pending thought and gesture clocks',()=>{
    const {run,at}=dailyStage();
    run("fidgetScheduler.active={clipId:'stretch_yawn',startedAt:100,untilMs:5100}");
    assert.equal(at(2100),'stretch_yawn49');
    at(2100,'thinking');
    assert.equal(at(2350),'stretch_yawn43');
    assert.equal(at(2370,'head_pat'),'turn2');
    assert.equal(at(2995),'head_pat1');
  });

  function pointerStage(y = 58) {
    const {run,env}=stage();
    const calls=[];
    env.StageHost.call=async (type,data)=>calls.push([type,data]);
    env.innerWidth=256;
    env.innerHeight=300;
    env.bundle.palette={};
    env.bundle.clips.head_pat={segments:{once:{start_frame:1,end_frame:66}}};
    run(`
      pet.setPointerCapture=()=>{};
      $('#petCanvas').getBoundingClientRect=()=>({left:0,top:0,width:256,height:256});
      player.lastFrameMeta={face:{},head_anchor:{center_px:[265,177]},alpha_bounds_px:[140,46,360,466]};
      function down(y) { pet.onpointerdown({pointerId:1,button:0,screenX:100,screenY:100,clientX:125,clientY:y/2}); }
      function move(x,y,id=1) { pet.onpointermove({pointerId:id,buttons:1,screenX:100+x,screenY:100+y}); }
      function up() { pet.onpointerup({type:'pointerup',pointerId:1});pet.onclick({detail:1}); }
    `);
    const begin=()=>run('down('+y+')');
    return {run,begin,calls};
  }

  test('held horizontal strokes on the crown trigger once, without moving or dropping the pet', () => {
    for(const dx of [-22,22]){
      const {run,begin,calls}=pointerStage();
      run('move(32,1)');
      begin();
      run('move(2,-1);move(26,0,2)');
      assert.deepEqual(calls,[]);
      run('move('+dx+',3)');
      assert.equal(calls[0]?.[1]?.gesture,'stroke');
      assert.equal(calls[0]?.[1]?.zone,'head');
      run('move(0,1);move(-32,2);move(24,-4);up()');
      assert.deepEqual(calls.map(c=>c[0]),['proactive.click']);
    }
  });

  test('tap, downwards slip and cancellation do not stroke or lift, and an upward pull grabs the head', () => {
    const {run,begin,calls}=pointerStage();
    begin();
    run('move(3,2);up()');
    assert.equal(calls.length,1);
    assert.equal(calls[0][1].gesture,'tap');
    calls.length=0;
    begin();
    run('move(0,25);up()');
    begin();
    run("pet.onpointercancel({type:'pointercancel',pointerId:1});move(18,0);");
    assert.deepEqual(calls,[]);
    begin();
    run('move(3,-19);move(40,-21);up()');
    assert.equal(calls[0][1].zone,'head');
    assert.deepEqual(calls.map(c=>c[0]),['character.grab','character.move','character.release']);
  });

  test('cheek taps and sideways body drags keep their original routes', () => {
    const cheek=pointerStage(201);
    cheek.begin();
    cheek.run('up()');
    assert.equal(cheek.calls.at(-1)[1].zone,'cheek');
    const body=pointerStage(265);
    body.begin();
    body.run('move(24,0);up()');
    assert.deepEqual(body.calls.map(c=>c[0]),['character.grab','character.move','character.release']);
  });

  test('the authored head pat owns its smile up to frame 66 and hands back a neutral face', () => {
    const {env, frame, draws, run} = stage({overlay:true});
    const frames = Array.from({length:66},(_,i)=>({index:i+1}));
    env.bundle.clips.head_pat = {frames,output:{fps:12},face_overlay:{enabled:false},
      segments:{once:{start_frame:1,end_frame:66,playback:'once'}}};
    env.bundle.images.clips.head_pat=Object.fromEntries(frames.map(f=>[f.index,'pat'+f.index]));
    run("availableClipIds.add('head_pat')");
    frame(null,'head_pat','neutral');
    run('paint(5580,true)');
    assert.equal(draws.at(-1),'pat66');
    run('paint(5610,true)');
    assert.equal(draws.at(-1),'ordinary');
  });

  function waiting() {
    const s = stage();
    const model = s.env.bundle;
    model.clips.holding_letter = {
      frames: Array.from({length:6}, (_,i) => ({index:i+1})),
      segments: {
        entry:{start_frame:1,end_frame:2,playback:'once'},
        loop:{start_frame:3,end_frame:4,playback:'loop'},
        exit:{start_frame:5,end_frame:6,playback:'once'},
      }
    };
    model.images.clips.holding_letter = {1:'take',2:'lift',3:'wait',4:'wait',5:'give',6:'release'};
    s.run("availableClipIds.add('holding_letter')");
    s.frame(null,'holding_letter','neutral');
    return s;
  }

  test('take a letter once, wait past the gesture TTL, release only after opening', () => {
    const s = waiting();
    assert.equal(s.draws.at(-1),'take');
    s.run('paint(3200,true);paint(10200,true)');
    assert.equal(s.draws.at(-1),'wait');
    assert.equal(s.draws.filter(x=>x==='take').length,1);
    s.env.performance.now=()=>10300;
    s.frame(null,'sit','neutral',{releaseLetter:true});
    assert.equal(s.draws.at(-1),'give');
    s.frame(null,'sit','neutral');
    s.run('paint(10400,true);paint(10700,true)');
    assert.equal(s.draws.at(-1),'stand');
    assert.equal(s.draws.filter(x=>x==='give').length,1);
    assert.ok(s.draws.includes('release'));
  });

  test('early open, dismiss and physical preemption never fabricate a handover', () => {
    for (const event of ['early','dismiss','touch']) {
      const s=waiting();
      if (event!=='early') s.run('paint(3500,true)');
      s.frame(null,event==='touch'?'head_pat':'sit','neutral',{releaseLetter:event!=='dismiss'});
      s.frame(null,'sit','neutral');
      s.run('paint(4000,true)');
      assert.equal(s.draws.includes('give'),false);
      assert.equal(s.draws.at(-1),'stand');
    }
  });

  test('missing waiting frames or exit segment cannot produce a handover', () => {
    for (const missing of ['loop','exit']) {
      const s=waiting();
      if (missing==='loop') {
        delete s.env.bundle.images.clips.holding_letter[3];
        delete s.env.bundle.images.clips.holding_letter[4];
      } else delete s.env.bundle.clips.holding_letter.segments.exit;
      s.run('paint(3200,true)');
      s.frame(null,'sit','neutral',{releaseLetter:true});
      assert.equal(s.draws.at(-1),'stand');
      assert.equal(s.draws.includes('give'),false);
    }
  });

  test('suspension during handover cancels the rest of the segment', () => {
    const s=waiting();
    s.run('paint(3200,true)');
    s.env.performance.now=()=>3250;
    s.frame(null,'sit','neutral',{releaseLetter:true});
    assert.equal(s.draws.at(-1),'give');
    s.events.get('character.suspend')({suspended:true});
    s.env.performance.now=()=>3350;
    s.events.get('character.suspend')({suspended:false});
    assert.equal(s.draws.at(-1),'stand');
    assert.equal(s.draws.includes('release'),false);
  });

  test('rest suppresses fidgets and wake starts a fresh idle interval', () => {
    const s=stage();
    s.run("fidgetScheduler=new PetInteraction.IdleFidgetScheduler({idle_fidgets:[{clip:'greeting',min_gap_sec:1}]},availableClipIds,()=>0); fidgetScheduler.reset(100)");
    s.frame(null,'sit','neutral',{allowFidgets:false});
    s.run('paint(301000,true)');
    assert.equal(s.draws.at(-1),'stand');
    s.env.performance.now=()=>301100;
    s.frame(null,'sit','neutral',{allowFidgets:true});
    assert.equal(s.draws.at(-1),'stand');
    s.run('paint(313200,true)');
    assert.equal(s.draws.at(-1),'wave');
  });
}

test('after drawing a real face the receipt is sent exactly once', () => {
  const s=stage({overlay:true});
  s.frame(id);
  s.frame(id);
  s.run('paint(250,true)');
  assert.ok(s.draws.includes('wave'));
  assert.ok(s.draws.includes('happy'));
  assert.deepEqual(s.receipts,[{id, body:true, face:true, symbol:true}]);
});

test('only a renderer with an independent thinking mapping can report that body', () => {
  const s=stage();
  s.run("diagnostic('STAGE_CHIBI_READY')");
  assert.equal(s.diagnostics.at(-1).thinkingClip, !pinned);
  s.frame(id,'thinking');
  assert.equal(s.receipts[0].body,!pinned);
});

test('baked, fallback and missing anchors never claim facial control', () => {
  for (const config of [{},{overlay:true,happy:false},{anchor:false}]) {
    const s=stage(config);
    s.frame(id);
    assert.deepEqual(s.receipts,[{id, body:true, face:false, symbol:config.anchor!==false}]);
  }
});

test('a standing proxy never counts as the requested action', () => {
  const s=stage();
  s.frame(id,'present_prop');
  assert.ok(s.draws.includes('stand'));
  assert.equal(s.receipts[0].body,false);
});

test('no receipt on failure, ordinary frames, or a suspended request replaced before paint', () => {
  const bad=stage({fail:true});
  bad.frame(id);
  assert.equal(bad.receipts.length,0);
  const s=stage();
  s.env.document.hidden=true;
  s.frame(id);
  s.env.document.hidden=false;
  s.frame(null,'sit','neutral');
  s.run('paint(300,true)');
  assert.equal(s.receipts.length,0);
});
