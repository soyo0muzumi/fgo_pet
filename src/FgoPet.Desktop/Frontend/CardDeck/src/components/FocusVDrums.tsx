import { useLayoutEffect, useRef } from "react";
import type { MotionValue } from "motion/react";
import assets from "../focusVAssets.json";
import {
  focusVChange, focusVDigitRadices, focusVSlots, focusVSmooth, focusVTickLead,
  focusVTransition, focusVWheelCounts, sampleFocusVDrums, type FocusVReading,
} from "../focusVClock";

const crop = { x: 104, y: 125, width: 490, height: 60 };
const magnification = 2;
const glyphStrips = 8;
const minPhaseChange = 1 / 512;
const ink = "#71323e";
const rimInk = "#b48788";
const radius = assets.drumRadius;
const dialDepth = assets.layers.find(({ id }) => id === "bezel")!.zIndex - 1;
const printed = new Map<string, HTMLCanvasElement>();

function digitInk(digit: number, height: number) {
  const key = digit + "/" + height;
  const cached = printed.get(key);
  if (cached) return cached;
  const texture = document.createElement("canvas");
  const ctx = texture.getContext("2d")!;
  const font = 'Georgia, Cambria, serif';
  ctx.font = "100px " + font;
  const measure = ctx.measureText(String(digit));
  const inkHeight = measure.actualBoundingBoxAscent + measure.actualBoundingBoxDescent;
  const scale = height * magnification / inkHeight;
  texture.width = Math.ceil((measure.actualBoundingBoxLeft + measure.actualBoundingBoxRight) * scale) + 2;
  texture.height = Math.ceil(height * magnification) + 2;
  ctx.font = (100 * scale) + "px " + font;
  ctx.fillStyle = ink;
  ctx.fillText(String(digit), 1 + measure.actualBoundingBoxLeft * scale, 1 + measure.actualBoundingBoxAscent * scale);
  printed.set(key, texture);
  return texture;
}

function createDialPainter(canvas: HTMLCanvasElement) {
  const context = canvas.getContext("2d");
  if (!context) return null;
  const ctx = context;
  ctx.setTransform(magnification, 0, 0, magnification, -crop.x * magnification, -crop.y * magnification);
  const windows = assets.windows.map((slot) => {
    const { y, height } = slot;
    const shade = ctx.createLinearGradient(0, y - height / 2, 0, y + height / 2);
    shade.addColorStop(0, "#ebd1c5");
    shade.addColorStop(0.47, "#fae8d9");
    shade.addColorStop(0.55, "#fae8d9");
    shade.addColorStop(1, "#ebd1c5");
    return { ...slot, shade };
  });
  const painted: Array<number | null | undefined> = [];

  function paintWindow(index: number, center: number | null) {
    const { x, y, width, height, glyphHeight, shade } = windows[index];
    const top = y - height / 2;
    const bottom = y + height / 2;
    const leftEdge = x - width / 2 - 1;
    ctx.clearRect(leftEdge, top - 1, width + 2, height + 2);
    ctx.save();
    ctx.beginPath();
    ctx.rect(leftEdge, top - 1, width + 2, height + 2);
    ctx.clip();
    ctx.fillStyle = shade;
    ctx.fillRect(leftEdge, top - 1, width + 2, height + 2);

    if (center === null) {
      ctx.fillStyle = ink;
      ctx.fillRect(x - 10, y - 1.2, 20, 2.4);
      ctx.restore();
      return;
    }

    const pitch = 2 * Math.PI / focusVWheelCounts[index];
    const radix = focusVDigitRadices[index];
    const rim = x + width / 2 - 10.3;
    for (let slot = Math.floor(center) - 1; slot <= Math.ceil(center) + 1; slot++) {
      const angle = (slot - center) * pitch;
      const markAngle = angle + pitch * .5;
      if (Math.abs(markAngle) < .5) {
        ctx.fillStyle = rimInk;
        const markY = y - radius * Math.sin(markAngle);
        ctx.fillRect(rim, markY - .6, 6, 1.2 * Math.cos(markAngle));
      }
      if (Math.abs(angle) > .75) continue;
      const image = digitInk(((slot % radix) + radix) % radix, glyphHeight);
      const span = image.height / magnification;
      const left = x - image.width / magnification / 2;
      // Each strip uses the exact cylindrical projection at both edges.
      const stride = Math.ceil(image.height / glyphStrips);
      for (let row = 0; row < image.height; row += stride) {
        const rows = Math.min(stride, image.height - row);
        const a = angle + (span / 2 - row / magnification) / radius;
        const b = a - rows / magnification / radius;
        const line = y - radius * Math.sin(a);
        const next = y - radius * Math.sin(b);
        if (line > bottom + 1 || next < top - 1) continue;
        ctx.drawImage(image, 0, row, image.width, rows,
          left, line, image.width / magnification, next - line + .22);
      }
    }
    ctx.restore();
  }

  return (positions: number[] | null, settled = false) => {
    for (let i = 0; i < windows.length; i++) {
      const phase = positions?.[i] ?? null;
      const previous = painted[i];
      if (previous === phase ||
          (!settled && phase !== null && previous != null && Math.abs(previous - phase) < minPhaseChange)) continue;
      paintWindow(i, phase);
      painted[i] = phase;
    }
  };
}

