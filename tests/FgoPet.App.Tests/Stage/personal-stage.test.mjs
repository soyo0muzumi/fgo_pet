import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import test from 'node:test';
import vm from 'node:vm';
import { join } from 'node:path';

const root = process.argv[2] || 'artifacts/releases/Personal-P032/MashDesktop/Stage/Web/pet-stage-r4';
function setup() {
  let now = 0;
  const events = new Map(), nodes = new Map(), rendered = [], calls = [];
  const element = id => {
    if (!nodes.has(id)) nodes.set(id, {
      hidden: true, dataset: {}, style: {}, classList: { contains: () => true, toggle() {}, remove() {} },
      setPointerCapture() {}, addEventListener() {},
      getBoundingClientRect: () => ({ left: 0, top: 0, width: 512, height: 512 })
    });
    return nodes.get(id);
  };
  const context = vm.createContext({
    document: { querySelector: element }, performance: { now: () => now }, rendered,
    addEventListener() {}, clearTimeout() {}, setTimeout() {}, requestAnimationFrame() {},
    fetch: async () => ({ status: 404 }), AbortController, console,
    StageHost: { call: async name => calls.push(name), on: (name, fn) => events.set(name, fn),
      ready() {}, motion: { matches: false } }
  });
  const run = text => vm.runInContext(text, context);
  run(readFileSync(join(root, 'stage.js'), 'utf8'));
  run(`
    const loop = {start_frame:1, end_frame:12, playback:"loop"};
    const body = { segments: {loop} };
    const touch = { segments: {cheek:loop, pat_entry:loop, pat_loop:loop, pat_exit:loop, pat_happy:loop} };
    model = { clips:{sit:body,write:body,thinking:body,react_touch:touch},
              images:{clips:{sit:{},write:{},thinking:{},react_touch:{}}} };
    player = { canvas:{}, render: snapshot => rendered.push(snapshot) };
  `);
  const frame = action => events.get('character.frame')({action, facing:'right', mouth:'closed', emotion:'neutral'});
  const advance = time => { now = time; run('paint(performance.now(), true)'); return rendered.at(-1); };
  const pet = element('#pet');
  const down = y => pet.onpointerdown({button:0, pointerId:1, clientX:230, clientY:y, screenX:230, screenY:y});
  return { frame, advance, pet, down, run, events, calls };
}

test('a pat during a legacy reading request returns to the standing idle', () => {
  const { frame, advance, pet, down } = setup();
  frame('reading');
  assert.equal(advance(30).clip, 'sit');
  down(150);
  pet.onpointermove({screenX:254, screenY:150});
  assert.equal(advance(120).clip, 'react_touch');
  pet.onpointerup({type:'pointerup'});
  assert.equal(advance(650).segment, 'pat_happy');
  assert.equal(advance(3100).clip, 'sit');
});

test('cheek takes priority but restores the latest valid activity', () => {
  const { frame, advance, pet, down } = setup();
  frame('reading');
  down(240);
  pet.onpointerup({type:'pointerup'});
  pet.onclick({detail:1,clientX:230,clientY:240});
  assert.equal(advance(30).segment, 'cheek');
  frame('thinking');
  assert.equal(advance(60).segment, 'cheek');
  assert.equal(advance(3000).clip, 'sit');
  assert.equal(advance(3100).effect, '…');
});

test('pending invitation can be opened without turning a normal tap into a request', () => {
  const { frame, pet, calls } = setup();
  frame('sit');
  pet.onclick({detail:0});
  frame('pending_cue');
  pet.onclick({detail:0});
  assert.equal(calls.filter(name => name === 'proactive.click').length, 1);
});

test('privacy hide cancels the pending smile and pauses rendering', () => {
  const { frame, advance, pet, down, run, events } = setup();
  frame('reading');
  down(150);
  pet.onpointermove({screenX:254, screenY:150});
  advance(150);
  pet.onpointerup({type:'pointerup'});
  events.get('character.suspend')({suspended:true});
  assert.equal(run('headPatHappyAt'), null);
  assert.equal(run('paint(151,true)'), false);
});

test('no seated frame is requested even with the 1.0.11 rise sequence installed', () => {
  const {frame,advance,run} = setup();
  run(`
    model.clips.write = {segments:{loop,rise:{start_frame:13,end_frame:57,playback:'once'}}};
    model.images.clips.write = {1:{},13:{},57:{}};
    model.clips.sleep = body;
    model.images.clips.sleep = {1:{}};
    const requests=[];
    prepareClip=id=>{requests.push(id);return false};
  `);
  for (const activity of ['idle','sit','reading','write_journal','thinking','sleep']) {
    frame(activity);
    assert.equal(advance(300).clip, 'sit', activity);
    assert.equal(advance(10000).clip, 'sit', activity);
  }
  assert.equal(run("requests.every(id=>id==='sit')"),true);
  assert.equal(run("rendered.every(s=>s.clip==='sit' && !s.seat && !s.seatedTouch && !s.reading)"),true);
});

test('all standing grips lift immediately and land without reversing into a book', () => {
  for (const [kind,x,y] of [['collar',255,343],['wrist',214,389],['ankle',0,0]]) {
    const {frame,advance,pet,run} = setup();
    run(`
      model.clips['drag-land'] = {frames:Array(dragGeometry.length),
        segments:{loop,lift:{start_frame:1,end_frame:7},wrist_lift:{start_frame:121,end_frame:127}}};
      model.clips['ankle-drag'] = {frames:Array(ankleGeometry.frames.length),
        segments:{loop,lift:{start_frame:1,end_frame:20},land:{start_frame:22,end_frame:40}}};
      model.images.clips['drag-land']={1:{}};
      model.images.clips['ankle-drag']={1:{}};
    `);
    frame('sit');
    const [cx,cy]=kind==='ankle' ? run("dragProfile('ankle').base") : [x,y];
    pet.onpointerdown({button:0,clientX:cx,clientY:cy,screenX:cx,screenY:cy});
    assert.equal(run('gesture.kind'),kind);
    pet.onpointermove({screenX:cx,screenY:cy-20});
    frame('dragged');
    assert.ok(run('liftProgress(gesture)')>0);
    assert.equal(advance(100).clip, kind==='ankle' ? 'ankle-drag' : 'drag-land');
    pet.onpointermove({screenX:cx,screenY:cy-600});
    assert.equal(run('gesture.suspended'),true);
    pet.onpointerup({type:'pointerup'});
    frame('land');
    advance(260);
    frame('sit');
    assert.equal(advance(300).clip,'sit');
    assert.equal(advance(1400).clip,'sit');
    assert.equal(run('rendered.some(s=>s.seat || s.reading)'),false);
  }
});
