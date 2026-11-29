import {
  memo,
  useEffect,
  useEffectEvent,
  useRef,
  useState,
  type CSSProperties,
  type PointerEvent,
} from "react";
import {
  animate,
  motion,
  useMotionValue,
  useReducedMotion,
  useTransform,
  type MotionValue,
} from "motion/react";
import { ArrowUpRight, Send } from "lucide-react";
import assets from "../chatEnvelopeVAssets.json";
import {
  CHAT_ENVELOPE_MODES,
  computeChatEnvelopeFoldAngle,
  computeChatEnvelopeLayerPose,
  modeForProgress,
  PEEL_REVOKE_PX,
  resolveCarrierClick,
  shouldRevokeWindowPeel,
  shouldTearNewThread,
  TEAR_NEW_THREAD_PX,
  type ChatEnvelopeCarrierKey,
  type ChatEnvelopeMode,
} from "../chatEnvelopeVLogic";
import { describeDeckError } from "../deckLogic";
import type { CardDeckItem, CardTopicDetail } from "../types";
import type { PropCardTransition } from "./PropCard";
import "../styles/chat-envelope-v.css";

type Rect = { x: number; y: number; width: number; height: number };
type Layer = (typeof assets.layers)[number];

const { width, height, hotspots, pivots, readingViewport } = assets;
const motionEase = [0.22, 1, 0.36, 1] as const;

let envelopeReady: Promise<unknown> | undefined;
function preloadEnvelope() {
  return (envelopeReady ??= Promise.allSettled(
    assets.layers.map((layer) => {
      const image = new Image();
      image.src = `./chat-envelope-v/${layer.file}`;
      return image.decode();
    }),
  ));
}

function position(rect: Rect): CSSProperties {
  return {
    left: `${(100 * rect.x) / width}%`,
    top: `${(100 * rect.y) / height}%`,
    width: `${(100 * rect.width) / width}%`,
    height: `${(100 * rect.height) / height}%`,
  };
}

function pivotOriginY(pivotY: number, rect: Rect): string {
  return `50% ${(100 * (pivotY - rect.y)) / rect.height}%`;
}

const EnvelopeLayer = memo(function EnvelopeLayer({
  layer,
  progress,
  drawerOpen,
  windowCapture,
  peelDx,
  tearDy,
  activeCarrier,
}: {
  layer: Layer;
  progress: MotionValue<number>;
  drawerOpen: boolean;
  windowCapture: boolean;
  peelDx: MotionValue<number>;
  tearDy: MotionValue<number>;
  activeCarrier: ChatEnvelopeCarrierKey | null;
}) {
  const { id, rect } = layer;

  const sample = () =>
    computeChatEnvelopeLayerPose(id, {
      progress: progress.get(),
      drawerOpen,
      windowCapture,
      peelDx: peelDx.get(),
      tearDy: tearDy.get(),
      activeCarrier,
    });

  const x = useTransform(() => `${(100 * sample().x) / rect.width}%`);
  const y = useTransform(() => `${(100 * sample().y) / rect.height}%`);
  const rotateX = useTransform(() => computeChatEnvelopeFoldAngle(id, progress.get()));
  const opacity = useTransform(() => (sample().visible ? sample().opacity : 0));
  const display = useTransform(() => (sample().visible ? "block" : "none"));
  const clipPath = useTransform(() =>
    sample().clipThroat ? "inset(0 0 72% 0)" : "inset(0 0 0 0)",
  );

  let transformOrigin: string | undefined;
  if (id === "02-flap-closed-leather" || id === "03-flap-open-damask") {
    transformOrigin = pivotOriginY(pivots.flapHingeY, rect);
  } else if (id === "04-reading-sheet" || id === "04b-sheet-crease-folds") {
    transformOrigin = pivotOriginY(pivots.sheetFoldBaseY, rect);
  }

  return (
    <motion.img
      alt=""
      aria-hidden="true"
      draggable={false}
      src={`./chat-envelope-v/${layer.file}`}
      data-chat-envelope-v-part={id}
      data-hit-decoration="true"
      className="chat-envelope-layer"
      style={{
        ...position(rect),
        zIndex: layer.zIndex,
        x,
        y,
        rotateX,
        transformPerspective: transformOrigin ? 520 : undefined,
        opacity,
        display,
        clipPath,
        transformOrigin,
      }}
    />
  );
});

