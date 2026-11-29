import React, { useCallback, useEffect, useRef, useState } from "react";
import { motion } from "motion/react";
import { Settings, X } from "lucide-react";
import {
  chooseOpenFlyDirection,
  computeSafeSwingX,
  orderCardsForStack,
  resolveSwipeAdvance,
} from "../deckLogic";
import { shouldDetachUpward, UPWARD_DETACH_THRESHOLD_PX } from "../todoVLogic";
import type { CardDeckItem } from "../types";

interface CardShuffleStackProps {
  cards: readonly CardDeckItem[];
  activeCardId: string;
  anchorOffsetX: number;
  dragEndSignal: number;
  startInPlace: boolean;
  renderCard: (card: CardDeckItem, interactive: boolean) => React.ReactNode;
  onShuffle: (direction: 1 | -1, discardTemp: boolean) => void;
  onSelectCard: (cardId: string) => void;
  onCollapseToIdle: () => void;
  onOpenSettings: () => void;
  onOpenJournal?: () => void;
  onDetachExpand?: (card: CardDeckItem) => void;
  onLayoutSettled: () => void;
}

interface DragState {
  pointerId: number;
  startX: number;
  startY: number;
  startTime: number;
  lastDx: number;
  lastDy: number;
}

interface ShufflePhase {
  id: string;
  flyDir: 1 | -1;
  swingX: number;
  stage: "peel" | "tuck";
  dismiss: boolean;
}

