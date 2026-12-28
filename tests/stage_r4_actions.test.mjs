import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import vm from 'node:vm';

const directory = new URL('../src/FgoPet.App/Stage/Web/pet-stage-r4/', import.meta.url);
const load = file => readFileSync(new URL(file, directory), 'utf8');
const runtime = load('chibi-runtime.js');
const stage = load('stage.js');

function fixture() {
  let now = 0;
  const events = new Map();
  const diagnostics = [];
  let refreshed = 0;
  const elements = new Map();
  const makeEl = id => {
    const el = {
      id,
      hidden: true,
      dataset: {},
      style: { setProperty() {}, getPropertyValue: () => '1' },
      classList: { add() {}, remove() {}, contains: () => false },
      setPointerCapture() {},
      addEventListener() {},
      getBoundingClientRect: () => ({ x: 0, y: 0, width: 200, height: 40 })
    };
    elements.set(id, el);
    return el;
  };
  const pet = makeEl('#pet');
  pet.hidden = false;
  const ctx = vm.createContext({
    window: {},
    document: {
      hidden: false,
      querySelector: selector => elements.get(selector) || makeEl(selector),
      createElement: () => ({
        getContext: () => ({ clearRect() {}, drawImage() {}, getImageData: () => ({ data: new Uint8Array(24 * 24 * 4) }) })
      }),
      addEventListener() {}
    },
    addEventListener() {},
    setTimeout() { return 0; },
    clearTimeout() {},
    performance: { now: () => now, clearMeasures() {}, measure() {} },
    AbortController,
    fetch: async () => ({ status: 404 }),
    requestAnimationFrame() {},
    StageHost: {
      motion: { matches: true },
      refreshRegions() { refreshed++; },
      call: async (command, payload) => {
        assert.equal(command, 'character.diagnostic');
        diagnostics.push(payload.id);
      },
      on: (name, handler) => events.set(name, handler),
      ready() {}
    }
  });
  ctx.window = ctx;
  vm.runInContext(load('pet-interaction.js'), ctx);
  vm.runInContext(runtime, ctx);
  vm.runInContext(stage, ctx);
  const segment = (start_frame, end_frame, playback) => ({ start_frame, end_frame, playback });
  const makeClip = (count, segments) => ({
    frames: Array.from({ length: count }, (_, i) => ({ index: i + 1 })),
    segments
  });
  ctx.bundle = {
    clips: {
      sit: makeClip(79, { loop: segment(17, 62, 'loop') }),
      nod: makeClip(3, { once: segment(1, 3, 'once') }),
      greeting: makeClip(3, { loop: segment(1, 3, 'loop') }),
      thinking: makeClip(2, { loop: segment(1, 2, 'loop') }),
      'drag-land': makeClip(31, { hold: segment(13, 14, 'held'), land: segment(15, 31, 'once') })
    },
    images: { clips: {
      sit: { 1: {}, 40: {}, 79: {} },
      nod: { 1: {}, 2: {}, 3: {} },
      greeting: { 1: {}, 2: {}, 3: {} },
      thinking: { 1: {}, 2: {} },
      'drag-land': { 1: {}, 16: {}, 31: {} }
    } }
  };
  vm.runInContext(`
    let rendered;
    model = bundle;
    player = new ChibiCanvasPlayer({ getContext() {} }, model);
    player.render = function ({ clip, segment, frameIndex }) {
      const frame = this.resolveBodyFrame(clip, frameIndex, segment);
      if (!frame) throw Error('missing fixture frame');
      rendered = clip + ':' + frame.frame.index;
    };
  `, ctx);

  return {
    send(action, time, mouth = 'closed') {
      now = time;
      events.get('character.frame')({ action, mouth, emotion: 'neutral', facing: 'right' });
    },
    paint(time) {
      ctx.at = time;
      return vm.runInContext('paint(at, true); rendered', ctx);
    },
    diagnostics,
    events,
    elements,
    ctx,
    getRefreshed: () => refreshed,
    setNow(t) { now = t; }
  };
}

test('a one-shot ends at idle, same-action mouth updates do not rewind, and a new nod replays', () => {
  const f = fixture();
  f.send('nod', 0);
  assert.equal(f.paint(0), 'nod:1');
  f.send('nod', 100, 'mouth_open');
  assert.equal(f.paint(100), 'nod:2');
  assert.equal(f.paint(240), 'nod:3');
  assert.equal(f.paint(250), 'sit:40');
  assert.equal(f.paint(900), 'sit:40');
  f.send('sit', 3000);
  f.send('nod', 3100);
  assert.equal(f.paint(3100), 'nod:1');
});

