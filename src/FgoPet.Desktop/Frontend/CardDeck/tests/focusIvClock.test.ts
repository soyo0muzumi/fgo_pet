import assert from "node:assert/strict";
import { test } from "node:test";
import { focusIvReading, focusWheelRadices, stepFocusMinutes } from "../src/focusIvClock.ts";

test("the minute borrow updates the independent wheels and wraps the seconds tens wheel to five", () => {
  assert.equal(focusIvReading(1_500).digits, "2500");
  assert.equal(focusIvReading(1_499).digits, "2459");
  assert.equal(focusWheelRadices[2], 6);
});

test("legacy time is retained even when it does not fit on the dial", () => {
  assert.equal(focusIvReading(5_999).digits, "9959");
  assert.deepEqual(focusIvReading(6_000), { clock: "100:00", seconds: 6_000, digits: null });
  assert.equal(focusIvReading(-1).digits, "0000");
});

test("wheel adjustments stop at the host preset bounds", () => {
  assert.equal(stepFocusMinutes(97, 10), 99);
  assert.equal(stepFocusMinutes(99, 1), 99);
  assert.equal(stepFocusMinutes(8, -10), 5);
});
