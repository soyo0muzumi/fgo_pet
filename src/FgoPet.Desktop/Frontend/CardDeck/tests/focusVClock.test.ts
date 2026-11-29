import { test } from "node:test";
import assert from "node:assert/strict";
import {
  focusVChange, focusVSlots, focusVTransition, sampleFocusVDrums, sampleFocusVReset,
} from "../src/focusVClock.ts";

const reading = (seconds: number, active = true, running = active, ready = !active, phase = "focus") =>
  ({ seconds, active, running, ready, phase });

test("Focus-V retains the 99-minute range and both physical zero slots on seconds tens", () => {
  assert.deepEqual(focusVSlots(5_999), [9, 9, 11, 9]);
  assert.equal(focusVSlots(6_000), null);
  assert.deepEqual(focusVSlots(1500), [2, 5, 6, 0]);
  assert.deepEqual(focusVSlots(1440), [2, 4, 0, 0]);
});

test("25:00 borrow progresses from the right across the drums and settles in 286 ms", () => {
  const plan = focusVTransition([2, 5, 6, 0], [2, 4, 5, 9], "tick");
  assert.deepEqual(sampleFocusVDrums(plan, 78), [2, 5, 6, 0]);
  const beforeCarry = sampleFocusVDrums(plan, 105);
  assert.ok(beforeCarry[3] < 0);
  assert.deepEqual(beforeCarry.slice(0, 3), [2, 5, 6]);
  const carry = sampleFocusVDrums(plan, 128);
  assert.ok(carry[2] < 6);
  assert.equal(carry[1], 5);
  assert.ok(sampleFocusVDrums(plan, 198)[1] < 5);
  assert.deepEqual(sampleFocusVDrums(plan, 421), [2, 4, 5, -1]);
  assert.deepEqual(focusVTransition([6, 0, 0, 0], [5, 9, 11, 9], "tick").to, [5, -1, -1, -1]);
});

test("Confirmed reset rotates toward the preset and keeps the comb in place until S2 seats", () => {
  const plan = focusVTransition([2, 4, 1, 7], [2, 5, 6, 0], "reset");
  assert.deepEqual(plan.to, [2, 5, 0, 10]);
  assert.deepEqual(sampleFocusVDrums(plan, 150), plan.from);
  assert.deepEqual(sampleFocusVDrums(plan, 410), plan.to);
  assert.equal(sampleFocusVReset(150).carrier, 10);
  assert.equal(sampleFocusVReset(490).comb, -7);
  assert.equal(sampleFocusVReset(500).carrier, 0);
  assert.ok(sampleFocusVReset(540).comb > -7);
  assert.equal(sampleFocusVReset(580).comb, 0);
});

test("Host phase or missed seconds snap, and only an idle host acknowledgement plays reset", () => {
  assert.equal(focusVChange(reading(1499), reading(1498)), "tick");
  assert.equal(focusVChange(reading(1499), reading(1496)), "snap");
  assert.equal(focusVChange(reading(1), reading(300, true, true, false, "break")), "snap");
  assert.equal(focusVChange(reading(1), reading(0, false, false, false)), "tick");
  assert.equal(focusVChange(reading(1457, true, false), reading(1500, false)), "reset");
  assert.equal(focusVChange({ ...reading(0, false, false, false), completed: true }, reading(1500, false)), "reset");
  assert.equal(focusVChange(reading(1500, false), reading(600, false)), "edit");
});
