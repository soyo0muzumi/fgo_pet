import { test } from 'node:test';
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
const {FaceTrack, FocusTrack, LetterTrack, RestTrack, ink} = createRequire(import.meta.url)('../../../src/FgoPet.App/Stage/Web/pet-stage-r4/face-track.js');
const {AuthoredGrabMotion, ContactTrack} = createRequire(import.meta.url)('../../../src/FgoPet.App/Stage/Web/pet-stage-r4/pet-interaction.js');

test('contact follows a painted frame once and never replays a missed or suppressed cue',()=>{
  const track=new ContactTrack();
  const draw=(id,index,enabled=true,painted={sourceClip:id,frameIndex:index})=>
    track.step(id,'once',index,enabled,painted);
  assert.equal(draw('head_pat',9),null);
  assert.equal(draw('head_pat',10,true,{sourceClip:'sit',frameIndex:10}),null);
  assert.equal(draw('head_pat',11),'brush');
  assert.equal(draw('head_pat',12),null);
  assert.equal(draw('letter_enter',50),'letter');
  assert.equal(draw('holding_letter',3),null);
  assert.equal(draw('letter_enter',50,false),null);
  assert.equal(draw('letter_enter',51),null);
  assert.equal(draw('letter_exit',37),'offer');
  assert.equal(draw('letter_exit',38),null);
  assert.equal(draw('idle_tidy',72),null);
  assert.equal(draw('idle_tidy',57),null);
  assert.equal(draw('head_pat',10),'brush');
});

test('grabs sound at the hold and at actual ground contact, never while lowering or in the dizzy tail',()=>{
  for (const id of ['drag_head','drag_hand','drag_leg']) {
    const track=new ContactTrack();
    const draw=(segment,index,contact=false)=>track.step(id,segment,index,true,{sourceClip:id,frameIndex:index},contact);
    assert.equal(draw('lift',2),null);
    assert.equal(draw('lower',1,true),null);
    assert.equal(draw('hold',12),'sleeve');
    assert.equal(draw('hold',14),null);
    assert.equal(draw('land',43),null);
    assert.equal(draw('land',44,true),'land');
    assert.equal(draw('land',45,true),null);
    assert.equal(draw('dizzy',4,true),null);
  }
});

test('rest stays seated, breathes asleep for ten minutes, blinks awake and returns to sleep',()=>{
  const t=new RestTrack();
  let tick=0;
  const at=goal=>t.step(tick++*1000/24,goal);
  for(let i=0;i<144;i++){
    const p=at('Seat');
    assert.equal(p.clip,i<96?'rest_lower':'rest_seat');
    assert.equal(p.index,i<96?i+1:i-95);
  }
  for(let i=0;i<240;i++)assert.equal(at('Seat').clip,'rest_seat');
  for(let i=0;i<190;i++)at('Sleep');
  const breaths=new Set();
  for(let i=0;i<14400;i++){
    const p=at('Sleep');
    assert.equal(p.clip,'rest_sleep');
    breaths.add(p.index);
  }
  assert.ok(breaths.size>=36);
  for(let i=0;i<100;i++)at('Peek');
  assert.equal(at('Peek').clip,'rest_wake');
  for(let i=0;i<90;i++)assert.ok(['rest_wake','rest_sleep'].includes(at('Sleep').clip));
  assert.equal(at('Sleep').clip,'rest_sleep');
  const path=[];
  for(let i=0;i<300;i++){
    const p=at('Stand');
    if(!p)break;
    if(path.at(-1)!==p.clip)path.push(p.clip);
  }
  assert.deepEqual(path,['rest_sleep','rest_wake','rest_rise','rest_stand']);
  assert.equal(at('Stand'),null);
});

test('nap loops only the 96 authored closed-eye frames and exits once',()=>{
  const t=new RestTrack();
  const at=(n,g='Nap')=>t.step(n*1000/24,g);
  for(let i=0;i<84;i++)assert.equal(at(i).clip,'tired_enter');
  for(let i=84;i<420;i++)assert.equal(at(i).index,(i-84)%96+1);
  const exit=[];
  for(let i=420;i<540;i++){
    const p=at(i,'Stand');
    if(p?.clip==='tired_exit')exit.push(p.index);
  }
  assert.deepEqual(exit,Array.from({length:60},(_,i)=>i+1));
  assert.equal(at(540,'Stand'),null);
});

test('interruptions reverse the pose on screen without skipping into a sleep or rise',()=>{
  for(const goal of ['Sleep','Nap']){
    const t=new RestTrack();
    for(let i=0;i<37;i++)t.step(i*1000/24,goal);
    for(let i=37;i<73;i++)assert.equal(t.step(i*1000/24,'Stand').index,73-i);
    assert.equal(t.step(73*1000/24,'Stand'),null);
  }
});