export interface FocusVClocks {
  tick: MotionValue<number>;
  reset: MotionValue<number>;
  drive: MotionValue<number>;
  barrel: MotionValue<number>;
}

export function FocusVDrums({ reading, reduce, elapsed, clocks }: {
  reading: FocusVReading;
  reduce: boolean;
  elapsed: number;
  clocks: FocusVClocks;
}) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const paint = useRef<ReturnType<typeof createDialPainter>>(null);
  const previous = useRef<FocusVReading | null>(null);
  const positions = useRef<number[] | null>(null);
  const pending = useRef(0);
  const reducedBefore = useRef(reduce);
  const { seconds, active, running, ready, completed, phase } = reading;
  const { tick, reset, drive, barrel } = clocks;

  useLayoutEffect(() => () => cancelAnimationFrame(pending.current), []);
  useLayoutEffect(() => {
    const current = { seconds, active, running, ready, completed, phase };
    const old = previous.current;
    previous.current = current;
    const kind = old ? focusVChange(old, current) : "snap";
    const sameReading = old?.seconds === seconds && old?.phase === phase && kind !== "reset";
    const samePreference = reducedBefore.current === reduce;
    reducedBefore.current = reduce;
    if (!canvas.current || (sameReading && samePreference)) return;
    paint.current ??= createDialPainter(canvas.current);
    cancelAnimationFrame(pending.current);
    tick.set(-1);
    reset.set(-1);
    const target = focusVSlots(seconds);
    const from = positions.current;
    if (!target || !from || reduce || kind === "snap") {
      positions.current = target;
      paint.current?.(target, true);
      if (!old || (active && kind === "snap")) {
        drive.set(elapsed);
        barrel.set(elapsed);
      } else if (kind === "reset") {
        barrel.set(0);
      }
      return;
    }

    const plan = focusVTransition(from, target, kind);
    const driveStart = drive.get();
    const barrelStart = barrel.get();
    const start = performance.now();
    const frame = (now: number) => {
      const ms = Math.min(now - start, plan.duration);
      positions.current = sampleFocusVDrums(plan, ms);
      paint.current?.(positions.current, ms >= plan.duration);
      if (kind === "tick") {
        tick.set(ms);
        const step = focusVSmooth((ms - focusVTickLead) / (248 - focusVTickLead));
        drive.set(Math.round(driveStart) + step);
        barrel.set(Math.round(barrelStart) + step);
      } else if (kind === "reset") {
        reset.set(ms);
        barrel.set(barrelStart * (1 - focusVSmooth((ms - 150) / 260)));
      }
      if (ms < plan.duration) pending.current = requestAnimationFrame(frame);
      else {
        tick.set(-1);
        reset.set(-1);
      }
    };
    pending.current = requestAnimationFrame(frame);
  }, [active, barrel, completed, drive, elapsed, phase, ready, reduce, reset, running, seconds, tick]);

  return <canvas ref={canvas} className="focus-v-drums" aria-hidden="true"
    width={crop.width * magnification} height={crop.height * magnification}
    style={{
      zIndex: dialDepth, left: 100 * crop.x / assets.width + "%", top: 100 * crop.y / assets.height + "%",
      width: 100 * crop.width / assets.width + "%", height: 100 * crop.height / assets.height + "%",
    }}
  />;
}
