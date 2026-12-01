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
  const pet = { dataset: {}, classList: { remove() {} } };
  const ctx = vm.createContext({
    window: {},
    document: { querySelector: () => pet },
    performance: { now: () => now },
    AbortController,
    fetch: async () => ({ status: 404 }),
    requestAnimationFrame() {},
    StageHost: {
      call: async (command, payload) => {
        assert.equal(command, 'character.diagnostic');
        diagnostics.push(payload.id);
      },
      on: (name, handler) => events.set(name, handler),
      ready() {}
    }
  });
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
    diagnostics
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
  assert.equal(f.paint(0), 'sit:40');
  assert.equal(f.paint(3700), 'sit:40');
  f.send('constructor', 3800);
  assert.equal(f.paint(3800), 'sit:40');
  f.send('constructor', 3900, 'mouth_open');
  assert.equal(f.paint(3900), 'sit:40');
  assert.deepEqual(f.diagnostics, ['STAGE_CHIBI_ACTION_ASSET_MISSING', 'STAGE_CHIBI_UNKNOWN_ACTION']);
});
