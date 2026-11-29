import { useRef, useState, type PointerEvent } from "react";
import {
  ENVELOPE_PEEL_REVOKE_PX,
  ENVELOPE_TEAR_NEW_PX,
  shouldRevokeAttachmentByPeel,
  shouldStartNewThreadByTear,
  summarizeEnvelopeCarriers,
  type ChatCarrierKind,
} from "./chatEnvelopeGestures";
import type { ContextChip, ToolCall } from "./domain";
import "./chat-envelope-chrome.css";

interface EnvelopeTearBarProps {
  canNewConversation: boolean;
  hasImage: boolean;
  contextChips: readonly ContextChip[];
  hasWorkspace: boolean;
  toolCalls?: readonly ToolCall[];
  onNewConversation: () => void;
  onOpenHistory: () => void;
  onCarrierClick: (kind: ChatCarrierKind) => void;
}

export function EnvelopeTearBar({
  canNewConversation,
  hasImage,
  contextChips,
  hasWorkspace,
  toolCalls,
  onNewConversation,
  onOpenHistory,
  onCarrierClick,
}: EnvelopeTearBarProps) {
  const [pullY, setPullY] = useState(0);
  const drag = useRef<{ id: number; startY: number } | null>(null);
  const carriers = summarizeEnvelopeCarriers({
    hasImage,
    contextChips,
    hasWorkspace,
    toolCalls,
  });

  const onTearDown = (e: PointerEvent<HTMLButtonElement>) => {
    if (!canNewConversation || !e.isPrimary || e.button !== 0) return;
    drag.current = { id: e.pointerId, startY: e.clientY };
    e.currentTarget.setPointerCapture(e.pointerId);
  };

  const onTearMove = (e: PointerEvent<HTMLButtonElement>) => {
    const cur = drag.current;
    if (!cur || cur.id !== e.pointerId) return;
    const up = Math.max(0, cur.startY - e.clientY);
    setPullY(Math.min(92, up));
    if (shouldStartNewThreadByTear(up)) {
      drag.current = null;
      setPullY(0);
      onNewConversation();
    }
  };

  const onTearUp = (e: PointerEvent<HTMLButtonElement>) => {
    const cur = drag.current;
    if (!cur || cur.id !== e.pointerId) return;
    const up = Math.max(0, cur.startY - e.clientY);
    drag.current = null;
    setPullY(0);
    if (shouldStartNewThreadByTear(up)) {
      onNewConversation();
    }
  };

  return (
    <div className="envelope-chrome-bar" aria-label="私人信笺快捷栏">
      <button
        type="button"
        className="envelope-drawer-pill"
        onClick={onOpenHistory}
        title="拉出往日信笺"
      >
        <span aria-hidden="true">◇</span>
        <span>往日信笺</span>
      </button>

      <button
        type="button"
        className="envelope-tear-strip"
        disabled={!canNewConversation}
        aria-label={`向上拽拉超过 ${ENVELOPE_TEAR_NEW_PX}px 撕离旧笺开启新对话`}
        title="上拉撕离开启新对话（或回车/点击新建）"
        style={{ transform: pullY > 0 ? `translateY(${-Math.min(18, pullY * 0.25)}px)` : undefined }}
        onPointerDown={onTearDown}
        onPointerMove={onTearMove}
        onPointerUp={onTearUp}
        onPointerCancel={() => {
          drag.current = null;
          setPullY(0);
        }}
        onClick={(e) => {
          if (e.detail === 0 && canNewConversation) onNewConversation();
        }}
      >
        <span className="envelope-perforation" aria-hidden="true" />
        <span>{pullY > 12 ? `继续上拉撕页 (${Math.round(pullY)}px)` : "上拉撕页新对话"}</span>
      </button>

      <div className="envelope-carriers" role="group" aria-label="信笺侧袋载体">
        {carriers.map((carrier) => (
          <button
            key={carrier.kind}
            type="button"
            className={`envelope-carrier-btn ${carrier.active ? "is-active" : ""}`}
            aria-label={`${carrier.label}${carrier.count > 0 ? ` (${carrier.count})` : ""}`}
            title={carrier.label}
            onClick={() => onCarrierClick(carrier.kind)}
          >
            <img src={carrier.iconSrc} alt="" aria-hidden="true" />
            {carrier.count > 0 && <span className="envelope-carrier-dot">{carrier.count}</span>}
          </button>
        ))}
      </div>
    </div>
  );
}

interface EnvelopeWashiPeelCardProps {
  label: string;
  onRevoke: () => void;
}

export function EnvelopeWashiPeelCard({ label, onRevoke }: EnvelopeWashiPeelCardProps) {
  const [peelPx, setPeelPx] = useState(0);
  const drag = useRef<{ id: number; sx: number; sy: number; moved: boolean } | null>(null);

  return (
    <div
      className="envelope-washi-plate"
      style={{ opacity: Math.max(0.28, 1 - peelPx / 64) }}
    >
      <img
        className="envelope-washi-tape"
        src="./chat-envelope-v/05b-washi-tape-top.png"
        alt=""
        aria-hidden="true"
      />
      <span className="envelope-washi-label">{label}</span>
      <button
        type="button"
        className="envelope-peel-corner"
        aria-label={`拖开右下揭角超过 ${ENVELOPE_PEEL_REVOKE_PX}px 撤销 ${label}`}
        title="拖开揭角 >48px 或点击撤销"
        style={{
          transform:
            peelPx > 0
              ? `translate(${(-peelPx * 0.45).toFixed(1)}px, ${(-peelPx * 0.35).toFixed(1)}px)`
              : undefined,
        }}
        onPointerDown={(e) => {
          if (!e.isPrimary || e.button !== 0) return;
          drag.current = { id: e.pointerId, sx: e.clientX, sy: e.clientY, moved: false };
          e.currentTarget.setPointerCapture(e.pointerId);
        }}
        onPointerMove={(e) => {
          const cur = drag.current;
          if (!cur || cur.id !== e.pointerId) return;
          const dist = Math.hypot(cur.sx - e.clientX, cur.sy - e.clientY);
          if (dist > 4) cur.moved = true;
          setPeelPx(dist);
          if (shouldRevokeAttachmentByPeel(dist)) {
            drag.current = null;
            setPeelPx(0);
            onRevoke();
          }
        }}
        onPointerUp={(e) => {
          const cur = drag.current;
          if (!cur || cur.id !== e.pointerId) return;
          const dist = Math.hypot(cur.sx - e.clientX, cur.sy - e.clientY);
          drag.current = null;
          setPeelPx(0);
          if ((!cur.moved && dist <= 6) || shouldRevokeAttachmentByPeel(dist)) {
            onRevoke();
          }
        }}
        onPointerCancel={() => {
          drag.current = null;
          setPeelPx(0);
        }}
      >
        <img src="./chat-envelope-v/05c-peel-corner.png" alt="" aria-hidden="true" />
      </button>
    </div>
  );
}