test('host drag and landing interrupt a loop and the host can return to idle', () => {
  const f = fixture();
  f.send('thinking', 0);
  assert.equal(f.paint(100), 'thinking:2');
  assert.equal(f.paint(200), 'thinking:1');
  f.send('dragged', 200);
  assert.equal(f.paint(200), 'drag-land:16');
  assert.equal(f.paint(600), 'drag-land:16');
  f.send('land', 600);
  assert.equal(f.paint(600), 'drag-land:16');
  f.send('sit', 1400);
  assert.equal(f.paint(1400), 'sit:40');
});

test('a greeting uses its existing clip segment once even when the manifest marks it as a loop', () => {
  const f = fixture();
  f.send('greet_proactive', 0);
  assert.equal(f.paint(0), 'greeting:1');
  assert.equal(f.paint(240), 'greeting:3');
  assert.equal(f.paint(250), 'sit:40');
});

test('missing and unknown actions report once and keep sparse idle in its seated segment', () => {
  const f = fixture();
  f.send('present_prop', 0);
  assert.equal(f.paint(0), 'holding_letter:40');
  f.send('sleep', 100);
  assert.equal(f.paint(100), 'sit:40');
  assert.equal(f.paint(3700), 'sit:40');
  f.send('constructor', 3800);
  assert.equal(f.paint(3800), 'sit:40');
  f.send('constructor', 3900, 'mouth_open');
  assert.equal(f.paint(3900), 'sit:40');
  assert.deepEqual(f.diagnostics, ['STAGE_CHIBI_ACTION_ASSET_MISSING', 'STAGE_CHIBI_UNKNOWN_ACTION']);
});

test('cold-triggered async clip loading resets actionAt so catch starts at hover_loop frame 0', async () => {
  const f = fixture();
  f.ctx.bundle.clips.catch = {
    frames: Array.from({ length: 30 }, (_, i) => ({ index: i + 1 })),
    segments: { hover_loop: { start_frame: 7, end_frame: 26, playback: 'loop' }, drop_catch: { start_frame: 27, end_frame: 30, playback: 'once' } }
  };
  let resolveClip;
  const clipReady = new Promise(r => { resolveClip = r; });
  vm.runInContext(`
    const pendingClips = new Set();
    prepareClip = id => {
      if (model.images.clips[id]) return false;
      clipPending = id;
      if (!pendingClips.has(id)) {
        pendingClips.add(id);
        __onCatchDecode().then(() => {
          model.images.clips[id] = Object.fromEntries(Array.from({ length: 30 }, (_, i) => [i + 1, {}]));
          if (clipPending === id && clips[action]?.[0] === id) {
            clipPending = null;
            actionAt = performance.now();
          }
          paint(performance.now(), true);
        });
      }
      return true;
    };
  `, f.ctx);
  f.ctx.__onCatchDecode = () => clipReady;

  // Trigger catch at t=100; while decoding at t=100..400, must not skip hover_loop into drop_catch
  f.send('catch', 100);
  f.setNow(250);
  f.paint(250);
  assert.equal(vm.runInContext('actionAt', f.ctx), 100);

  // Decode settles at t=1200 (> 850ms later!) — without the fix it would have skipped straight to drop_catch!
  f.setNow(1200);
  resolveClip();
  await new Promise(r => setTimeout(r, 0));
  assert.equal(vm.runInContext('actionAt', f.ctx), 1200);
  assert.equal(vm.runInContext('rendered', f.ctx), 'catch:7');
  assert.equal(f.paint(1200 + 840), 'catch:17');
  assert.equal(f.paint(1200 + 850), 'catch:27');
});

test('character.reminder toggles visible desktop hard reminder and refreshes hit regions', () => {
  const f = fixture();
  const initialRefreshed = f.getRefreshed();
  f.events.get('character.reminder')({ id: 'todo-1', title: '交报告' });
  assert.equal(f.elements.get('#hardReminder').hidden, false);
  assert.equal(f.elements.get('#reminderOpen').textContent, '到点提醒：交报告');
  assert.ok(f.getRefreshed() > initialRefreshed);
  f.events.get('character.reminder')({ id: null, title: null });
  assert.equal(f.elements.get('#hardReminder').hidden, true);
});

