export type CardDeckMode = "idlePeek" | "stack" | "expanded";

export type CardKind =
  | "focus"
  | "todo"
  | "topic"
  | "screen"
  | "knock"
  | "fedFile"
  | "fedWindow";

export interface CardVisualShell {
  iconAssetId?: string | null;
  accentToken: string;
  preferBlurTextPane: boolean;
}

export interface CardFocusDetail {
  status: string;
  remainingSeconds: number;
  focusMinutes: number;
  isRunning: boolean;
  canStart: boolean;
}

export interface CardTodoEntry {
  id: string;
  title: string;
  meta: string;
  hasIncompleteSteps: boolean;
}

export interface CardTodoDetail {
  activeCount: number;
  topItems: CardTodoEntry[];
}

export interface CardScreenDetail {
  available: boolean;
  applicationsEnabled: boolean;
  modelApprovalCurrent: boolean;
  summary: string;
}

export interface CardFedDetail {
  sourceKind: string;
  displayMeta: string;
  secondaryLabel?: string | null;
}

export interface CardDeckItem {
  id: string;
  indexLabel: string;
  kind: CardKind;
  pill: string;
  title: string;
  subtitle: string;
  primaryActionLabel: string;
  primaryActive: boolean;
  canExpand: boolean;
  isTemporary: boolean;
  visualShell?: CardVisualShell | null;
  focusDetail?: CardFocusDetail | null;
  todoDetail?: CardTodoDetail | null;
  screenDetail?: CardScreenDetail | null;
  fedDetail?: CardFedDetail | null;
}

export interface CardDeckSnapshot {
  mode: CardDeckMode;
  activeCardId: string;
  cards: CardDeckItem[];
  unreadCount: number;
  screenWatchActive: boolean;
  screenWatchLabel: string;
  isOfflineModel: boolean;
  side: "left" | "right" | "center";
  anchorOffsetX?: number;
}

export interface CardDeckHitRect {
  x: number;
  y: number;
  width: number;
  height: number;
}