test('one pickup across 60 seconds, one offer only when opened',()=>{
  const track=new LetterTrack();
  const at=(n,active=true)=>track.step(n*1000/24,active);
  assert.deepEqual(at(0),{clip:'letter_enter',index:1});
  assert.equal(at(85).index,86);
  for(let i=86;i<86+1440;i++){
    assert.deepEqual(at(i),{clip:'holding_letter',index:(i-86)%72+1});
  }
  track.finish(true);
  assert.equal(at(1526,false).clip,'holding_letter');
  assert.deepEqual(at(1527,false),{clip:'letter_exit',index:1});
  assert.equal(at(1608,false).index,82);
  assert.equal(at(1609,false),null);
});

test('early open retraces the drawn pickup and dismiss never reaches the offer',()=>{
  const t=new LetterTrack();
  t.step(0,true);
  t.step(1000,true);
  t.finish(true);
  assert.deepEqual(t.step(1100,false),{clip:'letter_enter',index:25});
  assert.equal(t.step(1600,false).index,13);
  assert.equal(t.step(2200,false),null);
  for(const [phase,dir] of [[17,-1],[60,1]]){
    const w=new LetterTrack();
    w.step(0,true,true);
    w.step(phase*1000/24,true);
    w.finish(false);
    const seq=Array.from({length:130},(_,i)=>w.step(3000+i*1000/24,false));
    assert.equal(seq[1].index,phase+1+dir);
    assert.ok(seq.some(f=>f?.clip==='letter_enter' && f.index===86));
    assert.equal(seq.some(f=>f?.clip==='letter_exit'),false);
    assert.equal(seq.at(-1),null);
  }
});

test('the matched suspended pose is silent until feet touch the ground',()=>{
  const doc={
    frames:[418,418,445,467,466].map(y=>({alpha_bounds_px:[10,20,300,y]})),
    authored_drag:{kind:'head',default_track:'main',tracks:{main:{first:1,land_start:3,last:5}}}
  };
  const grab=new AuthoredGrabMotion('drag_head',doc,'right',[0,0],260,[256,256]);
  assert.equal(grab.atContact(2),false);
  assert.equal(grab.atContact(3),false);
  assert.equal(grab.atContact(4),true);
});

test('an emotion transition and speech affect independent face channels', () => {
  const track=new FaceTrack();
  const pose={joy:0,shy:0,surprise:0,blink:0,x:0,y:0,cheeks:[0,0,0],lips:[0,0,0],light:1,breathe:0};
  const frame=(t,m='closed')=>track.sample(pose,'happy',m,t,true);
  frame(0);
  const mid=frame(110);
  assert.ok(mid.joy>0 && mid.joy<1 && mid.cheeks[0]<mid.joy);
  const rest=frame(900), spoken=frame(970,'mouth_open');
  assert.equal(spoken.joy,rest.joy);
  assert.ok(spoken.speech>0);
  const color=s=>{ const c=[0,0,0,0]; ink(s,[])(1200,1477,c);return c; };
  assert.notDeepEqual(color(rest),color(spoken));
  assert.equal(frame(1200).speech,0);
  assert.equal(track.sample({...pose,blink:1},'surprised','closed',1300,false).blink,1);
});
test('serious uses the fitted inward brow direction, relaxed lids and pressed lips',()=>{
  const track=new FaceTrack();
  track.sample({},'ordinary','closed',0,true);
  const face=track.sample({},'thinking','closed',350,true);
  assert.ok(face.slant>0 && face.calm>0 && face.press>0);
  const neutral=track.sample({},'ordinary','closed',800,true);
  assert.equal(neutral.slant+neutral.calm+neutral.press,0);
});
test('focus sustains frames 72..167 then exits once, reverses from early pauses',()=>{
  const track=new FocusTrack();
  const play=(t,active=true)=>track.step(t,active);
  assert.equal(play(0).index,1);
  assert.equal(play(3000).clip,'focus_work');
  assert.equal(play(7000).index,1);
  assert.equal(play(607000,false).clip,'focus_exit');
  assert.equal(play(607834,false).index,21);
  assert.equal(play(610001,false),null);
  play(620000);
  assert.equal(play(620500,false).index,13);
  assert.equal(play(620750,false).index,7);
  assert.equal(play(621100,false),null);
});
test('finishing mid-stroke returns to the closer authored seam before lowering the prop',()=>{
  for(const [time,direction] of [[4000,-1],[5500,1]]){
    const track=new FocusTrack();
    track.step(0,true);
    const held=track.step(time,true);
    assert.deepEqual(track.step(time,false),held);
    assert.equal(track.step(time+125,false).index,held.index+3*direction);
    assert.equal(track.step(time+(direction<0?1000:1500),false).clip,'focus_exit');
  }
});