test('paladin multi-segment greeting plays entry then loops until greet_ack or greet_exit', () => {
  const f = fixture();
  let lastRender;
  f.ctx.bundle.clips.greeting = {
    face_overlay: { enabled: false, mode: 'baked', eligible_segments: [] },
    frames: Array.from({ length: 44 }, (_, i) => ({ index: i + 1 })),
    segments: {
      entry: { start_frame: 1, end_frame: 6, playback: 'once' },
      loop: { start_frame: 7, end_frame: 14, playback: 'loop' },
      ack: { start_frame: 15, end_frame: 27, playback: 'once' },
      exit: { start_frame: 28, end_frame: 44, playback: 'once' }
    }
  };
  f.ctx.bundle.images.clips.greeting = Object.fromEntries(Array.from({ length: 44 }, (_, i) => [i + 1, {}]));
  vm.runInContext(`
    const origRender = player.render;
    player.render = function (snap, nowMs) {
      lastRender = snap;
      return origRender.call(this, snap, nowMs);
    };
  `, f.ctx);
  const capture = () => vm.runInContext('lastRender', f.ctx);

  f.send('greet_proactive', 0);
  assert.equal(f.paint(0), 'greeting:1');
  assert.equal(capture().segment, 'entry');
  assert.equal(f.paint(500), 'greeting:7');
  assert.equal(capture().segment, 'loop');
  assert.equal(f.paint(500 + 8 * 84), 'greeting:7');

  f.send('greet_ack', 1500);
  assert.equal(f.paint(1500), 'greeting:15');
  assert.equal(capture().segment, 'ack');
  assert.equal(f.paint(1500 + 13 * 84), 'sit:40');

  f.send('greet_proactive', 4000);
  f.send('greet_exit', 4600);
  assert.equal(f.paint(4600), 'greeting:28');
  assert.equal(capture().segment, 'exit');
  assert.equal(f.paint(4600 + 17 * 84), 'sit:40');
});

test('paladin drag-land plays lift, locks facing during directional inertia drag, returns to hold, and suppresses ! on baked react_touch', () => {
  const f = fixture();
  const makeClip = (count, segments, faceEnabled = false) => ({
    face_overlay: { enabled: faceEnabled, mode: faceEnabled ? 'overlay' : 'baked', eligible_segments: [] },
    frames: Array.from({ length: count }, (_, i) => ({ index: i + 1 })),
    segments
  });
  f.ctx.bundle.clips['drag-land'] = makeClip(83, {
    lift: { start_frame: 1, end_frame: 7, playback: 'once' },
    hold: { start_frame: 8, end_frame: 11, playback: 'loop' },
    land: { start_frame: 12, end_frame: 23, playback: 'once' },
    drag_left: { start_frame: 24, end_frame: 38, playback: 'once' },
    drag_right: { start_frame: 39, end_frame: 53, playback: 'once' },
    drag_up: { start_frame: 54, end_frame: 68, playback: 'once' },
    drag_down: { start_frame: 69, end_frame: 83, playback: 'once' }
  });
  f.ctx.bundle.images.clips['drag-land'] = Object.fromEntries(Array.from({ length: 83 }, (_, i) => [i + 1, {}]));
  f.ctx.bundle.clips.react_touch = makeClip(26, { once: { start_frame: 1, end_frame: 26, playback: 'once' } }, false);
  f.ctx.bundle.images.clips.react_touch = Object.fromEntries(Array.from({ length: 26 }, (_, i) => [i + 1, {}]));
  f.ctx.StageHost.call = async () => {};
  vm.runInContext(`
    const origRender = player.render;
    player.render = function (snap, nowMs) {
      lastRender = snap;
      return origRender.call(this, snap, nowMs);
    };
  `, f.ctx);
  const capture = () => vm.runInContext('lastRender', f.ctx);

  f.setNow(0);
  f.elements.get('#pet').onpointerdown({ button: 0, pointerId: 1, screenX: 100, screenY: 100 });
  f.events.get('character.frame')({ action: 'dragged', mouth: 'closed', emotion: 'neutral', facing: 'left' });
  assert.equal(f.paint(0), 'drag-land:1');
  assert.equal(capture().segment, 'lift');
  assert.equal(capture().facing, 'right');

  f.setNow(200);
  f.elements.get('#pet').onpointermove({ screenX: 80, screenY: 100 });
  assert.equal(f.paint(200), 'drag-land:24');
  assert.equal(capture().segment, 'drag_left');
  assert.equal(capture().facing, 'right');

  f.setNow(600);
  // The controller starts a new hold clock when drag inertia ends. Check
  // all four hold frames at 12 fps before releasing the pointer.
  assert.equal(f.paint(600), 'drag-land:8');
  assert.equal(capture().segment, 'hold');
  assert.equal(f.paint(685), 'drag-land:9');
  assert.equal(f.paint(770), 'drag-land:10');
  f.setNow(855);
  assert.equal(f.paint(855), 'drag-land:11');
  assert.equal(capture().segment, 'hold');

  f.elements.get('#pet').onpointerup({ type: 'pointerup', screenX: 80, screenY: 100 });
  f.send('land', 900);
  assert.equal(f.paint(900), 'drag-land:12');
  assert.equal(capture().segment, 'land');

  f.send('react_touch', 2000);
  assert.equal(f.paint(2000), 'react_touch:1');
  assert.equal(capture().faceVariant, 'ordinary_closed');
  assert.equal(capture().effect, null);
});
