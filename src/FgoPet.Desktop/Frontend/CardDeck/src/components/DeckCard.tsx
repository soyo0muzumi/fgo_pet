import React from "react";
import {
  AppWindow,
  Bell,
  Check,
  Eye,
  EyeOff,
  FileText,
  Folder,
  Image as ImageIcon,
  Link2,
  Maximize2,
  MessageCircle,
  Pause,
  Play,
  Sparkles,
} from "lucide-react";
import type { CardDeckItem } from "../types";
import type { FocusPresetControls } from "../useFocusPreset";
import { ChatEnvelopeV } from "./ChatEnvelopeV";
import { FocusIv } from "./FocusIv";
import { TodoV } from "./TodoV";

export function cardGradientClass(kind: CardDeckItem["kind"]): string {
  switch (kind) {
    case "focus":
      return "grad-focus";
    case "todo":
      return "grad-todo";
    case "topic":
    case "knock":
      return "grad-topic";
    case "screen":
      return "grad-screen";
    case "fedFile":
    case "fedWindow":
      return "grad-fed";
  }
}

function accentShellClass(accentToken?: string | null): string {
  switch (accentToken) {
    case "rose":
      return "shell-rose";
    case "amber":
      return "shell-amber";
    case "emerald":
      return "shell-emerald";
    case "violet":
      return "shell-violet";
    default:
      return "shell-cobalt";
  }
}

export function FedFallbackIcon({ card, size = 38 }: { card: CardDeckItem; size?: number }) {
  if (card.kind === "fedWindow") {
    return <AppWindow size={size} color="#262033" />;
  }
  if (card.fedDetail?.sourceKind === "folder") {
    return <Folder size={size} color="#6e4500" />;
  }
  if (card.fedDetail?.sourceKind === "image") {
    return <ImageIcon size={size} color="#47257d" />;
  }
  if (card.fedDetail?.sourceKind === "url") {
    return <Link2 size={size} color="#27378a" />;
  }
  return <FileText size={size} color="#27378a" />;
}

function MedallionGlyph({ card }: { card: CardDeckItem }) {
  switch (card.kind) {
    case "focus":
      return card.primaryActive ? <Pause size={19} /> : <Play size={19} style={{ marginLeft: 2 }} />;
    case "todo":
      return <Check size={19} strokeWidth={2.4} />;
    case "topic":
      return <MessageCircle size={18} />;
    case "knock":
      return <Bell size={18} />;
    case "screen":
      return card.primaryActive ? <Eye size={18} /> : <EyeOff size={18} />;
    case "fedFile":
    case "fedWindow":
      return <Sparkles size={18} />;
  }
}

interface DeckCardProps {
  card: CardDeckItem;
  iconDataUrl?: string | null;
  busy?: boolean;
  interactive?: boolean;
  errorText?: string | null;
  isOfflineModel?: boolean;
  fedWindowCard?: CardDeckItem | null;
  fedFileCard?: CardDeckItem | null;
  onPrimaryAction: (card: CardDeckItem) => void;
  onExpand: (card: CardDeckItem, progress?: number) => Promise<void>;
  onFocusStop: () => void;
  onTodoToggleComplete?: (id: string) => Promise<boolean>;
  onOpenHostDialogue?: () => void;
  showFocusCompletion: boolean;
  focusPreset: FocusPresetControls;
  onLayoutSettled: () => void;
}

