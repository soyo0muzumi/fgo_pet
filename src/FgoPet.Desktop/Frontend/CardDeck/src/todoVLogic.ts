import type { CardTodoEntry } from "./types.ts";

export type TodoVFilter = "all" | "ddl" | "today" | "done";

export interface TodoVPose {
  progress: number;
  filter: TodoVFilter;
  slipCount: number;
  pencilHop: number;
}

export interface TodoVLayerTransform {
  x: number;
  y: number;
  rotate: number;
  opacity: number;
}

export const TODO_V_TRAVEL = 176;
export const UPWARD_DETACH_THRESHOLD_PX = 75;

function clamp(value: number, min: number, max: number): number {
  return Math.max(min, Math.min(max, value));
}

function tabSlide(progress: number, threshold: number, txOffset: number): number {
  const u = clamp((progress - threshold) / (1 - threshold), 0, 1);
  return -28 * (1 - u) + txOffset;
}

export function shouldDetachUpward(dx: number, dy: number): boolean {
  return -dy > UPWARD_DETACH_THRESHOLD_PX && Math.abs(dy) > Math.abs(dx);
}

export function computeTodoVLayerPose(
  layerId: string,
  pose: TodoVPose,
): TodoVLayerTransform {
  const p = clamp(pose.progress, 0, 1);
  const yOff = p * TODO_V_TRAVEL;
  const clipLift = p * 38;
  const jawTilt = -p * 2.5;
  const tuckOffset = (1 - Math.min(1, p * 1.25)) * 54;
  const hop = clamp(pose.pencilHop, 0, 1);

  switch (layerId) {
    case "backboard-bottom":
    case "paper-stack-bottom":
    case "pocket-interior":
    case "linen-pocket-front":
    case "pen-loop-back":
    case "pen-loop-front":
      return { x: 0, y: yOff, rotate: 0, opacity: 1 };

    case "clip-ring":
      return { x: 0, y: -clipLift * 0.56, rotate: -p * 5, opacity: 1 };

    case "clip-back-springs":
      return { x: 0, y: -clipLift * 0.1, rotate: 0, opacity: 1 };

    case "clip-arch-front":
      return { x: 0, y: -clipLift * 0.88, rotate: 0, opacity: 1 };

    case "clip-jaw-grooved":
      return { x: 0, y: -clipLift, rotate: jawTilt, opacity: 1 };

    case "clip-cast-shadow":
      return {
        x: 0,
        y: -clipLift * 0.25,
        rotate: 0,
        opacity: Number((0.24 - 0.16 * p).toFixed(3)),
      };

    case "paper-perforation":
      return {
        x: 0,
        y: 0,
        rotate: 0,
        opacity: Number((0.25 + 0.75 * p).toFixed(3)),
      };

    case "tab-ribbon":
      return {
        x: -48 * Math.min(1, p * 1.8),
        y: 0,
        rotate: 0,
        opacity: Number((1 - Math.min(1, p * 1.4)).toFixed(3)),
      };

    case "tab-ddl":
      return {
        x: pose.filter === "ddl" ? 12 : 0,
        y: 0,
        rotate: 0,
        opacity: 1,
      };

    case "tab-amber":
      return {
        x: tabSlide(p, 0.28, pose.filter === "today" ? 12 : 0),
        y: 0,
        rotate: 0,
        opacity: 1,
      };

    case "tab-sage":
      return {
        x: tabSlide(p, 0.42, pose.filter === "done" ? 12 : 0),
        y: 0,
        rotate: 0,
        opacity: 1,
      };

    case "torn-slip-1":
      return {
        x: 0,
        y: yOff + tuckOffset,
        rotate: 0,
        opacity: pose.slipCount >= 1 ? 1 : 0,
      };

    case "torn-slip-2":
      return {
        x: 0,
        y: yOff + tuckOffset,
        rotate: 0,
        opacity: pose.slipCount >= 2 ? 1 : 0,
      };

    case "torn-slip-3":
      return {
        x: 0,
        y: yOff + tuckOffset,
        rotate: 0,
        opacity: pose.slipCount >= 3 ? 1 : 0,
      };

    case "brass-pencil":
      return {
        x: 0,
        y: yOff - 12 * hop,
        rotate: -7 * hop,
        opacity: 1,
      };

    default:
      return { x: 0, y: 0, rotate: 0, opacity: 1 };
  }
}

export function filterTodoEntries(
  items: readonly CardTodoEntry[],
  filter: TodoVFilter,
  completedSlips: readonly CardTodoEntry[] = [],
): CardTodoEntry[] {
  if (filter === "done") return [...completedSlips];
  if (filter === "ddl") {
    return items.filter((item) => item.priority === "high" || Boolean(item.isOverdue));
  }
  if (filter === "today") {
    return items.filter((item) => item.isDueToday ?? /^(今天|今日)/.test(item.meta));
  }
  return [...items];
}
