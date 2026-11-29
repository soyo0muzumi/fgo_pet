import React, { useEffect, useState } from "react";
import { motion } from "motion/react";
import {
  ArrowUpRight,
  Check,
  ChevronDown,
  ChevronRight,
  Minimize2,
  Plus,
  Send,
} from "lucide-react";
import {
  describeDeckError,
  describeFedDisclosure,
  describeKnockDisclosure,
  getFedQuickPrompts,
} from "../deckLogic";
import type { CardDeckItem, CardScreenWindowEntry } from "../types";
import { FedFallbackIcon, cardGradientClass } from "./DeckCard";
import { ChatEnvelopeV } from "./ChatEnvelopeV";
import { FocusIv } from "./FocusIv";
import { ExpandedPropShell } from "./PropCard";
import { TodoV } from "./TodoV";
import type { FocusPresetControls } from "../useFocusPreset";

interface FlipExpandShellProps {
  card: CardDeckItem;
  iconDataUrl?: string | null;
  anchorOffsetX: number;
  screenWatchActive: boolean;
  isOfflineModel: boolean;
  fedWindowCard?: CardDeckItem | null;
  fedFileCard?: CardDeckItem | null;
  busyCardId?: string | null;
  actionError?: { cardId: string; code: string; message: string } | null;
  onClearError?: () => void;
  onDismissCard?: (cardId: string) => void;
  onRevokeFedWindow: (cardId: string) => Promise<void>;
  onClose: () => Promise<void>;
  propInitialProgress: number;
  propCloseRequest: number;
  onFocusToggle: () => void;
  onFocusStop?: () => void;
  showFocusCompletion: boolean;
  focusPreset: FocusPresetControls;
  onTodoToggleComplete: (id: string) => Promise<boolean>;
  onTodoToggleStep?: (todoId: string, stepId: string) => void;
  onTodoQuickAdd: (
    title: string,
    options?: { priority?: "high" | "normal"; dueToday?: boolean },
  ) => Promise<void>;
  onTopicQuickSend?: (text: string) => Promise<void>;
  onTopicNewConversation: () => Promise<void>;
  onKnockAction?: (cardId: string) => void;
  onScreenToggle: () => void;
  onScreenConfigure?: (options: {
    applicationsEnabled?: boolean;
    activityContextEnabled?: boolean;
    backgroundEnabled?: boolean;
  }) => void;
  onScreenListWindows?: () => Promise<CardScreenWindowEntry[]>;
  onScreenAllowWindow?: (token: string) => void;
  onScreenClearWindows?: () => void;
  onScreenStartCapture?: () => void;
  onFedAction?: (cardId: string, prompt?: string) => void;
  onOpenHostDialogue: () => void;
  onOpenHostTodoWorkspace: () => void;
  onOpenHostSettings: (target: "settings" | "settings.awareness") => void;
  onLayoutSettled: () => void;
}