export const DeckCard: React.FC<DeckCardProps> = ({
  card,
  iconDataUrl,
  busy = false,
  interactive = true,
  errorText,
  isOfflineModel = true,
  fedWindowCard = null,
  fedFileCard = null,
  onPrimaryAction,
  onExpand,
  onFocusStop,
  onTodoToggleComplete,
  onOpenHostDialogue,
  showFocusCompletion,
  focusPreset,
  onLayoutSettled,
}) => {
  const isIconShell = Boolean(card.visualShell?.preferBlurTextPane);

  if (card.kind === "focus" && card.focusDetail) {
    return (
      <FocusIv
        focus={card.focusDetail}
        interactive={interactive}
        busy={busy}
        errorText={errorText}
        onToggle={() => onPrimaryAction(card)}
        onOpen={(progress) => onExpand(card, progress)}
        onStop={onFocusStop}
        showFocusCompletion={showFocusCompletion}
        preset={focusPreset}
        onLayoutSettled={onLayoutSettled}
      />
    );
  }

  if (card.kind === "todo" && card.todoDetail) {
    return (
      <TodoV
        todo={card.todoDetail}
        interactive={interactive}
        busy={busy}
        errorText={errorText}
        onOpen={(progress) => onExpand(card, progress)}
        onToggleComplete={onTodoToggleComplete}
        onLayoutSettled={onLayoutSettled}
      />
    );
  }

  if (card.kind === "topic" && card.topicDetail) {
    return (
      <ChatEnvelopeV
        topic={card.topicDetail}
        isOfflineModel={isOfflineModel}
        fedWindowCard={fedWindowCard}
        fedFileCard={fedFileCard}
        interactive={interactive}
        errorText={errorText}
        onOpen={(progress) => onExpand(card, progress)}
        onOpenHostDialogue={onOpenHostDialogue}
        onLayoutSettled={onLayoutSettled}
      />
    );
  }

  if (isIconShell) {
    const topMeta = card.fedDetail?.displayMeta;
    const showTopMeta = Boolean(topMeta && topMeta !== card.pill);
    const busyLabel = card.kind === "fedWindow" ? "读取中…" : "挂载中…";

    return (
      <div
        className={`deck-card icon-shell-card ${accentShellClass(card.visualShell?.accentToken)}`}
        style={{ padding: 0 }}
      >
        {showTopMeta && (
          <span
            className="frosted-pill"
            style={{
              position: "absolute",
              top: 11,
              left: 12,
              zIndex: 4,
              fontSize: "10.5px",
              fontWeight: 600,
              fontFamily: "\"Cascadia Mono\", \"Consolas\", monospace",
              padding: "2px 7px",
              borderRadius: "999px",
              maxWidth: 74,
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
              pointerEvents: "none",
            }}
          >
            {topMeta}
          </span>
        )}
        <span
          className="frosted-pill"
          style={{
            position: "absolute",
            top: 11,
            right: 12,
            zIndex: 4,
            fontSize: "11px",
            fontWeight: 600,
            padding: "2px 9px",
            borderRadius: "999px",
            maxWidth: 68,
            whiteSpace: "nowrap",
            overflow: "hidden",
            textOverflow: "ellipsis",
            pointerEvents: "none",
          }}
        >
          {card.pill}
        </span>

        {/* Upper Transparent Shell Hero (Windows native icon or image thumbnail) */}
        <div className="icon-shell-hero-wrap">
          {iconDataUrl ? (
            <img
              src={iconDataUrl}
              alt=""
              draggable={false}
              className={
                card.fedDetail?.sourceKind === "image"
                  ? "icon-shell-hero icon-shell-thumb"
                  : "icon-shell-hero"
              }
              style={
                card.fedDetail?.sourceKind === "image"
                  ? undefined
                  : {
                      width: 92,
                      height: 92,
                      objectFit: "contain",
                      filter: "drop-shadow(0 10px 18px rgba(10, 12, 24, 0.24))",
                    }
              }
            />
          ) : (
            <div
              className="icon-shell-hero"
              style={{
                width: 82,
                height: 82,
                borderRadius: 20,
                display: "flex",
                alignItems: "center",
                justifyContent: "center",
                background: "rgba(255, 255, 255, 0.78)",
                border: "1px solid rgba(255, 255, 255, 0.94)",
                boxShadow: "0 10px 20px rgba(10, 12, 24, 0.14)",
              }}
            >
              <FedFallbackIcon card={card} />
            </div>
          )}
        </div>

        {/* Lower Frosted Blur Text Pane */}
        <div className="icon-shell-frost" style={{ marginTop: "auto" }}>
          <div style={{ minWidth: 0 }}>
            <div
              style={{
                fontSize: "13.5px",
                fontWeight: 700,
                color: "#19181f",
                whiteSpace: "nowrap",
                overflow: "hidden",
                textOverflow: "ellipsis",
              }}
            >
              {card.title}
            </div>
            {errorText ? (
              <div className="deck-card-error-text" title={errorText}>
                {errorText}
              </div>
            ) : (
              <div
                style={{
                  fontSize: "11.5px",
                  color: "rgba(25, 24, 31, 0.74)",
                  marginTop: 2,
                  whiteSpace: "nowrap",
                  overflow: "hidden",
                  textOverflow: "ellipsis",
                }}
              >
                {card.subtitle}
              </div>
            )}
          </div>

          <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
            <button
              type="button"
              data-no-drag="true"
              disabled={busy}
              className="action-chip primary"
              style={{
                flex: 1,
                minWidth: 0,
                padding: "5px 8px",
                fontSize: "11px",
                whiteSpace: "nowrap",
                overflow: "hidden",
                textOverflow: "ellipsis",
              }}
              onClick={(e) => {
                e.stopPropagation();
                onPrimaryAction(card);
              }}
            >
              {busy ? busyLabel : card.primaryActionLabel}
            </button>
            {card.canExpand && (
              <button
                type="button"
                data-no-drag="true"
                className="corner-btn frosted-pill"
                aria-label={`展开 ${card.title}`}
                onClick={(e) => {
                  e.stopPropagation();
                  onExpand(card);
                }}
              >
                <Maximize2 size={12} />
              </button>
            )}
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className={`deck-card ${cardGradientClass(card.kind)}`} style={{ padding: "10px 12px" }}>
      {/* Top Row: Large Light Editorial Index + Frosted Pill */}
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", gap: 6 }}>
        <span
          style={{
            fontSize: "28px",
            fontWeight: 300,
            letterSpacing: "-0.04em",
            lineHeight: 0.92,
            color: "var(--card-ink)",
          }}
        >
          {card.indexLabel}
        </span>
        <span
          className="frosted-pill"
          style={{
            fontSize: "11px",
            fontWeight: 600,
            padding: "2px 9px",
            borderRadius: "999px",
            maxWidth: 94,
            whiteSpace: "nowrap",
            overflow: "hidden",
            textOverflow: "ellipsis",
          }}
        >
          {card.pill}
        </span>
      </div>

      {/* Center: Tactile Dark Matte Circular Action Medallion */}
      <div style={{ display: "flex", alignItems: "center", justifyContent: "center", margin: "auto 0" }}>
        <button
          type="button"
          data-no-drag="true"
          disabled={busy}
          className={`medallion-btn ${card.primaryActive ? "is-active" : ""}`}
          title={card.primaryActionLabel}
          aria-label={card.primaryActionLabel}
          onClick={(e) => {
            e.stopPropagation();
            onPrimaryAction(card);
          }}
        >
          <MedallionGlyph card={card} />
        </button>
      </div>

      {/* Bottom Row: Bold Editorial Title + Subtitle + Corner Expand ⤢ */}
      <div style={{ display: "flex", alignItems: "flex-end", justifyContent: "space-between", gap: 6 }}>
        <div style={{ minWidth: 0, flex: 1 }}>
          <div
            style={{
              fontSize: "17px",
              fontWeight: 700,
              letterSpacing: "-0.02em",
              lineHeight: 1.15,
              color: "var(--card-ink)",
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
          >
            {card.title}
          </div>
          <div
            style={{
              fontSize: "11.5px",
              fontWeight: errorText ? 600 : 500,
              color: errorText ? "var(--card-ink)" : "var(--card-sub)",
              marginTop: 3,
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
            title={errorText ?? undefined}
          >
            {errorText ?? card.subtitle}
          </div>
        </div>
        {card.canExpand && (
          <button
            type="button"
            data-no-drag="true"
            className="corner-btn frosted-pill"
            title="展开"
            aria-label={`展开 ${card.title}`}
            onClick={(e) => {
              e.stopPropagation();
              onExpand(card);
            }}
          >
            <Maximize2 size={12} />
          </button>
        )}
      </div>
    </div>
  );
};
