import React, { useCallback, useEffect, useEffectEvent, useMemo, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { LayoutGroup, MotionConfig } from "motion/react";
import { createCardDeckBridge, type CardDeckBridge } from "./bridge";
import { describeDeckError, stepActiveCardId } from "./deckLogic";
import { observeHitRegions } from "./hitRegions";
import { CardShuffleStack } from "./components/CardShuffleStack";
import { DeckCard } from "./components/DeckCard";
import { FlipExpandShell } from "./components/FlipExpandShell";
import { GuidingLeaflet, JournalVOverlay } from "./components/ArchivalV";
import { hasPropPresentation } from "./components/PropCard";
import {
  guideTargetForCardKind,
  loadSeenGuides,
  markGuideSeen,
  type ArchivalGuideTarget,
} from "./archivalVLogic";
import { useFocusPreset } from "./useFocusPreset";
import type { CardDeckItem, CardDeckSnapshot, CardScreenWindowEntry } from "./types";
import "./styles/card-deck.css";

function App() {
  const bridgeRef = useRef<CardDeckBridge | null>(null);
  const rootRef = useRef<HTMLDivElement | null>(null);
  const hitObserverRef = useRef<{ syncNow: () => void; dispose: () => void } | null>(null);
  const inFlightIconsRef = useRef<Set<string>>(new Set());
  const [snapshot, setSnapshot] = useState<CardDeckSnapshot | null>(null);
  const [iconCache, setIconCache] = useState<Record<string, string>>({});
  const [dragEndSignal, setDragEndSignal] = useState(0);
  const [propCloseRequest, setPropCloseRequest] = useState(0);
  const [propOpening, setPropOpening] = useState<{ cardId: string; progress: number } | null>(null);
  const [stackReturnsFromProp, setStackReturnsFromProp] = useState(false);
  const [busyCardId, setBusyCardId] = useState<string | null>(null);
  const [showFocusCompletion, setShowFocusCompletion] = useState(false);
  const [journalOpen, setJournalOpen] = useState(false);
  const [seenGuides, setSeenGuides] = useState<Record<ArchivalGuideTarget, boolean>>(() =>
    loadSeenGuides(),
  );
  const [activeGuide, setActiveGuide] = useState<ArchivalGuideTarget | null>(null);
  const [actionError, setActionError] = useState<{
    cardId: string;
    code: string;
    message: string;
  } | null>(null);

  const focusCompleted = snapshot?.cards.some((card) => card.kind === "focus" && card.focusDetail?.status === "刚完成") ?? false;
  useEffect(() => {
    setShowFocusCompletion(focusCompleted);
    if (!focusCompleted) return;
    const timer = setTimeout(() => setShowFocusCompletion(false), 3_000);
    return () => clearTimeout(timer);
  }, [focusCompleted]);

  const syncHits = useCallback(() => {
    hitObserverRef.current?.syncNow();
  }, []);

  useEffect(() => {
    const bridge = createCardDeckBridge();
    bridgeRef.current = bridge;
    if (!bridge) return;

    const unsub = bridge.onSnapshot((next) => setSnapshot(next));
    const unsubDragEnd = bridge.onDragEnd(() => setDragEndSignal((n) => n + 1));
    const unsubCollapse = bridge.onCollapseRequested(() => requestEscape());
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
      unsubCollapse();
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
  }, [
    snapshot?.mode,
    snapshot?.activeCardId,
    snapshot?.cards.length,
    snapshot?.anchorOffsetX,
    snapshot?.hasClipboardImagePrompt,
    syncHits,
  ]);

  useEffect(() => {
    if (!snapshot) return;
    if (snapshot.mode === "idlePeek") {
      setActionError(null);
      return;
    }
    setActionError((prev) =>
      prev && !snapshot.cards.some((c) => c.id === prev.cardId) ? null : prev,
    );
  }, [snapshot]);

  const activeCard = useMemo(() => {
    if (!snapshot || snapshot.cards.length === 0) return null;
    return snapshot.cards.find((c) => c.id === snapshot.activeCardId) ?? snapshot.cards[0];
  }, [snapshot]);

  const fedWindowCard = useMemo(
    () => snapshot?.cards.find((c) => c.kind === "fedWindow") ?? null,
    [snapshot],
  );
  const fedFileCard = useMemo(
    () => snapshot?.cards.find((c) => c.kind === "fedFile") ?? null,
    [snapshot],
  );

  useEffect(() => {
    if (snapshot?.mode !== "expanded" || !activeCard) {
      setActiveGuide(null);
      return;
    }
    const target = guideTargetForCardKind(activeCard.kind);
    if (target && target !== "focus" && !seenGuides[target]) {
      setActiveGuide(target);
    } else {
      setActiveGuide(null);
    }
  }, [snapshot?.mode, activeCard, seenGuides]);

  const closeExpanded = async () => {
    setStackReturnsFromProp(hasPropPresentation(activeCard));
    try {
      await bridgeRef.current?.invoke("deck.mode", { mode: "stack" });
      setPropOpening(null);
    } catch (error) {
      setStackReturnsFromProp(false);
      throw error;
    }
  };

  useEffect(() => {
    if (snapshot?.mode === "stack" || snapshot?.mode === "idlePeek") {
      setStackReturnsFromProp(false);
      if (snapshot.mode === "idlePeek") setJournalOpen(false);
    }
  }, [snapshot?.mode]);

  const requestEscape = useEffectEvent(() => {
    if (journalOpen) {
      setJournalOpen(false);
      return;
    }
    if (activeGuide) {
      setSeenGuides(markGuideSeen(activeGuide));
      setActiveGuide(null);
      return;
    }
    if (snapshot?.mode === "expanded") {
      if (hasPropPresentation(activeCard)) setPropCloseRequest((request) => request + 1);
      else void closeExpanded().catch(() => {});
    } else if (snapshot?.mode === "stack") {
      void bridgeRef.current?.invoke("deck.mode", { mode: "idlePeek" }).catch(() => {});
    }
  });

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === "Escape" && !event.repeat && !event.defaultPrevented) requestEscape();
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, []);

  const saveFocusPreset = useCallback(async (minutes: number) => {
    const bridge = bridgeRef.current;
    if (!bridge) return false;
    try {
      await bridge.invoke("deck.focus.preset", { minutes });
      setActionError((error) => error?.cardId === "focus" ? null : error);
      return true;
    } catch (error) {
      const feedback = describeDeckError(error instanceof Error ? error.message : "DECK_COMMAND_FAILED");
      setActionError({ cardId: "focus", code: feedback.code, message: feedback.message });
      return false;
    }
  }, []);
  const { controls: focusPreset, flush: flushFocusPreset } = useFocusPreset(saveFocusPreset);

  const executeCardCommand = useCallback(
    async (
      cardId: string,
      commandType: string,
      payload: Record<string, unknown>,
      autoExpandOnError: boolean,
    ) => {
      const bridge = bridgeRef.current;
      if (!bridge) return false;
      setBusyCardId(cardId);
      setActionError((prev) => (prev?.cardId === cardId ? null : prev));
      try {
        await bridge.invoke(commandType, payload);
        return true;
      } catch (err) {
        const code = err instanceof Error ? err.message : "DECK_COMMAND_FAILED";
        if (code === "SCREEN_APPROVAL_REQUIRED") {
          return false;
        }
        const feedback = describeDeckError(code);
        setActionError({ cardId, code: feedback.code, message: feedback.message });
        if (autoExpandOnError && code !== "DECK_CARD_NOT_FOUND") {
          void bridge
            .invoke("deck.mode", { mode: "expanded", cardId })
            .catch(() => {});
        }
        return false;
      } finally {
        setBusyCardId((prev) => (prev === cardId ? null : prev));
      }
    },
    [],
  );

  const handlePrimaryAction = useCallback(
    (card: CardDeckItem) => {
      const bridge = bridgeRef.current;
      if (!bridge) return;
      if (card.kind === "focus") {
        void flushFocusPreset().then((saved) => {
          if (saved) void executeCardCommand(card.id, "deck.focus.toggle", {}, false);
        });
      } else if (card.kind === "todo") {
        const top = card.todoDetail?.topItems[0];
        if (!top) {
          void bridge.invoke("deck.expand.todoWorkspace", {}).catch(() => {});
        } else if (top.hasIncompleteSteps) {
          void bridge.invoke("deck.expand.todoWorkspace", {}).catch(() => {});
        } else {
          void executeCardCommand(card.id, "deck.todo.toggleComplete", { id: top.id }, false);
        }
      } else if (card.kind === "topic") {
        void bridge.invoke("deck.expand.dialogue", {}).catch(() => {});
      } else if (card.kind === "knock") {
        void executeCardCommand(card.id, "deck.knock.action", { cardId: card.id }, true);
      } else if (card.kind === "fedFile" || card.kind === "fedWindow") {
        void executeCardCommand(card.id, "deck.fed.action", { cardId: card.id }, true);
      } else if (card.kind === "screen") {
        void executeCardCommand(card.id, "deck.screen.toggle", {}, false);
      }
    },
    [executeCardCommand, flushFocusPreset],
  );

  return (
    <MotionConfig reducedMotion="user">
      <LayoutGroup id="fgo-card-deck">
        <div ref={rootRef} className="deck-stage-root">
          {snapshot?.hasClipboardImagePrompt && (
            <div
              data-hit-region="true"
              className="hit-active"
              style={{
                position: "absolute",
                top: 6,
                left: "50%",
                transform: `translateX(calc(-50% + ${Math.max(-140, Math.min(140, snapshot.anchorOffsetX ?? 0))}px))`,
                zIndex: 60,
                display: "flex",
                alignItems: "center",
                gap: 8,
                padding: "5px 10px",
                borderRadius: 999,
                background: "color-mix(in srgb, var(--surface) 94%, transparent)",
                border: "1px solid color-mix(in srgb, var(--primary) 45%, var(--line))",
                backdropFilter: "blur(14px)",
                boxShadow: "0 8px 22px rgba(0, 0, 0, 0.22)",
                pointerEvents: "auto",
              }}
            >
              <span style={{ fontSize: "11.5px", fontWeight: 600, color: "var(--ink)", whiteSpace: "nowrap" }}>
                要我看看刚截的图吗？
              </span>
              <button
                type="button"
                className="deck-mini-pill is-selected"
                onClick={() => {
                  void bridgeRef.current?.invoke("deck.clipboard.accept", {}).catch(() => {});
                }}
              >
                看看
              </button>
              <button
                type="button"
                className="deck-mini-pill"
                aria-label="忽略剪贴板图片提示"
                onClick={() => {
                  void bridgeRef.current?.invoke("deck.clipboard.dismiss", {}).catch(() => {});
                }}
              >
                忽略
              </button>
            </div>
          )}

          {snapshot?.mode === "stack" && !journalOpen && (
            <CardShuffleStack
              key="stack"
              cards={snapshot.cards}
              activeCardId={snapshot.activeCardId}
              anchorOffsetX={snapshot.anchorOffsetX ?? 0}
              dragEndSignal={dragEndSignal}
              startInPlace={stackReturnsFromProp}
              renderCard={(card, interactive) => (
                <DeckCard
                  card={card}
                  iconDataUrl={card.visualShell?.iconAssetId ? iconCache[card.visualShell.iconAssetId] : null}
                  busy={busyCardId === card.id}
                  interactive={interactive}
                  errorText={actionError?.cardId === card.id ? actionError.message : null}
                  isOfflineModel={snapshot.isOfflineModel}
                  fedWindowCard={fedWindowCard}
                  fedFileCard={fedFileCard}
                  onPrimaryAction={handlePrimaryAction}
                  onFocusStop={() => { void executeCardCommand("focus", "deck.focus.stop", {}, false); }}
                  onTodoToggleComplete={(id) =>
                    executeCardCommand(card.id, "deck.todo.toggleComplete", { id }, false)
                  }
                  onOpenHostDialogue={() => {
                    void bridgeRef.current?.invoke("deck.expand.dialogue", {}).catch(() => {});
                  }}
                  showFocusCompletion={showFocusCompletion}
                  focusPreset={focusPreset}
                  onExpand={async (next, progress) => {
                    setPropOpening(progress === undefined ? null : { cardId: next.id, progress });
                    try {
                      await bridgeRef.current?.invoke("deck.mode", { mode: "expanded", cardId: next.id });
                    } catch (error) {
                      setPropOpening(null);
                      if (progress !== undefined) throw error;
                    }
                  }}
                  onLayoutSettled={syncHits}
                />
              )}
              onShuffle={(direction, discardTemp) => {
                const top = activeCard;
                if (discardTemp && top?.isTemporary) {
                  setActionError((prev) => (prev?.cardId === top.id ? null : prev));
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
              onCollapseToIdle={() => {
                setActionError(null);
                void bridgeRef.current?.invoke("deck.mode", { mode: "idlePeek" }).catch(() => {});
              }}
              onOpenSettings={() => {
                void bridgeRef.current?.invoke("deck.expand.settings", { target: "settings" }).catch(() => {});
              }}
              onOpenJournal={() => {
                setJournalOpen(true);
                if (!seenGuides.journal) setActiveGuide("journal");
              }}
              onDetachExpand={(card) => {
                setPropOpening({ cardId: card.id, progress: card.kind === "focus" ? 1 : 0 });
                void bridgeRef.current
                  ?.invoke("deck.mode", { mode: "expanded", cardId: card.id })
                  .catch(() => {
                    setPropOpening(null);
                  });
              }}
              onLayoutSettled={syncHits}
            />
          )}

          {snapshot?.mode === "expanded" && activeCard && !journalOpen && (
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
              fedWindowCard={fedWindowCard}
              fedFileCard={fedFileCard}
              busyCardId={busyCardId}
              actionError={actionError}
              onClearError={() => setActionError(null)}
              onDismissCard={async (cardId) => {
                setActionError((prev) => (prev?.cardId === cardId ? null : prev));
                await bridgeRef.current?.invoke("deck.mode", { mode: "stack" }).catch(() => {});
                await bridgeRef.current?.invoke("deck.dismiss", { cardId }).catch(() => {});
              }}
              onRevokeFedWindow={async (cardId) => {
                await bridgeRef.current?.invoke("deck.dismiss", { cardId });
              }}
              onClose={closeExpanded}
              propInitialProgress={propOpening?.cardId === activeCard.id ? propOpening.progress : 0}
              propCloseRequest={propCloseRequest}
              onFocusToggle={() => handlePrimaryAction(activeCard)}
              onFocusStop={() => {
                void executeCardCommand(activeCard.id, "deck.focus.stop", {}, false);
              }}
              focusPreset={focusPreset}
              showFocusCompletion={showFocusCompletion}
              onTodoToggleComplete={(id) =>
                executeCardCommand(activeCard.id, "deck.todo.toggleComplete", { id }, false)
              }
              onTodoToggleStep={(todoId, stepId) => {
                void executeCardCommand(activeCard.id, "deck.todo.toggleStep", { todoId, stepId }, false);
              }}
              onTodoQuickAdd={async (title, options) => {
                await bridgeRef.current?.invoke("deck.todo.quickAdd", {
                  title,
                  priority: options?.priority ?? "normal",
                  dueToday: options?.dueToday ?? false,
                });
              }}
              onTopicQuickSend={async (text) => {
                await bridgeRef.current?.invoke("deck.topic.quickSend", { text });
              }}
              onTopicNewConversation={async () => {
                await bridgeRef.current?.invoke("deck.topic.newConversation");
              }}
              onKnockAction={(cardId) => {
                void executeCardCommand(cardId, "deck.knock.action", { cardId }, false);
              }}
              onScreenToggle={() => {
                void executeCardCommand(activeCard.id, "deck.screen.toggle", {}, false);
              }}
              onScreenConfigure={(options) => {
                void executeCardCommand(activeCard.id, "deck.screen.configure", options, false);
              }}
              onScreenListWindows={async () => {
                try {
                  const res = await bridgeRef.current?.invoke<{ windows?: CardScreenWindowEntry[] }>(
                    "deck.screen.listWindows",
                    {},
                  );
                  return res?.windows ?? [];
                } catch (err) {
                  const code = err instanceof Error ? err.message : "DECK_COMMAND_FAILED";
                  if (code !== "SCREEN_APPROVAL_REQUIRED") {
                    const feedback = describeDeckError(code);
                    setActionError({
                      cardId: activeCard.id,
                      code: feedback.code,
                      message: feedback.message,
                    });
                  }
                  throw err;
                }
              }}
              onScreenAllowWindow={(token) => {
                void executeCardCommand(activeCard.id, "deck.screen.allowWindow", { token }, false);
              }}
              onScreenClearWindows={() => {
                void executeCardCommand(activeCard.id, "deck.screen.clearWindows", {}, false);
              }}
              onScreenStartCapture={() => {
                void bridgeRef.current?.invoke("deck.screen.startCapture", {}).catch(() => {});
              }}
              onFedAction={(cardId, prompt) => {
                void executeCardCommand(
                  cardId,
                  "deck.fed.action",
                  prompt ? { cardId, prompt } : { cardId },
                  false,
                );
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

          {journalOpen && (
            <JournalVOverlay
              isOfflineModel={snapshot?.isOfflineModel ?? true}
              onClose={() => {
                setJournalOpen(false);
                syncHits();
              }}
              onOpenSettingsJournal={(chapter) => {
                setJournalOpen(false);
                const target = {
                  memory: "settings.memory",
                  understanding: "settings.awareness",
                  topics: "settings.topics",
                }[chapter];
                void bridgeRef.current
                  ?.invoke("deck.expand.settings", { target })
                  .catch(() => {});
              }}
            />
          )}

          {activeGuide && (
            <GuidingLeaflet
              target={activeGuide}
              onTuckIntoPocket={(target) => {
                setSeenGuides(markGuideSeen(target));
                setActiveGuide(null);
                syncHits();
              }}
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
