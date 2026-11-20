import React, { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { LayoutGroup, MotionConfig } from "motion/react";
import { createCardDeckBridge, type CardDeckBridge } from "./bridge";
import { stepActiveCardId } from "./deckLogic";
import { observeHitRegions } from "./hitRegions";
import { CardShuffleStack } from "./components/CardShuffleStack";
import { FlipExpandShell } from "./components/FlipExpandShell";
import type { CardDeckItem, CardDeckSnapshot } from "./types";
import "./styles/card-deck.css";

function App() {
  const bridgeRef = useRef<CardDeckBridge | null>(null);
  const rootRef = useRef<HTMLDivElement | null>(null);
  const hitObserverRef = useRef<{ syncNow: () => void; dispose: () => void } | null>(null);
  const inFlightIconsRef = useRef<Set<string>>(new Set());
  const [snapshot, setSnapshot] = useState<CardDeckSnapshot | null>(null);
  const [iconCache, setIconCache] = useState<Record<string, string>>({});
  const [dragEndSignal, setDragEndSignal] = useState(0);

  const syncHits = useCallback(() => {
    hitObserverRef.current?.syncNow();
  }, []);

  useEffect(() => {
    const bridge = createCardDeckBridge();
    bridgeRef.current = bridge;
    if (!bridge) return;

    const unsub = bridge.onSnapshot((next) => setSnapshot(next));
    const unsubDragEnd = bridge.onDragEnd(() => setDragEndSignal((n) => n + 1));
    bridge.ready();
    void bridge
      .invoke<{ snapshot?: CardDeckSnapshot }>("deck.get", {})
      .then((res) => {
        if (res?.snapshot) setSnapshot(res.snapshot);
      })
      .catch(() => {
        // Host snapshot push will recover when ready
      });

    if (rootRef.current) {
      hitObserverRef.current = observeHitRegions(rootRef.current, (rects) => {
        void bridge.invoke("deck.hitRegions", { rects }).catch(() => {});
      });
    }

    return () => {
      unsub();
      unsubDragEnd();
      hitObserverRef.current?.dispose();
      hitObserverRef.current = null;
      bridge.dispose();
      bridgeRef.current = null;
    };
  }, []);

  // Load any Phase 2 icon assets referenced by cards
  useEffect(() => {
    const bridge = bridgeRef.current;
    if (!bridge || !snapshot) return;
    for (const card of snapshot.cards) {
      const iconId = card.visualShell?.iconAssetId;
      if (iconId && !(iconId in iconCache) && !inFlightIconsRef.current.has(iconId)) {
        inFlightIconsRef.current.add(iconId);
        void bridge
          .requestLocalImage(iconId)
          .then((dataUrl) => {
            if (dataUrl) {
              setIconCache((prev) => ({ ...prev, [iconId]: dataUrl }));
            }
          })
          .finally(() => {
            inFlightIconsRef.current.delete(iconId);
          });
      }
    }
  }, [snapshot, iconCache]);

  useEffect(() => {
    syncHits();
  }, [snapshot?.mode, snapshot?.activeCardId, snapshot?.cards.length, snapshot?.anchorOffsetX, syncHits]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || !snapshot) return;
      if (snapshot.mode === "expanded") {
        void bridgeRef.current?.invoke("deck.mode", { mode: "stack" }).catch(() => {});
      } else if (snapshot.mode === "stack") {
        void bridgeRef.current?.invoke("deck.mode", { mode: "idlePeek" }).catch(() => {});
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [snapshot]);

  const activeCard = useMemo(() => {
    if (!snapshot || snapshot.cards.length === 0) return null;
    return snapshot.cards.find((c) => c.id === snapshot.activeCardId) ?? snapshot.cards[0];
  }, [snapshot]);

  const handlePrimaryAction = useCallback((card: CardDeckItem) => {
    const bridge = bridgeRef.current;
    if (!bridge) return;
    if (card.kind === "focus") {
      void bridge.invoke("deck.focus.toggle", {}).catch(() => {});
    } else if (card.kind === "todo") {
      const top = card.todoDetail?.topItems[0];
      if (!top) {
        void bridge.invoke("deck.expand.todoWorkspace", {}).catch(() => {});
      } else if (top.hasIncompleteSteps) {
        void bridge.invoke("deck.expand.todoWorkspace", {}).catch(() => {});
      } else {
        void bridge.invoke("deck.todo.toggleComplete", { id: top.id }).catch(() => {});
      }
    } else if (card.kind === "topic" || card.kind === "knock") {
      void bridge.invoke("deck.expand.dialogue", {}).catch(() => {});
    } else if (card.kind === "fedFile" || card.kind === "fedWindow") {
      void bridge.invoke("deck.fed.action", { cardId: card.id }).catch(() => {});
    } else if (card.kind === "screen") {
      void bridge.invoke("deck.screen.toggle", {}).catch(() => {});
    }
  }, []);

  if (!snapshot) {
    return <div ref={rootRef} className="deck-stage-root" />;
  }

  return (
    <MotionConfig reducedMotion="user">
      <LayoutGroup id="fgo-card-deck">
        <div ref={rootRef} className="deck-stage-root">
          {snapshot.mode === "stack" && (
            <CardShuffleStack
              key="stack"
              cards={snapshot.cards}
              activeCardId={snapshot.activeCardId}
              anchorOffsetX={snapshot.anchorOffsetX ?? 0}
              dragEndSignal={dragEndSignal}
              iconCache={iconCache}
              onShuffle={(direction, discardTemp) => {
                const top = activeCard;
                if (discardTemp && top?.isTemporary) {
                  setSnapshot((prev) => {
                    if (!prev) return prev;
                    const nextId = stepActiveCardId(prev.cards, top.id, 1);
                    const remaining = prev.cards.filter((c) => c.id !== top.id);
                    if (remaining.length === 0) return prev;
                    return {
                      ...prev,
                      cards: remaining,
                      activeCardId:
                        nextId && nextId !== top.id ? nextId : remaining[0].id,
                    };
                  });
                  void bridgeRef.current?.invoke("deck.dismiss", { cardId: top.id }).catch(() => {});
                  return;
                }
                const nextId = stepActiveCardId(snapshot.cards, snapshot.activeCardId, direction);
                if (nextId) {
                  setSnapshot((prev) =>
                    prev ? { ...prev, activeCardId: nextId } : prev,
                  );
                  void bridgeRef.current
                    ?.invoke("deck.shuffle", { direction, nextCardId: nextId })
                    .catch(() => {});
                }
              }}
              onSelectCard={(cardId) => {
                setSnapshot((prev) =>
                  prev ? { ...prev, activeCardId: cardId } : prev,
                );
                void bridgeRef.current?.invoke("deck.select", { cardId }).catch(() => {});
              }}
              onPrimaryAction={handlePrimaryAction}
              onExpand={(card) => {
                void bridgeRef.current
                  ?.invoke("deck.mode", { mode: "expanded", cardId: card.id })
                  .catch(() => {});
              }}
              onCollapseToIdle={() => {
                void bridgeRef.current?.invoke("deck.mode", { mode: "idlePeek" }).catch(() => {});
              }}
              onOpenSettings={() => {
                void bridgeRef.current?.invoke("deck.expand.settings", { target: "settings" }).catch(() => {});
              }}
              onLayoutSettled={syncHits}
            />
          )}

          {snapshot.mode === "expanded" && activeCard && (
            <FlipExpandShell
              key="expanded"
              card={activeCard}
              iconDataUrl={
                activeCard.visualShell?.iconAssetId
                  ? iconCache[activeCard.visualShell.iconAssetId] ?? null
                  : null
              }
              anchorOffsetX={snapshot.anchorOffsetX ?? 0}
              screenWatchActive={snapshot.screenWatchActive}
              isOfflineModel={snapshot.isOfflineModel}
              onClose={() => {
                void bridgeRef.current?.invoke("deck.mode", { mode: "stack" }).catch(() => {});
              }}
              onFocusToggle={() => {
                void bridgeRef.current?.invoke("deck.focus.toggle", {}).catch(() => {});
              }}
              onFocusPreset={(minutes) => {
                void bridgeRef.current?.invoke("deck.focus.preset", { minutes }).catch(() => {});
              }}
              onTodoToggleComplete={(id) => {
                void bridgeRef.current?.invoke("deck.todo.toggleComplete", { id }).catch(() => {});
              }}
              onTodoQuickAdd={async (title) => {
                await bridgeRef.current?.invoke("deck.todo.quickAdd", { title });
              }}
              onScreenToggle={() => {
                void bridgeRef.current?.invoke("deck.screen.toggle", {}).catch(() => {});
              }}
              onFedAction={(cardId) => {
                void bridgeRef.current?.invoke("deck.fed.action", { cardId }).catch(() => {});
              }}
              onOpenHostDialogue={() => {
                void bridgeRef.current?.invoke("deck.expand.dialogue", {}).catch(() => {});
              }}
              onOpenHostTodoWorkspace={() => {
                void bridgeRef.current?.invoke("deck.expand.todoWorkspace", {}).catch(() => {});
              }}
              onOpenHostSettings={(target) => {
                void bridgeRef.current?.invoke("deck.expand.settings", { target }).catch(() => {});
              }}
              onLayoutSettled={syncHits}
            />
          )}
        </div>
      </LayoutGroup>
    </MotionConfig>
  );
}

const container = document.getElementById("root");
if (container) {
  createRoot(container).render(<App />);
}
