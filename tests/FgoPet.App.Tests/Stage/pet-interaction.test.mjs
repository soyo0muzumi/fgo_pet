import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";

const require = createRequire(import.meta.url);
const PetInteraction = require("../../../src/FgoPet.App/Stage/Web/pet-stage-r4/pet-interaction.js");

test("daily gestures wait for free idle, never repeat and start their clock after decoding",()=>{
  const ids=["idle_shift","peek_side","stretch_yawn","idle_tidy"];
  const sched=new PetInteraction.IdleFidgetScheduler({},ids,()=>0,true);
  const clips=Object.fromEntries(ids.map(id=>[id,{output:{fps:24},segments:{once:{start_frame:1,end_frame:96}}}]));
  sched.reset(0);
  assert.equal(sched.tick(19999,true,clips),null);
  assert.equal(sched.tick(20000,true,clips).clipId,"idle_shift");
  sched.ready("idle_shift",23200);
  assert.equal(sched.tick(27199,true,clips).clipId,"idle_shift");
  assert.equal(sched.tick(27200,true,clips),null);
  assert.equal(sched.tick(62199,true,clips),null);
  assert.equal(sched.tick(62200,true,clips).clipId,"peek_side");
  assert.equal(sched.tick(70000,false,clips),null);
  assert.equal(sched.tick(80000,true,clips),null);
  assert.equal(sched.tick(99999,true,clips),null);
  assert.equal(sched.tick(100000,true,clips).clipId,"idle_shift");
});

test("ten minutes of daily idle use all four gestures within their individual cooldowns",()=>{
  const ids=["idle_shift","peek_side","stretch_yawn","idle_tidy"];
  let rolls=0;
  const sched=new PetInteraction.IdleFidgetScheduler({},ids,()=>rolls++ ? .99 : 0,true);
  const gap={idle_shift:60,peek_side:60,idle_tidy:150,stretch_yawn:240};
  sched.reset(0);
  const seen=new Map();let last;
  for(let t=0;t<600000;t+=100){
    const f=sched.tick(t,true);
    if(!f||f===last)continue;
    assert.notEqual(f.clipId,last?.clipId);
    if(last) assert.ok(t-last.untilMs>=35000 && t-last.untilMs<=75100);
    if(seen.has(f.clipId))assert.ok(t-seen.get(f.clipId)>=1000*gap[f.clipId]);
    seen.set(f.clipId,t); last=f;
  }
  assert.equal(seen.size,4);
});

const SAMPLE_FRAME_META = {
  head_anchor: { center_px: [256, 156], roll_deg: 0, eye_span_px: 58 },
  prop_sockets: {
    hand_socket_l: { px: [338, 305], depth_m: 2.95 },
    hand_socket_r: { px: [174, 305], depth_m: 3.10 },
  },
};

const SAMPLE_BBOX = [148, 48, 364, 464];

test("V5 head presses reach the crown above the face anchor without changing generic drag or cheek priority", () => {
  const box = [140, 46, 360, 466];
  const config = PetInteraction.normalizeInteractionConfig(null);
  const pose = {head_anchor:{center_px:[265,177]},alpha_bounds_px:box,face:{pose:{}}};
  const hit = (x,y,mode='tap')=>PetInteraction.resolveHitZone(config,x,y,pose,box,'right',mode);
  assert.equal(hit(250,58).tapZoneId,'head');
  assert.equal(hit(200,86).tapZoneId,'head');
  assert.equal(hit(250,58,'drag').id,'collar');
  assert.equal(PetInteraction.resolveHitZone(config,250,58,{index:16},box,'right','tap',true).id,'head');
  assert.equal(hit(250,130,'drag').id,'head');
  assert.equal(hit(288,201).tapZoneId,'cheek');
  assert.notEqual(hit(260,260).tapZoneId,'head');
});

