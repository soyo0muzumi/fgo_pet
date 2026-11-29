export const focusMinuteBounds = { min: 5, max: 99 } as const;
export const focusWheelRadices = [10, 10, 6, 10] as const;

export function focusIvReading(remainingSeconds: number) {
  const seconds = Math.max(0, Math.floor(remainingSeconds));
  const clock = `${String(Math.floor(seconds / 60)).padStart(2, "0")}:${String(seconds % 60).padStart(2, "0")}`;
  return {
    clock,
    seconds,
    digits: seconds < 6_000 ? clock.replace(":", "") : null,
  };
}

export function stepFocusMinutes(minutes: number, step: number): number {
  return Math.min(focusMinuteBounds.max, Math.max(focusMinuteBounds.min, minutes + step));
}
