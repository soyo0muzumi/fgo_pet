import React from "react";
import {
  AppWindow,
  Check,
  Eye,
  EyeOff,
  FileText,
  Folder,
  Image as ImageIcon,
  Maximize2,
  MessageCircle,
  Pause,
  Play,
  Sparkles,
} from "lucide-react";
import type { CardDeckItem } from "../types";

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

function FedFallbackIcon({ card }: { card: CardDeckItem }) {
  if (card.kind === "fedWindow") {
    return <AppWindow size={38} color="#262033" />;
  }
  if (card.fedDetail?.sourceKind === "folder") {
    return <Folder size={38} color="#6e4500" />;
  }
  if (card.fedDetail?.sourceKind === "image") {
    return <ImageIcon size={38} color="#47257d" />;
  }
  return <FileText size={38} color="#27378a" />;
}

function MedallionGlyph({ card }: { card: CardDeckItem }) {
  switch (card.kind) {
    case "focus":
      return card.primaryActive ? <Pause size={19} /> : <Play size={19} style={{ marginLeft: 2 }} />;
    case "todo":
      return <Check size={19} strokeWidth={2.4} />;
    case "topic":
    case "knock":
      return <MessageCircle size={18} />;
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
  onPrimaryAction: (card: CardDeckItem) => void;
  onExpand: (card: CardDeckItem) => void;
}

export const DeckCard: React.FC<DeckCardProps> = ({
  card,
  iconDataUrl,
  onPrimaryAction,
  onExpand,
}) => {
  const isIconShell = Boolean(card.visualShell?.preferBlurTextPane);

  if (isIconShell) {
    return (
      <div
        className={`deck-card icon-shell-card ${accentShellClass(card.visualShell?.accentToken)}`}
        style={{ padding: 0 }}
      >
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
            maxWidth: 88,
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
          </div>

          <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: 6 }}>
            <span
              style={{
                flex: 1,
                minWidth: 0,
                fontSize: "11px",
                fontFamily: "\"Cascadia Mono\", \"Consolas\", monospace",
                color: "rgba(25, 24, 31, 0.64)",
                whiteSpace: "nowrap",
                overflow: "hidden",
                textOverflow: "ellipsis",
              }}
            >
              {card.fedDetail?.displayMeta ?? card.pill}
            </span>
            <div style={{ display: "flex", alignItems: "center", gap: 5, flexShrink: 0 }}>
              <button
                type="button"
                data-no-drag="true"
                className="action-chip primary"
                style={{ padding: "5px 9px", fontSize: "11px", whiteSpace: "nowrap" }}
                onClick={(e) => {
                  e.stopPropagation();
                  onPrimaryAction(card);
                }}
              >
                {card.primaryActionLabel}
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
      </div>
    );
  }

  return (
    <div className={`deck-card ${cardGradientClass(card.kind)}`} style={{ padding: "14px 14px 13px" }}>
      {/* Top Row: Large Light Editorial Index + Frosted Pill */}
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", gap: 6 }}>
        <span
          style={{
            fontSize: "38px",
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
              fontWeight: 500,
              color: "var(--card-sub)",
              marginTop: 3,
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
          >
            {card.subtitle}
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
