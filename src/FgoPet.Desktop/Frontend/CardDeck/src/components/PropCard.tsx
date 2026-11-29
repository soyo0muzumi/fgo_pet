import type { CSSProperties, ReactNode } from "react";
import type { CardDeckItem } from "../types";

export interface PropCardTransition {
  expanded?: boolean;
  initialProgress?: number;
  closeRequest?: number;
  onOpen?: (progress: number) => Promise<void>;
  onClose?: () => Promise<void>;
  onLayoutSettled: () => void;
}

export function hasPropPresentation(card: CardDeckItem | null): boolean {
  if (!card) return false;
  if (card.kind === "focus") return Boolean(card.focusDetail);
  if (card.kind === "todo") return Boolean(card.todoDetail);
  if (card.kind === "topic") return Boolean(card.topicDetail);
  return false;
}

export function ExpandedPropShell({ anchorOffsetX, children }: {
  anchorOffsetX: number;
  children: ReactNode;
}) {
  return (
    <div className="deck-expanded-prop" style={{ "--prop-anchor": `${anchorOffsetX}px` } as CSSProperties}>
      {children}
    </div>
  );
}