export const CardShuffleStack: React.FC<CardShuffleStackProps> = ({
  cards,
  activeCardId,
  anchorOffsetX,
  dragEndSignal,
  startInPlace,
  renderCard,
  onShuffle,
  onSelectCard,
  onCollapseToIdle,
  onOpenSettings,
  onOpenJournal,
  onDetachExpand,
  onLayoutSettled,
}) => {
  const ordered = orderCardsForStack(cards, activeCardId);
  const offsetLimit = Math.max(0, (window.innerWidth - 218) / 2 - 6);
  const clampedOffsetX = Math.max(-offsetLimit, Math.min(offsetLimit, anchorOffsetX));
  const [dragDx, setDragDx] = useState(0);
  const [dragDy, setDragDy] = useState(0);
  const [isDragging, setIsDragging] = useState(false);
  const [shufflePhase, setShufflePhase] = useState<ShufflePhase | null>(null);
  const wheelStamp = useRef(0);
  const peelTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const tuckTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const dragRef = useRef<DragState | null>(null);
  const lastDragEndSignal = useRef(dragEndSignal);

  const baseVisible = ordered.slice(0, 4);
  if (
    shufflePhase?.stage === "tuck" &&
    !baseVisible.some((c) => c.id === shufflePhase.id)
  ) {
    const tuckedCard = ordered.find((c) => c.id === shufflePhase.id);
    if (tuckedCard) {
      baseVisible.push(tuckedCard);
    }
  }
  const visibleLayers = baseVisible.reverse();

  const triggerShuffle = useCallback(
    (flyDir: 1 | -1, stepDir: 1 | -1, discardTemp: boolean, fromClick = false) => {
      const top = ordered[0];
      if (!top || shufflePhase?.stage === "peel") return;
      const cardId = top.id;
      const dismiss = discardTemp && top.isTemporary;
      const swingX = computeSafeSwingX(flyDir, clampedOffsetX, window.innerWidth);
      const peelDurationMs = dismiss ? 260 : fromClick ? 245 : 210;

      setShufflePhase({ id: cardId, flyDir, swingX, stage: "peel", dismiss });
      setDragDx(0);
      setDragDy(0);
      setIsDragging(false);
      if (peelTimerRef.current) clearTimeout(peelTimerRef.current);
      if (tuckTimerRef.current) clearTimeout(tuckTimerRef.current);

      peelTimerRef.current = setTimeout(() => {
        peelTimerRef.current = null;
        onShuffle(stepDir, discardTemp);
        onLayoutSettled();
        if (dismiss) {
          setShufflePhase(null);
          return;
        }
        setShufflePhase({ id: cardId, flyDir, swingX, stage: "tuck", dismiss: false });
        tuckTimerRef.current = setTimeout(() => {
          tuckTimerRef.current = null;
          setShufflePhase((prev) => (prev?.id === cardId ? null : prev));
          onLayoutSettled();
        }, 340);
      }, peelDurationMs);
    },
    [ordered, shufflePhase, clampedOffsetX, onShuffle, onLayoutSettled],
  );

  useEffect(() => {
    return () => {
      if (peelTimerRef.current) clearTimeout(peelTimerRef.current);
      if (tuckTimerRef.current) clearTimeout(tuckTimerRef.current);
    };
  }, []);

  useEffect(() => {
    if (dragEndSignal === lastDragEndSignal.current) return;
    lastDragEndSignal.current = dragEndSignal;
    const d = dragRef.current;
    if (!d) return;
    dragRef.current = null;
    setIsDragging(false);
    if (shouldDetachUpward(d.lastDx, d.lastDy) && ordered[0]?.canExpand && onDetachExpand) {
      setDragDx(0);
      setDragDy(0);
      onDetachExpand(ordered[0]);
    } else if (Math.abs(d.lastDx) >= 44) {
      const { flyDir, stepDir } = resolveSwipeAdvance(d.lastDx);
      triggerShuffle(flyDir, stepDir, true, false);
    } else {
      setDragDx(0);
      setDragDy(0);
    }
  }, [dragEndSignal, onDetachExpand, ordered, triggerShuffle]);

  useEffect(() => {
    if (!isDragging) return;

    const finishDrag = (dx: number, dy: number, startTime: number, cancelled: boolean) => {
      dragRef.current = null;
      setIsDragging(false);
      if (cancelled) {
        setDragDx(0);
        setDragDy(0);
        return;
      }
      if (shouldDetachUpward(dx, dy) && ordered[0]?.canExpand && onDetachExpand) {
        setDragDx(0);
        setDragDy(0);
        onDetachExpand(ordered[0]);
        return;
      }
      const dt = Math.max(16, performance.now() - startTime);
      const vx = dx / dt;
      if (Math.abs(dx) >= 44 || (Math.abs(dx) >= 18 && Math.abs(vx) >= 0.28)) {
        const { flyDir, stepDir } = resolveSwipeAdvance(dx);
        triggerShuffle(flyDir, stepDir, true, false);
      } else if (Math.abs(dx) < 8 && Math.abs(dy) < 8) {
        triggerShuffle(chooseOpenFlyDirection(clampedOffsetX), 1, false, true);
      } else {
        setDragDx(0);
        setDragDy(0);
      }
    };

    const handleMove = (e: PointerEvent) => {
      const d = dragRef.current;
      if (!d || e.pointerId !== d.pointerId) return;
      const rawDx = e.clientX - d.startX;
      const rawDy = e.clientY - d.startY;
      d.lastDx = rawDx;
      d.lastDy = rawDy;

      if ((e.buttons & 1) === 0) {
        finishDrag(rawDx, rawDy, d.startTime, false);
        return;
      }

      const absDx = Math.abs(rawDx);
      if (rawDy < -12 && Math.abs(rawDy) > absDx && ordered[0]?.canExpand && onDetachExpand) {
        setDragDx(Math.max(-32, Math.min(32, rawDx * 0.35)));
        setDragDy(Math.max(-105, rawDy));
        return;
      }

      setDragDy(0);
      if (absDx >= 150) {
        dragRef.current = null;
        setIsDragging(false);
        const { flyDir, stepDir } = resolveSwipeAdvance(rawDx);
        triggerShuffle(flyDir, stepDir, true, false);
        return;
      }

      const sign = rawDx >= 0 ? 1 : -1;
      const visualDx = absDx <= 96 ? rawDx : sign * Math.min(126, 96 + (absDx - 96) * 0.35);
      setDragDx(visualDx);
    };

    const onUp = (e: PointerEvent) => {
      const d = dragRef.current;
      if (!d || e.pointerId !== d.pointerId) return;
      finishDrag(e.clientX - d.startX, e.clientY - d.startY, d.startTime, false);
    };

    const onCancel = (e: PointerEvent) => {
      const d = dragRef.current;
      if (!d || e.pointerId !== d.pointerId) return;
      finishDrag(0, 0, d.startTime, true);
    };

    const onBlur = () => {
      const d = dragRef.current;
      if (!d) return;
      finishDrag(d.lastDx, d.lastDy, d.startTime, true);
    };

    window.addEventListener("pointermove", handleMove);
    window.addEventListener("pointerup", onUp);
    window.addEventListener("pointercancel", onCancel);
    window.addEventListener("blur", onBlur);
    return () => {
      window.removeEventListener("pointermove", handleMove);
      window.removeEventListener("pointerup", onUp);
      window.removeEventListener("pointercancel", onCancel);
      window.removeEventListener("blur", onBlur);
    };
  }, [isDragging, triggerShuffle, clampedOffsetX, ordered, onDetachExpand]);

  const liftProgress = shufflePhase?.stage === "peel" ? 1 : Math.min(1, Math.abs(dragDx) / 115);

  return (
    <motion.div
      initial={startInPlace ? false : { opacity: 0, scale: 0.93, y: 10 }}
      animate={{ opacity: 1, scale: 1, y: 0 }}
      exit={{ opacity: 0, scale: 0.93, y: 10 }}
      transition={{ duration: 0.2, ease: [0.22, 1, 0.36, 1] }}
      onAnimationComplete={onLayoutSettled}
      style={{
        position: "absolute",
        inset: 0,
        display: "flex",
        flexDirection: "column",
        alignItems: "center",
        justifyContent: "flex-start",
        paddingTop: 30,
        gap: 10,
        pointerEvents: "none",
      }}
    >
      <div
        style={{
          display: "flex",
          flexDirection: "column",
          alignItems: "center",
          gap: 18,
          transform: `translateX(${clampedOffsetX}px)`,
          transition: "transform 180ms cubic-bezier(0.22, 1, 0.36, 1)",
          pointerEvents: "none",
        }}
      >
        {/* Z-Depth Stacked Deck (4 visible layers with clean top lip peeking) */}
        <div
          className="deck-stack-base"
          onWheel={(e) => {
            e.preventDefault();
            if (shufflePhase?.stage === "peel" || (e.deltaY === 0 && e.deltaX === 0)) return;
            const now = Date.now();
            if (now - wheelStamp.current < 260) return;
            wheelStamp.current = now;
            if (e.deltaY > 0 || e.deltaX > 0) {
              triggerShuffle(chooseOpenFlyDirection(clampedOffsetX), 1, false, true);
            } else {
              onShuffle(-1, false);
              onLayoutSettled();
            }
          }}
        >
          {/* Rear-edge Archival bookmark ears (◇ Journal / ⚙ Settings) */}
          <div data-hit-region="true" className="deck-rear-ears hit-active">
            {onOpenJournal && (
              <button
                type="button"
                className="deck-rear-ear is-journal"
                title="打开玛修手记本"
                aria-label="打开玛修手记本"
                onClick={onOpenJournal}
              >
                ◇
              </button>
            )}
            <button
              type="button"
              className="deck-rear-ear is-settings"
              title="打开设置档案夹"
              aria-label="打开设置档案夹"
              onClick={onOpenSettings}
            >
              <Settings size={11} aria-hidden="true" />
            </button>
          </div>

          {visibleLayers.map((card) => {
            const depth = ordered.findIndex((c) => c.id === card.id);
            const isTop = depth === 0;
            const isPeeling = shufflePhase?.stage === "peel" && shufflePhase.id === card.id;
            const isTucking = shufflePhase?.stage === "tuck" && shufflePhase.id === card.id;

            let targetY = 0;
            let targetScale = 1;
            let targetOpacity = 1;
            let targetX = 0;
            let targetRotate = 0;

            if (isPeeling && shufflePhase) {
              if (shufflePhase.dismiss) {
                targetX = shufflePhase.flyDir * (shufflePhase.swingX + 18);
                targetY = 18;
                targetRotate = shufflePhase.flyDir * 15;
                targetScale = 0.9;
                targetOpacity = 0;
              } else {
                targetX = shufflePhase.flyDir * shufflePhase.swingX;
                targetY = 14;
                targetRotate = shufflePhase.flyDir * 13;
                targetScale = 0.96;
                targetOpacity = 1;
              }
            } else if (isTop) {
              const upwardPull = Math.max(0, -dragDy);
              targetX = dragDx;
              targetY = upwardPull > 0 ? dragDy : Math.abs(dragDx) * 0.08;
              targetRotate = upwardPull > 0 ? dragDx * 0.04 : dragDx * 0.105;
              targetScale = upwardPull > 0
                ? 1 + Math.min(0.14, (upwardPull / UPWARD_DETACH_THRESHOLD_PX) * 0.1)
                : 1;
              targetOpacity = 1;
            } else if (depth === 1) {
              targetY = -17 * (1 - liftProgress);
              targetScale = 0.94 + 0.06 * liftProgress;
              targetOpacity = 0.98 + 0.02 * liftProgress;
            } else if (depth === 2) {
              targetY = -33 + 16 * liftProgress;
              targetScale = 0.88 + 0.06 * liftProgress;
              targetOpacity = 0.94 + 0.04 * liftProgress;
            } else if (depth === 3) {
              targetY = -49 + 16 * liftProgress;
              targetScale = 0.82 + 0.06 * liftProgress;
              targetOpacity = 0.86 + 0.08 * liftProgress;
            } else {
              targetY = -54;
              targetScale = 0.78;
              targetOpacity = 0;
            }

            const transition = isPeeling && shufflePhase
              ? {
                  duration: shufflePhase.dismiss ? 0.26 : 0.23,
                  ease: [0.22, 1, 0.36, 1] as const,
                }
              : isTucking
                ? { type: "spring" as const, stiffness: 175, damping: 23, mass: 1.05 }
                : isTop && isDragging
                  ? { type: "tween" as const, duration: 0 }
                  : { type: "spring" as const, stiffness: 205, damping: 24, mass: 0.95 };

            return (
              <motion.div
                key={card.id}
                layoutId={isTop ? `card-shell-${card.id}` : undefined}
                data-hit-region={isTop ? "true" : undefined}
                inert={!isTop}
                animate={{
                  x: targetX,
                  y: targetY,
                  scale: targetScale,
                  rotate: targetRotate,
                  opacity: targetOpacity,
                }}
                transition={transition}
                draggable={false}
                onDragStart={(e) => e.preventDefault()}
                onPointerDown={(e) => {
                  if (!isTop || shufflePhase?.stage === "peel" || e.button !== 0) return;
                  const target = e.target as HTMLElement | null;
                  if (target?.closest('[data-no-drag="true"]')) return;
                  e.preventDefault();
                  try {
                    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
                  } catch {
                    // Window-level pointer listeners handle fallback cleanly
                  }
                  dragRef.current = {
                    pointerId: e.pointerId,
                    startX: e.clientX,
                    startY: e.clientY,
                    startTime: performance.now(),
                    lastDx: 0,
                    lastDy: 0,
                  };
                  setIsDragging(true);
                }}
                style={{
                  position: "absolute",
                  inset: 0,
                  zIndex: isPeeling ? 50 : isTucking ? 5 : Math.max(10, 40 - depth * 10),
                  pointerEvents: isTop ? "auto" : "none",
                  cursor: isTop ? (isDragging ? "grabbing" : "grab") : "default",
                  transformOrigin: "50% 80%",
                  touchAction: "none",
                }}
              >
                {renderCard(card, isTop)}
              </motion.div>
            );
          })}
        </div>

        {/* Sleek Bottom Pagination Dots Dock + Subtle Settings & Close */}
        <div data-hit-region="true" className="deck-dots-dock hit-active">
          <button
            type="button"
            className="dock-icon-btn"
            title="打开设置"
            aria-label="打开设置"
            onClick={onOpenSettings}
          >
            <Settings size={12} />
          </button>
          <div style={{ display: "flex", alignItems: "center", gap: 6, padding: "0 2px" }}>
            {cards.map((c) => {
              const active = c.id === ordered[0]?.id;
              return (
                <button
                  key={c.id}
                  type="button"
                  aria-label={`切换到 ${c.title}`}
                  onClick={() => onSelectCard(c.id)}
                  style={{
                    width: active ? 15 : 6,
                    height: 6,
                    borderRadius: 999,
                    border: "none",
                    padding: 0,
                    cursor: "pointer",
                    background: active ? "#ffffff" : "rgba(255, 255, 255, 0.36)",
                    transition: "width 180ms ease, background-color 180ms ease",
                  }}
                />
              );
            })}
          </div>
          <button
            type="button"
            className="dock-icon-btn"
            title="收起牌堆"
            aria-label="收起牌堆"
            onClick={onCollapseToIdle}
          >
            <X size={12} />
          </button>
        </div>
      </div>
    </motion.div>
  );
};
