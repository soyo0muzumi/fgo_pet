import React, { useState } from "react";
import { motion } from "motion/react";
import { ArrowUpRight, Check, FileText, Minimize2, Pause, Play, Plus } from "lucide-react";
import { formatClock } from "../deckLogic";
import type { CardDeckItem } from "../types";
import { cardGradientClass } from "./DeckCard";

interface FlipExpandShellProps {
  card: CardDeckItem;
  iconDataUrl?: string | null;
  anchorOffsetX: number;
  screenWatchActive: boolean;
  isOfflineModel: boolean;
  onClose: () => void;
  onFocusToggle: () => void;
  onFocusPreset: (minutes: number) => void;
  onTodoToggleComplete: (id: string) => void;
  onTodoQuickAdd: (title: string) => Promise<void>;
  onScreenToggle: () => void;
  onFedAction?: (cardId: string) => void;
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
  onClose,
  onFocusToggle,
  onFocusPreset,
  onTodoToggleComplete,
  onTodoQuickAdd,
  onScreenToggle,
  onFedAction,
  onOpenHostDialogue,
  onOpenHostTodoWorkspace,
  onOpenHostSettings,
  onLayoutSettled,
}) => {
  const [todoDraft, setTodoDraft] = useState("");
  const [todoError, setTodoError] = useState<string | null>(null);
  const [submitting, setSubmitting] = useState(false);

  const submitQuickAdd = async () => {
    const trimmed = todoDraft.trim();
    if (!trimmed || submitting) return;
    setSubmitting(true);
    setTodoError(null);
    try {
      await onTodoQuickAdd(trimmed);
      setTodoDraft("");
    } catch (error) {
      setTodoError(error instanceof Error ? error.message : "添加失败");
    } finally {
      setSubmitting(false);
    }
  };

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
          {card.kind === "focus" && card.focusDetail && (
            <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%" }}>
              <div
                style={{
                  display: "flex",
                  alignItems: "center",
                  justifyContent: "space-between",
                  padding: "10px 12px",
                  borderRadius: 10,
                  background: "var(--paper-sunk)",
                  border: "1px solid var(--line)",
                }}
              >
                <div>
                  <div style={{ fontSize: "12px", color: "var(--muted)" }}>
                    {card.focusDetail.status}
                  </div>
                  <div
                    style={{
                      fontSize: "26px",
                      fontWeight: 600,
                      fontVariantNumeric: "tabular-nums",
                      marginTop: 2,
                    }}
                  >
                    {formatClock(card.focusDetail.remainingSeconds)}
                  </div>
                </div>
                <button
                  type="button"
                  className="action-chip primary"
                  disabled={!card.focusDetail.canStart && !card.focusDetail.isRunning}
                  onClick={onFocusToggle}
                  style={{ display: "inline-flex", alignItems: "center", gap: 6 }}
                >
                  {card.focusDetail.isRunning ? <Pause size={14} /> : <Play size={14} />}
                  {card.focusDetail.isRunning ? "暂停" : "开始专注"}
                </button>
              </div>

              <div style={{ display: "flex", flexDirection: "column", gap: 6 }}>
                <span style={{ fontSize: "12px", color: "var(--muted)" }}>切换单轮预设时长</span>
                <div style={{ display: "grid", gridTemplateColumns: "repeat(3, 1fr)", gap: 8 }}>
                  {[10, 25, 50].map((mins) => (
                    <button
                      key={mins}
                      type="button"
                      className={`action-chip ${card.focusDetail?.focusMinutes === mins ? "primary" : ""}`}
                      onClick={() => onFocusPreset(mins)}
                    >
                      {mins} 分钟
                    </button>
                  ))}
                </div>
              </div>
            </div>
          )}

          {card.kind === "todo" && (
            <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 8 }}>
              <div style={{ flex: 1, minHeight: 0, overflowY: "auto", display: "flex", flexDirection: "column", gap: 6 }}>
                {(card.todoDetail?.topItems ?? []).length === 0 ? (
                  <div style={{ fontSize: "12px", color: "var(--muted)", padding: "12px 4px" }}>
                    暂无进行中的待办，顺手记一条吧。
                  </div>
                ) : (
                  card.todoDetail!.topItems.map((item) => (
                    <button
                      key={item.id}
                      type="button"
                      onClick={() => {
                        if (item.hasIncompleteSteps) {
                          onOpenHostTodoWorkspace();
                        } else {
                          onTodoToggleComplete(item.id);
                        }
                      }}
                      style={{
                        width: "100%",
                        textAlign: "left",
                        padding: "8px 10px",
                        borderRadius: 9,
                        border: "1px solid var(--line)",
                        background: "var(--paper)",
                        color: "var(--text)",
                        display: "flex",
                        alignItems: "center",
                        justifyContent: "space-between",
                        gap: 8,
                        cursor: "pointer",
                      }}
                    >
                      <span style={{ display: "flex", alignItems: "center", gap: 6, minWidth: 0 }}>
                        <Check size={13} color="var(--primary)" />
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
                      </span>
                      <span style={{ fontSize: "12px", color: "var(--muted)", flexShrink: 0 }}>
                        {item.hasIncompleteSteps ? "含子步骤" : item.meta}
                      </span>
                    </button>
                  ))
                )}
              </div>

              {todoError && (
                <div style={{ fontSize: "12px", color: "var(--danger)" }}>{todoError}</div>
              )}

              <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
                <input
                  className="deck-input"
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
                  className="action-chip primary"
                  disabled={submitting}
                  onClick={() => void submitQuickAdd()}
                  style={{ flexShrink: 0, display: "inline-flex", alignItems: "center", gap: 4 }}
                >
                  <Plus size={13} />
                  添加
                </button>
              </div>

              <button
                type="button"
                className="action-chip"
                onClick={onOpenHostTodoWorkspace}
                style={{ width: "100%", display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 6 }}
              >
                <span>打开完整待办本</span>
                <ArrowUpRight size={13} />
              </button>
            </div>
          )}

          {(card.kind === "topic" || card.kind === "knock") && (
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
                {isOfflineModel
                  ? "当前尚未配置对话模型；专注计时、待办与 Live2D 陪伴均可离线正常使用。"
                  : card.subtitle}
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
                {isOfflineModel && (
                  <button
                    type="button"
                    className="action-chip"
                    onClick={() => onOpenHostSettings("settings")}
                  >
                    去配置
                  </button>
                )}
              </div>
            </div>
          )}

          {(card.kind === "fedFile" || card.kind === "fedWindow") && (
            <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 10 }}>
              <div
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 12,
                  padding: "10px 12px",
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
                      width: 52,
                      height: 52,
                      borderRadius: card.fedDetail?.sourceKind === "image" ? 10 : 6,
                      objectFit: card.fedDetail?.sourceKind === "image" ? "cover" : "contain",
                      flexShrink: 0,
                    }}
                  />
                ) : (
                  <div
                    style={{
                      width: 48,
                      height: 48,
                      borderRadius: 10,
                      display: "flex",
                      alignItems: "center",
                      justifyContent: "center",
                      background: "#ffffff",
                      border: "1px solid var(--line)",
                      flexShrink: 0,
                    }}
                  >
                    <FileText size={22} color="#262033" />
                  </div>
                )}
                <div style={{ minWidth: 0, flex: 1 }}>
                  <div style={{ fontSize: "13px", fontWeight: 700, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>
                    {card.title}
                  </div>
                  <div style={{ fontSize: "12px", color: "var(--muted)", marginTop: 3, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>
                    {card.subtitle}
                  </div>
                  {card.fedDetail?.displayMeta && (
                    <div style={{ fontSize: "11px", color: "var(--muted)", marginTop: 4, fontFamily: "\"Cascadia Mono\", \"Consolas\", monospace" }}>
                      {card.fedDetail.displayMeta}
                    </div>
                  )}
                </div>
              </div>

              <button
                type="button"
                className="action-chip primary"
                onClick={() => (onFedAction ? onFedAction(card.id) : onOpenHostDialogue())}
                style={{ width: "100%", display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 6 }}
              >
                <span>{card.primaryActionLabel}</span>
                <ArrowUpRight size={13} />
              </button>
            </div>
          )}

          {card.kind === "screen" && (
            <div style={{ display: "flex", flexDirection: "column", justifyContent: "space-between", height: "100%", gap: 10 }}>
              <div
                style={{
                  padding: "10px 12px",
                  borderRadius: 10,
                  background: "var(--paper-sunk)",
                  border: "1px solid var(--line)",
                  display: "flex",
                  alignItems: "center",
                  justifyContent: "space-between",
                  gap: 8,
                }}
              >
                <div style={{ minWidth: 0 }}>
                  <div style={{ fontSize: "12px", fontWeight: 600 }}>
                    {screenWatchActive ? "已开启桌面应用概览" : "当前已回避桌面窗口"}
                  </div>
                  <div style={{ fontSize: "12px", color: "var(--muted)", marginTop: 2 }}>
                    {card.screenDetail?.summary ?? "仅在显式授权后感知活动应用"}
                  </div>
                </div>
                <button
                  type="button"
                  className={`action-chip ${screenWatchActive ? "primary" : ""}`}
                  onClick={onScreenToggle}
                >
                  {screenWatchActive ? "暂停" : "开启"}
                </button>
              </div>

              <button
                type="button"
                className="action-chip"
                onClick={() => onOpenHostSettings("settings.awareness")}
                style={{ width: "100%", display: "inline-flex", alignItems: "center", justifyContent: "center", gap: 6 }}
              >
                <span>在设置中管理桌面感知权限</span>
                <ArrowUpRight size={13} />
              </button>
            </div>
          )}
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
            onClick={onClose}
          >
            <Minimize2 size={12} />
          </button>
        </div>
        </motion.div>
      </div>
    </div>
  );
};
