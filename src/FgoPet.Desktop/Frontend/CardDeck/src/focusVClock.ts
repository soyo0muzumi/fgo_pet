export const focusVWheelCounts = [10, 10, 12, 10] as const;
export const focusVDigitRadices = [10, 10, 6, 10] as const;
const divisors = [600, 60, 10, 1] as const;
export const focusVTickLead = 78;
const borrowInterval = 28;
const rollMs = 127 * 2.25;
export const focusVTickMs = 458;
export const focusVResetMs = 580;

export type FocusVChange = "tick" | "reset" | "edit" | "snap";

export interface FocusVReading {
  seconds: number;
  active: boolean;
  running: boolean;
  ready: boolean;
  completed?: boolean;
  phase: string | undefined;
}

export function focusVSlots(seconds: number): number[] | null {
  if (seconds >= 6000) return null;
  return divisors.map((divisor, index) => Math.floor(Math.max(0, seconds) / divisor) % focusVWheelCounts[index]);
}

export function focusVChange(before: FocusVReading, after: FocusVReading): FocusVChange {
  if ((before.active || before.completed) && !after.active && after.ready) return "reset";
  if (before.phase === after.phase && (before.running || after.running) && before.seconds - after.seconds === 1) return "tick";
  if (!before.active && !after.active && before.ready && after.ready) return "edit";
  return "snap";
}

export function focusVSmooth(value: number) {
  const k = Math.max(0, Math.min(1, value));
  return k * k * (3 - 2 * k);
}

function modulo(value: number, modulus: number) {
  return ((value % modulus) + modulus) % modulus;
}

export function focusVTransition(from: number[], target: number[], kind: FocusVChange) {
  const to = kind === "snap" ? target : target.map((slot, index) => {
    // Both six-digit runs on the seconds tens drum can reach the same displayed digit.
    const period = focusVDigitRadices[index];
    return from[index] + modulo(slot - from[index] + period / 2, period) - period / 2;
  });
  const duration = kind === "reset" ? focusVResetMs : kind === "tick" ? focusVTickMs : kind === "edit" ? rollMs : 0;
  return { from, to, kind, duration };
}

type Transition = ReturnType<typeof focusVTransition>;

function camRise(index: number, angle: number) {
  if (index === 2) return .45 * (1 - Math.cos(2 * angle));
  return .45 * (1 - Math.cos(angle)) - .075 * (1 - Math.cos(2 * angle));
}

function camPosition(index: number, from: number, to: number, lift: number) {
  if (from === to || lift === 0) return from;
  if (lift >= 1.05) return to;
  const pitch = 2 * Math.PI / focusVWheelCounts[index];
  const distance = Math.abs(to - from);
  const clearance = 1.05 - lift;
  if (camRise(index, distance * pitch) <= clearance) return from;
  let low = 0;
  let high = distance;
  for (let i = 0; i < 14; i++) {
    const mid = (low + high) / 2;
    if (camRise(index, mid * pitch) < clearance) low = mid;
    else high = mid;
  }
  return to + Math.sign(from - to) * (low + high) / 2;
}

export function sampleFocusVDrums(plan: Transition, ms: number) {
  const lift = 1.05 * focusVSmooth((ms - 150) / 260);
  return plan.from.map((from, index) => {
    const to = plan.to[index];
    if (plan.kind === "snap" || ms >= plan.duration) return to;
    if (plan.kind === "reset") return camPosition(index, from, to, lift);
    if (plan.kind === "edit") return from + (to - from) * focusVSmooth(ms / rollMs);

    const stepAge = (ms - focusVTickLead - borrowInterval * (3 - index)) / 2.25;
    const pulse = stepAge < 90
      ? 1.045 * focusVSmooth(stepAge / 90)
      : 1 + .045 * (1 - focusVSmooth((stepAge - 90) / 37));
    return from + (to - from) * pulse;
  });
}

export function sampleFocusVReset(ms: number) {
  const press = focusVSmooth(ms / 150);
  const lift = focusVSmooth((ms - 150) / 260);
  const reengage = focusVSmooth((ms - 410) / 90);
  const release = focusVSmooth((ms - 500) / 80);
  return {
    key: (12 * press + 4 * lift) * (1 - release),
    carrier: 10 * press * (1 - reengage),
    comb: 7 * lift * release - 7 * lift,
    lock: 7 * (1 - release),
  };
}
