import type { CardDeckHitRect, CardDeckItem } from "./types";

export function orderCardsForStack(
  cards: readonly CardDeckItem[],
  activeCardId: string,
): CardDeckItem[] {
  if (cards.length === 0) return [];
  const idx = cards.findIndex((c) => c.id === activeCardId);
  if (idx <= 0) return [...cards];
  return [...cards.slice(idx), ...cards.slice(0, idx)];
}

export function stepActiveCardId(
  cards: readonly CardDeckItem[],
  activeCardId: string,
  direction: 1 | -1,
): string | null {
  if (cards.length === 0) return null;
  const idx = Math.max(
    0,
    cards.findIndex((c) => c.id === activeCardId),
  );
  const nextIdx = (idx + direction + cards.length) % cards.length;
  return cards[nextIdx].id;
}

/**
 * Peeling the top card away in either horizontal direction exposes the card
 * stacked directly underneath (`depth 1`, i.e., `stepDir = 1`).
 */
export function resolveSwipeAdvance(dx: number): { flyDir: 1 | -1; stepDir: 1 } {
  return {
    flyDir: dx >= 0 ? 1 : -1,
    stepDir: 1,
  };
}

export function computeSafeSwingX(
  flyDir: 1 | -1,
  anchorOffsetX: number,
  stageWidth = 540,
): number {
  const halfStage = stageWidth / 2;
  const sideRoom = flyDir > 0 ? halfStage - anchorOffsetX : halfStage + anchorOffsetX;
  return Math.max(72, Math.min(122, Math.round(sideRoom - 130)));
}

export function chooseOpenFlyDirection(anchorOffsetX: number): 1 | -1 {
  return anchorOffsetX > 20 ? -1 : 1;
}

export function clampHitRects(
  rects: readonly CardDeckHitRect[],
  viewportWidth: number,
  viewportHeight: number,
): CardDeckHitRect[] {
  const out: CardDeckHitRect[] = [];
  for (const r of rects) {
    if (
      !Number.isFinite(r.x) ||
      !Number.isFinite(r.y) ||
      !Number.isFinite(r.width) ||
      !Number.isFinite(r.height)
    ) {
      continue;
    }
    const left = Math.max(0, Math.floor(r.x));
    const top = Math.max(0, Math.floor(r.y));
    const right = Math.min(viewportWidth, Math.ceil(r.x + r.width));
    const bottom = Math.min(viewportHeight, Math.ceil(r.y + r.height));
    const width = right - left;
    const height = bottom - top;
    if (width < 2 || height < 2) continue;
    const duplicate = out.some(
      (existing) =>
        Math.abs(existing.x - left) <= 1 &&
        Math.abs(existing.y - top) <= 1 &&
        Math.abs(existing.width - width) <= 1 &&
        Math.abs(existing.height - height) <= 1,
    );
    if (!duplicate) {
      out.push({ x: left, y: top, width, height });
    }
  }
  return out;
}

export function hitRectsEqual(
  a: readonly CardDeckHitRect[],
  b: readonly CardDeckHitRect[],
): boolean {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) {
    if (
      Math.abs(a[i].x - b[i].x) > 1 ||
      Math.abs(a[i].y - b[i].y) > 1 ||
      Math.abs(a[i].width - b[i].width) > 1 ||
      Math.abs(a[i].height - b[i].height) > 1
    ) {
      return false;
    }
  }
  return true;
}

export function formatClock(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds));
  const m = String(Math.floor(safe / 60)).padStart(2, "0");
  const s = String(safe % 60).padStart(2, "0");
  return `${m}:${s}`;
}