export const FlipExpandShell: React.FC<FlipExpandShellProps> = ({
  card,
  iconDataUrl,
  anchorOffsetX,
  screenWatchActive,
  isOfflineModel,
  fedWindowCard = null,
  fedFileCard = null,
  busyCardId,
  actionError,
  onClearError,
  onDismissCard,
  onRevokeFedWindow,
  onClose,
  propInitialProgress,
  propCloseRequest,
  onFocusToggle,
  onFocusStop,
  showFocusCompletion,
  focusPreset,
  onTodoToggleComplete,
  onTodoToggleStep,
  onTodoQuickAdd,
  onTopicQuickSend,
  onTopicNewConversation,
  onKnockAction,
  onScreenToggle,
  onScreenConfigure,
  onScreenListWindows,
  onScreenAllowWindow,
  onScreenClearWindows,
  onScreenStartCapture,
  onFedAction,
  onOpenHostDialogue,
  onOpenHostTodoWorkspace,
  onOpenHostSettings,
  onLayoutSettled,
}) => {
  const [todoDraft, setTodoDraft] = useState("");
  const [todoHighPriority, setTodoHighPriority] = useState(false);
  const [todoDueToday, setTodoDueToday] = useState(false);
  const [expandedTodoId, setExpandedTodoId] = useState<string | null>(null);
  const [todoError, setTodoError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [topicDraft, setTopicDraft] = useState("");
  const [topicSending, setTopicSending] = useState(false);
  const [topicError, setTopicError] = useState<string | null>(null);
  const [fedPrompt, setFedPrompt] = useState("");
  const [windowPickerOpen, setWindowPickerOpen] = useState(false);
  const [windowCandidates, setWindowCandidates] = useState<CardScreenWindowEntry[]>([]);
  const [windowLoading, setWindowLoading] = useState(false);

  useEffect(() => {
    setFedPrompt("");
    setExpandedTodoId(null);
    setTodoError(null);
    setTopicError(null);
    setWindowPickerOpen(false);
    setWindowCandidates([]);
  }, [card.id]);

  const openWindowPicker = async () => {
    if (!onScreenListWindows || windowLoading) return;
    setWindowLoading(true);
    try {
      const list = await onScreenListWindows();
      setWindowCandidates(list);
      setWindowPickerOpen(true);
    } catch {
      setWindowPickerOpen(false);
    } finally {
      setWindowLoading(false);
    }
  };

  const submitQuickAdd = async () => {
    const trimmed = todoDraft.trim();
    if (!trimmed || submitting) return;
    setSubmitting(true);
    setTodoError(null);
    try {
      await onTodoQuickAdd(trimmed, {
        priority: todoHighPriority ? "high" : "normal",
        dueToday: todoDueToday,
      });
      setTodoDraft("");
      setTodoHighPriority(false);
      setTodoDueToday(false);
    } catch (error) {
      const code = error instanceof Error ? error.message : "添加失败";
      setTodoError(describeDeckError(code).message);
    } finally {
      setSubmitting(false);
    }
  };

  const submitTopicSend = async () => {
    const trimmed = topicDraft.trim();
    if (!trimmed || topicSending || !onTopicQuickSend) return;
    setTopicSending(true);
    setTopicError(null);
    try {
      await onTopicQuickSend(trimmed);
      setTopicDraft("");
    } catch (error) {
      const code = error instanceof Error ? error.message : "发送失败";
      setTopicError(describeDeckError(code).message);
    } finally {
      setTopicSending(false);
    }
  };

  if (card.kind === "focus" && card.focusDetail) {
    return (
      <ExpandedPropShell anchorOffsetX={anchorOffsetX}>
        <FocusIv
          expanded
          focus={card.focusDetail}
          busy={busyCardId === card.id}
          errorText={actionError?.cardId === card.id ? actionError.message : null}
          onToggle={onFocusToggle}
          onClose={onClose}
          initialProgress={propInitialProgress}
          closeRequest={propCloseRequest}
          onLayoutSettled={onLayoutSettled}
          onStop={onFocusStop}
          showFocusCompletion={showFocusCompletion}
          preset={focusPreset}
        />
      </ExpandedPropShell>
    );
  }

  if (card.kind === "todo" && card.todoDetail) {
    return (
      <ExpandedPropShell anchorOffsetX={anchorOffsetX}>
        <TodoV
          expanded
          todo={card.todoDetail}
          busy={busyCardId === card.id}
          errorText={actionError?.cardId === card.id ? actionError.message : null}
          onClose={onClose}
          initialProgress={propInitialProgress}
          closeRequest={propCloseRequest}
          onLayoutSettled={onLayoutSettled}
          onToggleComplete={onTodoToggleComplete}
          onToggleStep={onTodoToggleStep}
          onQuickAdd={onTodoQuickAdd}
          onOpenHostTodoWorkspace={onOpenHostTodoWorkspace}
        />
      </ExpandedPropShell>
    );
  }

  if (card.kind === "topic" && card.topicDetail) {
    return (
      <ExpandedPropShell anchorOffsetX={anchorOffsetX}>
        <ChatEnvelopeV
          expanded
          topic={card.topicDetail}
          isOfflineModel={isOfflineModel}
          fedWindowCard={fedWindowCard}
          fedFileCard={fedFileCard}
          errorText={actionError?.cardId === card.id ? actionError.message : null}
          onClose={onClose}
          initialProgress={propInitialProgress}
          closeRequest={propCloseRequest}
          onLayoutSettled={onLayoutSettled}
          onQuickSend={onTopicQuickSend}
          onNewConversation={onTopicNewConversation}
          onRevokeWindowCapture={onRevokeFedWindow}
          onOpenHostDialogue={onOpenHostDialogue}
          onOpenHostSettings={onOpenHostSettings}
        />
      </ExpandedPropShell>
    );
  }

  const clampedExpandOffsetX = Math.max(-80, Math.min(80, anchorOffsetX));

  return (
    <div
      style={{
        position: "absolute",
        inset: 0,
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        pointerEvents: "none",
      }}
    >
      <div
        style={{
          transform: `translateX(${clampedExpandOffsetX}px)`,
          transition: "transform 180ms cubic-bezier(0.22, 1, 0.36, 1)",
          pointerEvents: "none",
        }}
      >
        <motion.div
          layoutId={`card-shell-${card.id}`}
          data-hit-region="true"
          onLayoutAnimationComplete={onLayoutSettled}
          transition={{ type: "spring", stiffness: 250, damping: 27 }}
          className={`expand-shell hit-active ${cardGradientClass(card.kind)}`}
        >
          {/* Persistent Header */}
          <div
            style={{
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              padding: "10px 16px 6px",
              gap: 8,
              color: "var(--card-ink)",
            }}
          >
            <div style={{ display: "flex", alignItems: "baseline", gap: 9, minWidth: 0 }}>
              <span style={{ fontSize: "24px", fontWeight: 300, letterSpacing: "-0.03em", lineHeight: 1 }}>
                {card.indexLabel}
              </span>
              <span
                style={{
                  fontSize: "14px",
                  fontWeight: 700,
                  letterSpacing: "-0.01em",
                  whiteSpace: "nowrap",
                  overflow: "hidden",
                  textOverflow: "ellipsis",
                }}
              >
                {card.title}
              </span>
            </div>
            <span
              className="frosted-pill"
              style={{ fontSize: "11px", fontWeight: 600, padding: "2px 9px", borderRadius: 999 }}
            >
              {card.pill}
            </span>
          </div>

        {/* Inner Content Workspace */}
        <motion.div
          className="expand-inner-pane"
          initial={{ opacity: 0, y: 8 }}
          animate={{ opacity: 1, y: 0 }}
          transition={{ duration: 0.18, delay: 0.08 }}
        >
          {card.kind === "todo" && (
            <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 6 }}>
              <div style={{ flex: 1, minHeight: 0, overflowY: "auto", display: "flex", flexDirection: "column", gap: 5 }}>
                {(card.todoDetail?.topItems ?? []).length === 0 ? (
                  <div style={{ fontSize: "12px", color: "var(--muted)", padding: "10px 4px" }}>
                    暂无进行中的待办，顺手记一条吧。
                  </div>
                ) : (
                  card.todoDetail!.topItems.map((item) => {
                    const steps = item.steps ?? [];
                    const hasSteps = steps.length > 0;
                    const isExpanded = expandedTodoId === item.id;
                    const doneCount = steps.filter((s) => s.isCompleted).length;

                    return (
                      <div key={item.id} style={{ display: "flex", flexDirection: "column", gap: 4 }}>
                        <div
                          style={{
                            width: "100%",
                            padding: "6px 8px",
                            borderRadius: 9,
                            border: "1px solid var(--line)",
                            background: "var(--paper)",
                            color: "var(--text)",
                            display: "flex",
                            alignItems: "center",
                            justifyContent: "space-between",
                            gap: 6,
                          }}
                        >
                          <button
                            type="button"
                            onClick={() => {
                              if (!hasSteps || !item.hasIncompleteSteps) {
                                onTodoToggleComplete(item.id);
                              } else {
                                setExpandedTodoId((prev) => (prev === item.id ? null : item.id));
                              }
                            }}
                            style={{
                              flex: 1,
                              minWidth: 0,
                              background: "transparent",
                              border: "none",
                              padding: 0,
                              color: "inherit",
                              textAlign: "left",
                              display: "flex",
                              alignItems: "center",
                              gap: 6,
                              cursor: "pointer",
                            }}
                          >
                            {!item.hasIncompleteSteps ? (
                              <Check size={13} color="var(--primary)" style={{ flexShrink: 0 }} />
                            ) : isExpanded ? (
                              <ChevronDown size={13} color="var(--muted)" style={{ flexShrink: 0 }} />
                            ) : (
                              <ChevronRight size={13} color="var(--muted)" style={{ flexShrink: 0 }} />
                            )}
                            <span
                              style={{
                                fontSize: "12px",
                                fontWeight: 500,
                                whiteSpace: "nowrap",
                                overflow: "hidden",
                                textOverflow: "ellipsis",
                              }}
                            >
                              {item.title}
                            </span>
                            {item.priority === "high" && (
                              <span
                                className="deck-mini-pill is-high"
                                style={{ padding: "0 5px", fontSize: "10px", flexShrink: 0 }}
                              >
                                高优
                              </span>
                            )}
                          </button>

                          <div style={{ display: "flex", alignItems: "center", gap: 5, flexShrink: 0 }}>
                            {hasSteps && (
                              <button
                                type="button"
                                className="deck-mini-pill"
                                style={{ padding: "1px 6px", fontSize: "10.5px" }}
                                onClick={() => setExpandedTodoId((prev) => (prev === item.id ? null : item.id))}
                              >
                                {doneCount}/{steps.length} 步
                              </button>
                            )}
                            <span
                              style={{
                                fontSize: "11px",
                                color: item.isOverdue ? "var(--danger)" : "var(--muted)",
                                fontWeight: item.isOverdue ? 600 : 400,
                              }}
                            >
                              {item.meta}
                            </span>
                          </div>
                        </div>

                        {hasSteps && isExpanded && (
                          <div style={{ paddingLeft: 14, display: "flex", flexDirection: "column", gap: 3 }}>
                            {steps.map((step) => (
                              <button
                                key={step.id}
                                type="button"
                                className={`deck-step-row ${step.isCompleted ? "is-done" : ""}`}
                                onClick={() => onTodoToggleStep?.(item.id, step.id)}
                              >
                                <Check
                                  size={11}
                                  color={step.isCompleted ? "var(--ok)" : "var(--muted)"}
                                  style={{ opacity: step.isCompleted ? 1 : 0.45, flexShrink: 0 }}
                                />
                                <span
                                  style={{
                                    whiteSpace: "nowrap",
                                    overflow: "hidden",
                                    textOverflow: "ellipsis",
                                  }}
                                >
                                  {step.title}
                                </span>
                              </button>
                            ))}
                          </div>
                        )}
                      </div>
                    );
                  })
                )}
              </div>

              {(todoError || (actionError && actionError.cardId === card.id)) && (
                <div style={{ fontSize: "11.5px", color: "var(--danger)" }}>
                  {todoError ?? actionError?.message}
                </div>
              )}

              <div style={{ display: "flex", alignItems: "center", gap: 5 }}>
                <input
                  className="deck-input"
                  style={{ padding: "5px 8px", flex: 1, minWidth: 0 }}
                  type="text"
                  value={todoDraft}
                  placeholder="快记一条新待办…"
                  onChange={(e) => setTodoDraft(e.target.value)}
                  onKeyDown={(e) => {
                    if (e.key === "Enter") void submitQuickAdd();
                  }}
                />
                <button
                  type="button"
                  className={`deck-mini-pill ${todoHighPriority ? "is-high" : ""}`}
                  onClick={() => setTodoHighPriority((v) => !v)}
                  title="标记为高优先级"
                >
                  高优
                </button>
                <button
                  type="button"
                  className={`deck-mini-pill ${todoDueToday ? "is-selected" : ""}`}
                  onClick={() => setTodoDueToday((v) => !v)}
                  title="设为今日截止"
                >
                  今日
                </button>
                <button
                  type="button"
                  className="action-chip primary"
                  disabled={submitting}
                  onClick={() => void submitQuickAdd()}
                  style={{ flexShrink: 0, padding: "5px 8px", display: "inline-flex", alignItems: "center", gap: 3 }}
                >
                  <Plus size={12} />
                  添加
                </button>
              </div>

              <button
                type="button"
                className="action-chip"
                onClick={onOpenHostTodoWorkspace}
                style={{ width: "100%", padding: "5px 10px", display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 6 }}
              >
                <span>打开完整待办本</span>
                <ArrowUpRight size={13} />
              </button>
            </div>
          )}

          {card.kind === "knock" && (() => {
            const isBusy = busyCardId === card.id;
            const cardError = actionError && actionError.cardId === card.id ? actionError : null;
            return (
              <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 8 }}>
                <div
                  style={{
                    padding: "10px 12px",
                    borderRadius: 10,
                    background: "var(--paper-sunk)",
                    border: "1px solid var(--line)",
                    display: "flex",
                    flexDirection: "column",
                    gap: 4,
                  }}
                >
                  <div style={{ fontSize: "13px", fontWeight: 700, color: "var(--text)" }}>
                    {card.title}
                  </div>
                  <div style={{ fontSize: "12px", color: "var(--muted)", lineHeight: 1.5 }}>
                    {card.subtitle}
                  </div>
                </div>

                {cardError ? (
                  <div className="deck-feedback-banner is-error">{cardError.message}</div>
                ) : (
                  <div className="deck-feedback-banner">
                    <span>{describeKnockDisclosure(card)}</span>
                  </div>
                )}

                <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
                  <button
                    type="button"
                    disabled={isBusy}
                    className="action-chip primary"
                    onClick={() => (onKnockAction ? onKnockAction(card.id) : onOpenHostDialogue())}
                    style={{ flex: 1, display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 6 }}
                  >
                    <span>{isBusy ? "处理中…" : card.primaryActionLabel}</span>
                    {!isBusy && <ArrowUpRight size={13} />}
                  </button>
                  {onDismissCard && (
                    <button
                      type="button"
                      disabled={isBusy}
                      className="action-chip"
                      onClick={() => onDismissCard(card.id)}
                    >
                      移除提醒
                    </button>
                  )}
                </div>
              </div>
            );
          })()}

          {card.kind === "topic" && (() => {
            const td = card.topicDetail;
            const turns = td?.recentTurns ?? [];

            if (isOfflineModel) {
              return (
                <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 10 }}>
                  <div
                    style={{
                      padding: "10px 12px",
                      borderRadius: 10,
                      background: "var(--paper-sunk)",
                      border: "1px solid var(--line)",
                      fontSize: "12px",
                      lineHeight: 1.55,
                    }}
                  >
                    当前尚未配置对话模型；专注计时、待办与 Live2D 陪伴均可离线正常使用。
                  </div>

                  <div style={{ display: "flex", alignItems: "center", gap: 8 }}>
                    <button
                      type="button"
                      className="action-chip primary"
                      onClick={onOpenHostDialogue}
                      style={{ flex: 1, display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 6 }}
                    >
                      <span>进入完整多轮对话</span>
                      <ArrowUpRight size={13} />
                    </button>
                    <button
                      type="button"
                      className="action-chip"
                      onClick={() => onOpenHostSettings("settings")}
                    >
                      去配置
                    </button>
                  </div>
                </div>
              );
            }

            return (
              <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 6 }}>
                <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 6 }}>
                  <span style={{ fontSize: "11px", color: "var(--muted)", whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>
                    {td?.modelLabel ?? "已连接"}
                    {td?.statusText ? ` · ${td.statusText}` : ""}
                  </span>
                  <button
                    type="button"
                    className="deck-mini-pill"
                    onClick={onOpenHostDialogue}
                    style={{ display: "inline-flex", alignItems: "center", gap: 3, flexShrink: 0 }}
                  >
                    <span>深聊窗</span>
                    <ArrowUpRight size={11} />
                  </button>
                </div>

                <div style={{ flex: 1, minHeight: 0, overflowY: "auto", display: "flex", flexDirection: "column", gap: 5, paddingRight: 2 }}>
                  {turns.length === 0 ? (
                    <div
                      style={{
                        padding: "8px 10px",
                        borderRadius: 9,
                        background: "var(--paper-sunk)",
                        border: "1px solid var(--line)",
                        fontSize: "12px",
                        color: "var(--muted)",
                        lineHeight: 1.45,
                      }}
                    >
                      {card.subtitle}
                    </div>
                  ) : (
                    turns.map((turn) => (
                      <div
                        key={turn.id}
                        className={`deck-topic-bubble ${turn.role === "user" ? "is-user" : "is-assistant"}`}
                      >
                        {turn.text}
                      </div>
                    ))
                  )}
                </div>

                {(topicError || (actionError && actionError.cardId === card.id)) && (
                  <div style={{ fontSize: "11px", color: "var(--danger)" }}>
                    {topicError ?? actionError?.message}
                  </div>
                )}

                <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
                  <input
                    className="deck-input"
                    style={{ padding: "5px 8px", flex: 1, minWidth: 0 }}
                    type="text"
                    value={topicDraft}
                    disabled={topicSending || Boolean(td?.isStreaming)}
                    placeholder={td?.isStreaming ? "玛修正在回复…" : "桌边顺手聊一句…"}
                    onChange={(e) => setTopicDraft(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter") void submitTopicSend();
                    }}
                  />
                  <button
                    type="button"
                    className="action-chip primary"
                    disabled={topicSending || !topicDraft.trim() || !td?.canQuickSend}
                    onClick={() => void submitTopicSend()}
                    style={{ flexShrink: 0, padding: "5px 10px", display: "inline-flex", alignItems: "center", gap: 4 }}
                  >
                    <Send size={12} />
                    发送
                  </button>
                </div>
              </div>
            );
          })()}

          {(card.kind === "fedFile" || card.kind === "fedWindow") && (() => {
            const isBusy = busyCardId === card.id;
            const cardError = actionError && actionError.cardId === card.id ? actionError : null;
            const feedback = cardError ? describeDeckError(cardError.code) : null;
            const disclosure = describeFedDisclosure(card);
            const quickPrompts = getFedQuickPrompts(card);
            const busyLabel = card.kind === "fedWindow" ? "正在读取窗口…" : "正在挂载文件…";

            return (
              <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 6 }}>
                <div
                  style={{
                    display: "flex",
                    alignItems: "center",
                    gap: 10,
                    padding: "7px 9px",
                    borderRadius: 10,
                    background: "var(--paper-sunk)",
                    border: "1px solid var(--line)",
                  }}
                >
                  {iconDataUrl ? (
                    <img
                      src={iconDataUrl}
                      alt=""
                      draggable={false}
                      style={{
                        width: 38,
                        height: 38,
                        borderRadius: card.fedDetail?.sourceKind === "image" ? 8 : 6,
                        objectFit: card.fedDetail?.sourceKind === "image" ? "cover" : "contain",
                        flexShrink: 0,
                      }}
                    />
                  ) : (
                    <div
                      style={{
                        width: 38,
                        height: 38,
                        borderRadius: 8,
                        display: "flex",
                        alignItems: "center",
                        justifyContent: "center",
                        background: "#ffffff",
                        border: "1px solid var(--line)",
                        flexShrink: 0,
                      }}
                    >
                      <FedFallbackIcon card={card} size={20} />
                    </div>
                  )}
                  <div style={{ minWidth: 0, flex: 1 }}>
                    <div style={{ fontSize: "12.5px", fontWeight: 700, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>
                      {card.title}
                    </div>
                    <div style={{ fontSize: "11px", color: "var(--muted)", marginTop: 1, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>
                      {card.fedDetail?.previewSnippet ?? card.subtitle}
                    </div>
                    {card.fedDetail?.displayMeta && (
                      <div style={{ fontSize: "10.5px", color: "var(--muted)", marginTop: 1, fontFamily: "\"Cascadia Mono\", \"Consolas\", monospace" }}>
                        {card.fedDetail.displayMeta}
                      </div>
                    )}
                  </div>
                </div>

                {cardError ? (
                  <div className="deck-feedback-banner is-error">
                    <span>{cardError.message}</span>
                    {feedback?.canOpenSettings && (
                      <button
                        type="button"
                        className="deck-inline-link"
                        onClick={() => {
                          onClearError?.();
                          onOpenHostSettings("settings");
                        }}
                      >
                        前往设置
                      </button>
                    )}
                  </div>
                ) : quickPrompts.length > 0 ? (
                  <div style={{ display: "flex", flexDirection: "column", gap: 5 }}>
                    <div style={{ display: "flex", alignItems: "center", gap: 5, flexWrap: "nowrap", overflow: "hidden" }}>
                      {quickPrompts.map((promptText) => (
                        <button
                          key={promptText}
                          type="button"
                          className={`deck-mini-pill ${fedPrompt === promptText ? "is-selected" : ""}`}
                          onClick={() => setFedPrompt((prev) => (prev === promptText ? "" : promptText))}
                        >
                          {promptText}
                        </button>
                      ))}
                    </div>
                    <input
                      className="deck-input"
                      style={{ padding: "5px 8px" }}
                      type="text"
                      value={fedPrompt}
                      placeholder="可选：补充想带进对话的问题…"
                      onChange={(e) => setFedPrompt(e.target.value)}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" && !isBusy) {
                          onClearError?.();
                          if (onFedAction) onFedAction(card.id, fedPrompt.trim() || undefined);
                          else onOpenHostDialogue();
                        }
                      }}
                    />
                  </div>
                ) : (
                  <div className="deck-feedback-banner">
                    <span>{disclosure}</span>
                  </div>
                )}

                <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
                  <button
                    type="button"
                    disabled={isBusy}
                    className="action-chip primary"
                    onClick={() => {
                      onClearError?.();
                      if (onFedAction) onFedAction(card.id, fedPrompt.trim() || undefined);
                      else onOpenHostDialogue();
                    }}
                    style={{
                      flex: 1,
                      minWidth: 0,
                      padding: "6px 8px",
                      display: "inline-flex",
                      alignItems: "center",
                      justifyContent: "center",
                      gap: 4,
                      whiteSpace: "nowrap",
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                    }}
                  >
                    <span>{isBusy ? busyLabel : card.primaryActionLabel}</span>
                    {!isBusy && <ArrowUpRight size={13} style={{ flexShrink: 0 }} />}
                  </button>
                  <button
                    type="button"
                    className="action-chip"
                    disabled={isBusy}
                    style={{ flexShrink: 0, padding: "6px 9px", whiteSpace: "nowrap" }}
                    onClick={() => {
                      onClearError?.();
                      onOpenHostDialogue();
                    }}
                  >
                    打开对话
                  </button>
                  {onDismissCard && (
                    <button
                      type="button"
                      className="action-chip"
                      disabled={isBusy}
                      style={{ flexShrink: 0, padding: "6px 9px", whiteSpace: "nowrap" }}
                      onClick={() => {
                        onClearError?.();
                        onDismissCard(card.id);
                      }}
                    >
                      移除此卡
                    </button>
                  )}
                </div>
              </div>
            );
          })()}

          {card.kind === "screen" && (() => {
            const sd = card.screenDetail;
            const appsOn = sd?.applicationsEnabled ?? screenWatchActive;
            const activityOn = sd?.activityContextEnabled ?? true;
            const bgOn = sd?.backgroundEnabled ?? false;
            const used = sd?.requestsUsed ?? 0;
            const limit = sd?.dailyRequestLimit ?? 6;
            const allowedWindows = sd?.allowedWindows ?? [];

            if (windowPickerOpen) {
              return (
                <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 6 }}>
                  <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 6 }}>
                    <span style={{ fontSize: "12px", fontWeight: 600 }}>选择一个伴看窗口</span>
                    <div style={{ display: "flex", alignItems: "center", gap: 5 }}>
                      <button
                        type="button"
                        className="deck-mini-pill"
                        disabled={windowLoading}
                        onClick={() => void openWindowPicker()}
                      >
                        {windowLoading ? "刷新中…" : "刷新"}
                      </button>
                      <button
                        type="button"
                        className="deck-mini-pill"
                        onClick={() => setWindowPickerOpen(false)}
                      >
                        返回
                      </button>
                    </div>
                  </div>

                  <div style={{ flex: 1, minHeight: 0, overflowY: "auto", display: "flex", flexDirection: "column", gap: 4 }}>
                    {windowCandidates.length === 0 ? (
                      <div style={{ fontSize: "12px", color: "var(--muted)", padding: "12px 4px" }}>
                        未检测到可伴看的可见窗口。
                      </div>
                    ) : (
                      windowCandidates.map((win) => (
                        <button
                          key={win.token}
                          type="button"
                          className="deck-step-row"
                          style={{ justifyContent: "space-between", padding: "6px 8px" }}
                          onClick={() => {
                            onScreenAllowWindow?.(win.token);
                            setWindowPickerOpen(false);
                          }}
                        >
                          <span style={{ whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis", fontWeight: 500 }}>
                            {win.title}
                          </span>
                          <span style={{ fontSize: "10.5px", color: "var(--muted)", flexShrink: 0 }}>
                            {win.application}
                          </span>
                        </button>
                      ))
                    )}
                  </div>
                </div>
              );
            }

            return (
              <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 6 }}>
                <div style={{ flex: 1, minHeight: 0, overflowY: "auto", display: "flex", flexDirection: "column", gap: 5 }}>
                  <div className="deck-toggle-row">
                    <div style={{ minWidth: 0 }}>
                      <div style={{ fontSize: "12px", fontWeight: 600 }}>活动应用概览</div>
                      <div style={{ fontSize: "10.5px", color: "var(--muted)" }}>
                        {sd?.modelApprovalCurrent ? "仅在允许后感知白名单应用标题" : "需先在设置授权模型路线"}
                      </div>
                    </div>
                    <button
                      type="button"
                      className={`deck-switch-btn ${appsOn ? "is-on" : ""}`}
                      onClick={() =>
                        onScreenConfigure
                          ? onScreenConfigure({ applicationsEnabled: !appsOn })
                          : onScreenToggle()
                      }
                    >
                      {appsOn ? "已开启" : "已回避"}
                    </button>
                  </div>

                  <div className="deck-toggle-row">
                    <div style={{ minWidth: 0 }}>
                      <div style={{ fontSize: "12px", fontWeight: 600 }}>专注与待办上下文</div>
                      <div style={{ fontSize: "10.5px", color: "var(--muted)" }}>本地节律与待办概览参与陪伴判断</div>
                    </div>
                    <button
                      type="button"
                      className={`deck-switch-btn ${activityOn ? "is-on" : ""}`}
                      onClick={() =>
                        onScreenConfigure
                          ? onScreenConfigure({ activityContextEnabled: !activityOn })
                          : onOpenHostSettings("settings.awareness")
                      }
                    >
                      {activityOn ? "已开启" : "已关闭"}
                    </button>
                  </div>

                  <div className="deck-toggle-row">
                    <div style={{ minWidth: 0 }}>
                      <div style={{ fontSize: "12px", fontWeight: 600 }}>
                        后台主动陪伴（{used}/{limit}）
                      </div>
                      <div style={{ fontSize: "10.5px", color: "var(--muted)" }}>按日额度克制触发情境判断</div>
                    </div>
                    <button
                      type="button"
                      className={`deck-switch-btn ${bgOn ? "is-on" : ""}`}
                      onClick={() =>
                        onScreenConfigure
                          ? onScreenConfigure({ backgroundEnabled: !bgOn })
                          : onOpenHostSettings("settings.awareness")
                      }
                    >
                      {bgOn ? "已开启" : "已暂停"}
                    </button>
                  </div>

                  {allowedWindows.length > 0 && (
                    <div className="deck-toggle-row" style={{ background: "var(--paper)" }}>
                      <span style={{ fontSize: "11px", color: "var(--muted)", whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>
                        已绑定窗口：{allowedWindows[0].title}
                      </span>
                      {onScreenClearWindows && (
                        <button
                          type="button"
                          className="deck-mini-pill"
                          onClick={onScreenClearWindows}
                        >
                          撤销窗口
                        </button>
                      )}
                    </div>
                  )}
                </div>

                {actionError && actionError.cardId === card.id && (
                  <div className="deck-feedback-banner is-error">{actionError.message}</div>
                )}

                <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
                  {onScreenStartCapture && (
                    <button
                      type="button"
                      className="action-chip"
                      title="框选屏幕局部并拖给玛修 (Alt+Shift+S)"
                      onClick={onScreenStartCapture}
                      style={{ flexShrink: 0, padding: "5px 8px", whiteSpace: "nowrap" }}
                    >
                      框选截图
                    </button>
                  )}
                  {onScreenListWindows && (
                    <button
                      type="button"
                      className="action-chip"
                      disabled={windowLoading}
                      onClick={() => void openWindowPicker()}
                      style={{ flex: 1, padding: "5px 8px", whiteSpace: "nowrap" }}
                    >
                      {windowLoading ? "加载窗口…" : "选择伴看窗口"}
                    </button>
                  )}
                  <button
                    type="button"
                    className="action-chip"
                    onClick={() => onOpenHostSettings("settings.awareness")}
                    style={{ flex: 1, padding: "5px 8px", display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 4, whiteSpace: "nowrap" }}
                  >
                    <span>感知设置</span>
                    <ArrowUpRight size={13} />
                  </button>
                </div>
              </div>
            );
          })()}
        </motion.div>

        {/* Bottom-Right Anchor Collapse ⤡ */}
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "0 14px 9px",
            color: "var(--card-sub)",
          }}
        >
          <span style={{ fontSize: "11.5px", fontWeight: 500 }}>Esc 或点右下角收拢</span>
          <button
            type="button"
            className="corner-btn frosted-pill"
            title="收拢回卡堆 (Esc)"
            aria-label="收拢回卡堆"
            onClick={() => { void onClose().catch(() => {}); }}
          >
            <Minimize2 size={12} />
          </button>
        </div>
        </motion.div>
      </div>
    </div>
  );
};