test("resolveHitZone enforces priority (cheek > hand > head > collar/leg > torso), drag_alias, and facing mirror", () => {
  const cfg = PetInteraction.normalizeInteractionConfig(null);

  // Cheek sub-zone beats head on tap, aliases to head on drag
  const cheekTap = PetInteraction.resolveHitZone(cfg, 256, 182, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "tap");
  assert.equal(cheekTap.id, "cheek");
  assert.equal(cheekTap.tapZoneId, "cheek");

  const cheekDrag = PetInteraction.resolveHitZone(cfg, 256, 182, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(cheekDrag.id, "head");
  assert.equal(cheekDrag.tapZoneId, "cheek");

  // Crown hits head directly
  const headDrag = PetInteraction.resolveHitZone(cfg, 256, 100, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(headDrag.id, "head");

  // Sided hand detection on right-facing vs left-facing
  const rightHand = PetInteraction.resolveHitZone(cfg, 174, 305, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(rightHand.id, "hand");
  assert.equal(rightHand.side, "right");

  const leftHandWhenFacingLeft = PetInteraction.resolveHitZone(cfg, 512 - 338, 305, SAMPLE_FRAME_META, SAMPLE_BBOX, "left", "drag");
  assert.equal(leftHandWhenFacingLeft.id, "hand");
  assert.equal(leftHandWhenFacingLeft.side, "left");

  // Collar, torso, leg norm boxes
  const collar = PetInteraction.resolveHitZone(cfg, 256, 240, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(collar.id, "collar");

  const torso = PetInteraction.resolveHitZone(cfg, 256, 330, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(torso.id, "torso");

  const leg = PetInteraction.resolveHitZone(cfg, 256, 420, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(leg.id, "leg");

  // Out-of-bounds falls back to default_drag_zone ('collar')
  const fallback = PetInteraction.resolveHitZone(cfg, 10, 10, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  assert.equal(fallback.id, "collar");
});

test("DragMotionController supports velocity hysteresis, hold_long, hand mirror_opposite_side, dizzy, spring decay, and reduceMotion", () => {
  const cfg = PetInteraction.normalizeInteractionConfig(null);
  const available = new Set(["sit", "drag-land", "drag_hand", "drag_head"]);
  const clipsMeta = {
    "drag-land": {
      segments: {
        lift: { start_frame: 1, end_frame: 6, playback: "once" },
        hold: { start_frame: 7, end_frame: 10, playback: "loop" },
        drag_left: { start_frame: 24, end_frame: 38, playback: "once" },
        drag_right: { start_frame: 39, end_frame: 53, playback: "once" },
        land: { start_frame: 12, end_frame: 23, playback: "once" },
      },
    },
    drag_hand: {
      segments: {
        lift: { start_frame: 1, end_frame: 5, playback: "once" },
        hold: { start_frame: 6, end_frame: 17, playback: "loop" },
        hold_long: { start_frame: 18, end_frame: 29, playback: "loop" },
        land: { start_frame: 30, end_frame: 39, playback: "once" },
      },
    },
  };

  const ctrl = new PetInteraction.DragMotionController();

  // Left-hand grab mirrors right-authored drag_hand
  const leftHandHit = PetInteraction.resolveHitZone(cfg, 338, 305, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  ctrl.start(1000, 100, 100, leftHandHit, available, clipsMeta);
  assert.equal(ctrl.clipId, "drag_hand");
  assert.equal(ctrl.mirrorX, true);

  // Slow drag stays in hold (after lift) with spring tilt, no directional cut
  ctrl.move(1600, 102, 100);
  let snap = ctrl.step(1600, false);
  assert.equal(snap.segment, "hold");
  assert.ok(snap.transform);

  // Long hold switches to hold_long after 3000ms
  snap = ctrl.step(4700, false);
  assert.equal(snap.segment, "hold_long");

  // reduceMotion disables transform
  const reduced = ctrl.step(4720, true);
  assert.equal(reduced.transform, null);
  ctrl.release(4750);

  // Collar drag falling back to drag-land uses hysteresis for drag_left / drag_right and decays on release
  const collarHit = PetInteraction.resolveHitZone(cfg, 256, 240, SAMPLE_FRAME_META, SAMPLE_BBOX, "right", "drag");
  ctrl.start(5000, 200, 200, collarHit, available, clipsMeta);
  assert.equal(ctrl.clipId, "drag-land");
  assert.equal(ctrl.mirrorX, false);

  // Fast leftward move triggers drag_left and non-zero negative tiltDeg
  ctrl.move(5600, 140, 200);
  ctrl.move(5630, 80, 200);
  snap = ctrl.step(5640, false);
  assert.equal(snap.segment, "drag_left");
  assert.ok(snap.transform.tiltDeg < -0.5);

  // Rapid shake triggers dizzy
  ctrl.move(5750, 200, 200);
  ctrl.move(5850, 80, 200);
  ctrl.move(5950, 200, 200);
  ctrl.move(6050, 80, 200);
  ctrl.move(6150, 200, 200);
  assert.equal(ctrl.dizzy, true);

  // Release settles spring smoothly back to 0
  ctrl.release(6200);
  for (let t = 6220; t <= 7600; t += 20) {
    snap = ctrl.step(t, false);
  }
  assert.equal(snap.settling, false);
  assert.ok(Math.abs(snap.transform.tiltDeg) < 0.2);
});

test("IdleFidgetScheduler filters to available clips, respects min_gap_sec, avoids consecutive repeats, and resets", () => {
  const cfg = PetInteraction.normalizeInteractionConfig(null);
  const available = new Set(["sit", "peek_side", "idle_tidy"]);
  const sched = new PetInteraction.IdleFidgetScheduler(cfg, available, () => 0.1);
  assert.equal(sched.fidgets.length, 2);

  sched.reset(0);
  assert.equal(sched.tick(5000, true), null);

  const first = sched.tick(13000, true);
  assert.ok(first);
  const firstClip = first.clipId;
  assert.ok(available.has(firstClip));

  // Complete first fidget
  assert.equal(sched.tick(16000, true), null);

  // Next eligible window picks the other clip (avoids immediate repeat)
  const second = sched.tick(35000, true);
  assert.ok(second);
  assert.notEqual(second.clipId, firstClip);

  sched.reset(40000);
  assert.equal(sched.active, null);
});