interface ChatEnvelopeVProps extends PropCardTransition {
  topic: CardTopicDetail;
  isOfflineModel: boolean;
  fedWindowCard?: CardDeckItem | null;
  fedFileCard?: CardDeckItem | null;
  interactive?: boolean;
  errorText?: string | null;
  onQuickSend?: (text: string) => Promise<void>;
  onNewConversation?: () => Promise<void>;
  onRevokeWindowCapture?: (cardId: string) => Promise<void>;
  onOpenHostDialogue?: () => void;
  onOpenHostSettings?: (target: "settings" | "settings.awareness") => void;
}

const CARRIER_META: Array<{
  key: ChatEnvelopeCarrierKey;
  label: string;
  rect: Rect;
}> = [
  { key: "image", label: "图像 / 窗口载体卡", rect: hotspots.carrierImage },
  { key: "file", label: "文件载体卡", rect: hotspots.carrierFile },
  { key: "code", label: "代码上下文载体卡", rect: hotspots.carrierCode },
  { key: "tool", label: "工具调用载体卡", rect: hotspots.carrierTool },
];

export function ChatEnvelopeV({
  topic,
  isOfflineModel,
  fedWindowCard,
  fedFileCard,
  expanded = false,
  interactive = true,
  errorText,
  initialProgress = 0,
  closeRequest,
  onOpen,
  onClose,
  onLayoutSettled,
  onQuickSend,
  onNewConversation,
  onRevokeWindowCapture,
  onOpenHostDialogue,
  onOpenHostSettings,
}: ChatEnvelopeVProps) {
  const reduced = useReducedMotion() === true;
  const progress = useMotionValue(expanded ? initialProgress : 0);
  const readingOpacity = useTransform(progress, [0.52, 0.72], [0, 1]);
  const peelDx = useMotionValue(0);
  const tearDy = useMotionValue(0);
  const playingTransition = useRef(false);
  const lastCloseRequest = useRef(closeRequest);

  const [mode, setMode] = useState<ChatEnvelopeMode>(
    expanded ? modeForProgress(Math.max(initialProgress, 0.75)) : "closed",
  );
  const [drawerOpen, setDrawerOpen] = useState(false);
  const [turnId, setTurnId] = useState<string | null>(null);
  const [leafTurn, setLeafTurn] = useState(0);
  const [activeCarrier, setActiveCarrier] = useState<ChatEnvelopeCarrierKey | null>(null);
  const [draft, setDraft] = useState("");
  const [sending, setSending] = useState(false);
  const [localError, setLocalError] = useState<string | null>(null);
  const [startingConversation, setStartingConversation] = useState(false);
  const tearPending = useRef(false);
  const windowCapture = Boolean(fedWindowCard);

  const peelDrag = useRef<{ id: number; sx: number; sy: number; moved: boolean } | null>(null);
  const tearDrag = useRef<{ id: number; sy: number } | null>(null);

  const animateToMode = (nextMode: ChatEnvelopeMode, onComplete?: () => void) => {
    setMode(nextMode);
    if (nextMode === "closed") {
      setDrawerOpen(false);
      tearDy.set(0);
    }
    const target = CHAT_ENVELOPE_MODES[nextMode];
    animate(progress, target, {
      duration: reduced ? 0 : 0.32,
      ease: motionEase,
      onComplete: () => {
        onLayoutSettled();
        onComplete?.();
      },
    });
  };

  const toggleOpen = (open: boolean) => {
    if (playingTransition.current) return;
    if (open === expanded) {
      animateToMode(open ? "readingSheet" : "closed");
      return;
    }
    playingTransition.current = true;
    if (open) {
      void preloadEnvelope()
        .then(() => onOpen?.(0))
        .catch(() => animateToMode("closed"))
        .finally(() => {
          playingTransition.current = false;
        });
    } else {
      animateToMode("closed", () => {
        void onClose?.()
          .catch(() => animateToMode("readingSheet"))
          .finally(() => {
            playingTransition.current = false;
          });
      });
    }
  };

  const openOnMount = useEffectEvent(() => {
    if (expanded && !playingTransition.current) {
      animateToMode(fedWindowCard || fedFileCard ? "agentWorkspace" : "readingSheet");
    }
  });
  const closeFromHost = useEffectEvent(() => toggleOpen(false));

  useEffect(() => {
    if (!interactive) return;
    void preloadEnvelope().then(() => openOnMount());
    return () => {
      progress.stop();
      peelDx.stop();
      tearDy.stop();
    };
  }, [interactive, peelDx, progress, tearDy]);

  useEffect(() => {
    if (!expanded || closeRequest === lastCloseRequest.current) return;
    lastCloseRequest.current = closeRequest;
    closeFromHost();
  }, [closeRequest, expanded]);

  const submitSend = async () => {
    const text = draft.trim();
    if (!text || sending || startingConversation || !topic.canQuickSend || !onQuickSend) return;
    setSending(true);
    setLocalError(null);
    try {
      await onQuickSend(text);
      setDraft("");
      setTurnId(null);
    } catch (error) {
      const code = error instanceof Error ? error.message : "TOPIC_SEND_UNAVAILABLE";
      setLocalError(describeDeckError(code).message);
    } finally {
      setSending(false);
    }
  };

  const revokeWindow = async () => {
    peelDx.set(0);
    if (!fedWindowCard || !onRevokeWindowCapture) return;
    try {
      await onRevokeWindowCapture(fedWindowCard.id);
    } catch (error) {
      setLocalError(describeDeckError(error instanceof Error ? error.message : "DECK_COMMAND_FAILED").message);
    }
  };

  const canStartNew = Boolean(onNewConversation && (topic.canStartNew ?? topic.canQuickSend) && !sending);
  const commitTearNewSheet = async () => {
    tearDy.set(0);
    if (!canStartNew || tearPending.current || !onNewConversation) return;
    tearPending.current = true;
    setStartingConversation(true);
    setLocalError(null);
    try {
      await onNewConversation();
      setDraft("");
      setTurnId(null);
      setLeafTurn((value) => value + 1);
      setActiveCarrier(null);
      animateToMode("readingSheet");
    } catch (error) {
      setLocalError(describeDeckError(error instanceof Error ? error.message : "TOPIC_SEND_UNAVAILABLE").message);
    } finally {
      tearPending.current = false;
      setStartingConversation(false);
    }
  };

  const selectedTurn = topic.recentTurns.find((turn) => turn.id === turnId);
  const turns = selectedTurn ? [selectedTurn] : topic.recentTurns;
  const openLeaf = (id: string | null) => {
    if (turnId !== id) {
      setTurnId(id);
      setLeafTurn((value) => value + 1);
    }
    if (mode === "halfOpen") animateToMode("readingSheet");
  };

  const handlePeelDown = (e: PointerEvent<HTMLButtonElement>) => {
    if (!e.isPrimary || e.button !== 0) return;
    e.stopPropagation();
    peelDrag.current = { id: e.pointerId, sx: e.clientX, sy: e.clientY, moved: false };
    e.currentTarget.setPointerCapture(e.pointerId);
  };
  const handlePeelMove = (e: PointerEvent<HTMLButtonElement>) => {
    const drag = peelDrag.current;
    if (!drag || drag.id !== e.pointerId) return;
    const dist = Math.hypot(drag.sx - e.clientX, drag.sy - e.clientY);
    if (dist > 4) drag.moved = true;
    peelDx.set(dist);
    if (shouldRevokeWindowPeel(dist)) {
      peelDrag.current = null;
      void revokeWindow();
    }
  };
  const handlePeelUp = (e: PointerEvent<HTMLButtonElement>) => {
    const drag = peelDrag.current;
    if (!drag || drag.id !== e.pointerId) return;
    const dist = Math.hypot(drag.sx - e.clientX, drag.sy - e.clientY);
    peelDrag.current = null;
    if (!drag.moved && dist <= 6) {
      void revokeWindow();
    } else if (shouldRevokeWindowPeel(dist)) {
      void revokeWindow();
    } else {
      animate(peelDx, 0, { duration: reduced ? 0 : 0.18, ease: motionEase });
    }
  };

  const handleTearDown = (e: PointerEvent<HTMLButtonElement>) => {
    if (!canStartNew || tearPending.current || !e.isPrimary || e.button !== 0) return;
    e.stopPropagation();
    tearDrag.current = { id: e.pointerId, sy: e.clientY };
    e.currentTarget.setPointerCapture(e.pointerId);
  };
  const handleTearMove = (e: PointerEvent<HTMLButtonElement>) => {
    const drag = tearDrag.current;
    if (!drag || drag.id !== e.pointerId) return;
    const dyUp = Math.max(0, drag.sy - e.clientY);
    tearDy.set(dyUp);
    if (shouldTearNewThread(dyUp)) {
      tearDrag.current = null;
      void commitTearNewSheet();
    }
  };
  const handleTearUp = (e: PointerEvent<HTMLButtonElement>) => {
    const drag = tearDrag.current;
    if (!drag || drag.id !== e.pointerId) return;
    const dyUp = Math.max(0, drag.sy - e.clientY);
    tearDrag.current = null;
    if (shouldTearNewThread(dyUp)) {
      void commitTearNewSheet();
    } else {
      animate(tearDy, 0, { duration: reduced ? 0 : 0.18, ease: motionEase });
    }
  };

  const sheetVisible = expanded && (mode === "readingSheet" || mode === "agentWorkspace");
  const showWindowPlate = sheetVisible && windowCapture;
  const statusBanner = errorText ?? localError;

  return (
    <motion.section
      className={`chat-envelope-v deck-prop ${expanded ? "is-expanded" : "is-stack"}`}
      data-chat-envelope-v="true"
      aria-label="桌边私人信笺对话"
    >
      <div
        className="chat-envelope-frame"
        data-hit-region={interactive}
      >
        <div className="chat-envelope-stage">
          {assets.layers.map((layer) => (
            <EnvelopeLayer
              key={layer.file}
              layer={layer}
              progress={progress}
              drawerOpen={drawerOpen}
              windowCapture={windowCapture}
              peelDx={peelDx}
              tearDy={tearDy}
              activeCarrier={activeCarrier}
            />
          ))}

          {/* Fixed-height 3-fold reading viewport overlay (scrollLocked=true) */}
          {interactive && sheetVisible && (
            <motion.div
              className="chat-envelope-reading"
              style={{ ...position(readingViewport), zIndex: 36, opacity: readingOpacity }}
              data-no-drag="true"
            >
              <div className="chat-envelope-fold-top">
                <div className="chat-envelope-fold-meta">
                  <span className="chat-envelope-tag">
                    {selectedTurn ? (selectedTurn.role === "user" ? "你的来信" : "玛修回信") : "当前信笺"}
                  </span>
                  <button
                    type="button"
                    className="chat-envelope-link-btn"
                    onClick={onOpenHostDialogue}
                  >
                    <span>深聊窗</span>
                    <ArrowUpRight size={10} />
                  </button>
                </div>

                <div className="chat-envelope-scroll-pane" tabIndex={0} aria-label="信笺正文">
                  <motion.div
                    key={leafTurn}
                    className="chat-envelope-leaf"
                    initial={reduced || leafTurn === 0 ? false : { rotateY: -62, opacity: 0.45 }}
                    animate={{ rotateY: 0, opacity: 1 }}
                    transition={{ duration: 0.29, ease: motionEase }}
                    style={{ transformPerspective: 500 }}
                  >
                  {isOfflineModel && (
                    <div className="chat-envelope-offline-note">
                      <span>离线阅览</span>
                      {onOpenHostSettings && (
                        <button
                          type="button"
                          className="chat-envelope-link-btn"
                          onClick={() => onOpenHostSettings("settings")}
                        >
                          去配置
                        </button>
                      )}
                    </div>
                  )}
                  {turns.length === 0 ? (
                    <div className="chat-envelope-msg">
                      {isOfflineModel ? "当前信笺没有内容。" : "在新笺上写下第一句。"}
                    </div>
                  ) : (
                    turns.map((turn) => (
                      <div
                        key={turn.id}
                        className={`chat-envelope-turn ${turn.role === "user" ? "is-user" : "is-assistant"}`}
                      >
                        {turn.text}
                      </div>
                    ))
                  )}
                  </motion.div>
                </div>
              </div>

              <div className="chat-envelope-fold-mid">
                {showWindowPlate ? (
                  <div className="chat-envelope-plate-caption">
                    <span>
                      {fedWindowCard
                        ? `和纸贴片 · ${fedWindowCard.title}`
                        : "和纸窗口贴片（拖开右下角 >48px 撤销）"}
                    </span>
                  </div>
                ) : activeCarrier ? (
                  <div className="chat-envelope-carrier-note">
                    {activeCarrier === "file" &&
                      (fedFileCard ? `附件：${fedFileCard.title}` : "硫酸纸文档载体已就绪")}
                    {activeCarrier === "code" && "穿孔卡代码上下文载体"}
                    {activeCarrier === "tool" && "火漆工具回执载体"}
                    {activeCarrier === "image" && "回形针图像/窗图载体"}
                  </div>
                ) : null}
              </div>

              <div className="chat-envelope-fold-bot">
                {!isOfflineModel && (
                  <div className="chat-envelope-compose">
                    <input
                      type="text"
                      className="chat-envelope-input"
                      aria-label="在信笺写一句话"
                      placeholder={topic.isStreaming ? "玛修正在回信…" : "写下一句顺手聊聊…"}
                      value={draft}
                      disabled={sending || startingConversation || topic.isStreaming}
                      onChange={(e) => setDraft(e.target.value)}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" && !e.nativeEvent.isComposing) void submitSend();
                      }}
                    />
                    <button
                      type="button"
                      className="chat-envelope-send-btn"
                      aria-label="寄出信笺"
                      disabled={sending || startingConversation || !draft.trim() || !topic.canQuickSend}
                      onClick={() => void submitSend()}
                    >
                      <Send size={11} />
                    </button>
                  </div>
                )}
              </div>
            </motion.div>
          )}

          {/* Left history drawer cards interactive overlay when drawerOpen */}
          {interactive && expanded && drawerOpen && mode !== "closed" && (
            <div className="chat-envelope-drawer-list" data-no-drag="true" data-hit-region="true">
              <button type="button" className="chat-envelope-drawer-item" onClick={() => openLeaf(null)}>
                本笺
              </button>
              {topic.recentTurns.map((turn, index) => (
                <button
                  key={turn.id}
                  type="button"
                  className={`chat-envelope-drawer-item ${turnId === turn.id ? "is-selected" : ""}`}
                  aria-pressed={turnId === turn.id}
                  aria-label={`翻到第 ${index + 1} 页 · ${turn.role === "user" ? "你的来信" : "玛修回信"}`}
                  onClick={() => openLeaf(turn.id)}
                >
                  <span className="chat-envelope-drawer-title">{turn.text}</span>
                </button>
              ))}
              <button type="button" className="chat-envelope-drawer-item" onClick={onOpenHostDialogue}>
                深聊窗 ↗
              </button>
            </div>
          )}

          {/* Hotspots */}
          {interactive && (
            <>
              <button
                type="button"
                data-no-drag="true"
                className="chat-envelope-hotspot chat-envelope-wax-hit"
                style={position(hotspots.waxSeal)}
                aria-label={expanded ? "合拢私人信封" : "解开火漆印展开私人信笺"}
                aria-expanded={expanded}
                onClick={(e) => {
                  e.stopPropagation();
                  toggleOpen(!expanded);
                }}
              />

              {expanded && (
                <>
                  {mode !== "closed" && (
                    <button
                      type="button"
                      data-no-drag="true"
                      className="chat-envelope-hotspot"
                      style={position(hotspots.drawerHandle)}
                      aria-label={drawerOpen ? "收起往日信笺抽屉" : "拉出往日信笺抽屉"}
                      aria-expanded={drawerOpen}
                      onClick={() => setDrawerOpen((v) => !v)}
                    />
                  )}

                  {showWindowPlate && (
                    <button
                      type="button"
                      data-no-drag="true"
                      className="chat-envelope-hotspot chat-envelope-peel-hit"
                      style={position(hotspots.peelCorner)}
                      aria-label={`拖开右下折耳超过 ${PEEL_REVOKE_PX}px 撤销窗口贴片`}
                      title="拖开或点击撤销窗口贴片"
                      onPointerDown={handlePeelDown}
                      onPointerMove={handlePeelMove}
                      onPointerUp={handlePeelUp}
                      onPointerCancel={() => animate(peelDx, 0, { duration: 0.15 })}
                      onClick={(e) => {
                        if (e.detail === 0) void revokeWindow();
                      }}
                    />
                  )}

                  {sheetVisible && (
                    <button
                      type="button"
                      data-no-drag="true"
                      className="chat-envelope-hotspot chat-envelope-tear-hit"
                      style={position(hotspots.tearStrip)}
                      aria-label={`向上拽拉超过 ${TEAR_NEW_THREAD_PX}px 撕离旧页开启新对话`}
                      title="上拉撕离开启新对话"
                      disabled={!canStartNew || startingConversation}
                      onPointerDown={handleTearDown}
                      onPointerMove={handleTearMove}
                      onPointerUp={handleTearUp}
                      onPointerCancel={() => animate(tearDy, 0, { duration: 0.15 })}
                      onClick={(e) => {
                        if (e.detail === 0) void commitTearNewSheet();
                      }}
                    />
                  )}

                  {CARRIER_META.map((carrier) => (
                    <button
                      key={carrier.key}
                      type="button"
                      data-no-drag="true"
                      className="chat-envelope-hotspot"
                      style={position(carrier.rect)}
                      aria-label={carrier.label}
                      aria-pressed={activeCarrier === carrier.key}
                      onClick={() => {
                        const res = resolveCarrierClick(
                          activeCarrier,
                          carrier.key,
                          progress.get(),
                          windowCapture,
                        );
                        setActiveCarrier(res.nextCarrier);
                        animateToMode(modeForProgress(res.nextProgress));
                      }}
                    />
                  ))}
                </>
              )}
            </>
          )}
        </div>
      </div>

      {interactive && expanded && (
        <div className="chat-envelope-state-dock hit-active" data-hit-region="true">
          {(
            [
              ["closed", "合上"],
              ["readingSheet", "信纸"],
              ["agentWorkspace", "侧袋"],
            ] as const
          ).map(([m, label]) => (
            <button
              key={m}
              type="button"
              className={`chat-envelope-state-pill ${mode === m ? "is-active" : ""}`}
              aria-pressed={mode === m}
              onClick={() => {
                if (m === "closed") toggleOpen(false);
                else animateToMode(m);
              }}
            >
              {label}
            </button>
          ))}
        </div>
      )}

      {statusBanner && (
        <div className="chat-envelope-error hit-active" role="alert" data-hit-region="true">
          {statusBanner}
        </div>
      )}
    </motion.section>
  );
}
