import { clampHitRects, hitRectsEqual } from "./deckLogic";
import type { CardDeckHitRect } from "./types";

export function observeHitRegions(
  container: HTMLElement,
  report: (rects: CardDeckHitRect[]) => void,
): { syncNow: () => void; dispose: () => void } {
  let rafId = 0;
  let settleTimer: ReturnType<typeof setTimeout> | null = null;
  let lastRects: CardDeckHitRect[] = [];
  let disposed = false;

  const measureAndPost = () => {
    rafId = 0;
    if (disposed) return;
    const nodes = container.querySelectorAll<HTMLElement>('[data-hit-region="true"]');
    const raw: CardDeckHitRect[] = [];
    nodes.forEach((node) => {
      const box = node.getBoundingClientRect();
      if (box.width > 1 && box.height > 1) {
        raw.push({
          x: box.left,
          y: box.top,
          width: box.width,
          height: box.height,
        });
      }
    });
    const next = clampHitRects(raw, window.innerWidth || 1000, window.innerHeight || 1000);
    if (!hitRectsEqual(lastRects, next)) {
      lastRects = next;
      report(next);
    }
  };

  const schedule = () => {
    if (disposed || rafId !== 0) return;
    rafId = requestAnimationFrame(measureAndPost);
  };

  const syncNow = () => {
    schedule();
    if (settleTimer) clearTimeout(settleTimer);
    settleTimer = setTimeout(() => {
      settleTimer = null;
      schedule();
    }, 340);
  };

  const resizeObserver = new ResizeObserver(schedule);
  resizeObserver.observe(container);

  const mutationObserver = new MutationObserver((records) => {
    // Moving absolute, pointer-transparent artwork does not move a hit region.
    if (records.some((record) => record.type !== "attributes" || record.attributeName === "data-hit-region" ||
        !(record.target instanceof Element && record.target.hasAttribute("data-hit-decoration")))) syncNow();
  });
  mutationObserver.observe(container, {
    childList: true,
    subtree: true,
    attributes: true,
    attributeFilter: ["data-hit-region", "class", "style"],
  });

  window.addEventListener("resize", schedule);
  syncNow();

  return {
    syncNow,
    dispose() {
      disposed = true;
      if (rafId !== 0) cancelAnimationFrame(rafId);
      if (settleTimer) clearTimeout(settleTimer);
      resizeObserver.disconnect();
      mutationObserver.disconnect();
      window.removeEventListener("resize", schedule);
    },
  };
}
