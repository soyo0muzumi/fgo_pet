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
  isPaused?: boolean;
  canStop?: boolean;
  totalSeconds?: number;
  phaseLabel?: string;
  currentCycle?: number;
  totalCycles?: number;
}

export interface CardTodoStepEntry {
  id: string;
  title: string;
  isCompleted: boolean;
}

export interface CardTodoEntry {
  id: string;
  title: string;
  meta: string;
  hasIncompleteSteps: boolean;
  priority?: "high" | "normal" | "low" | string;
  isOverdue?: boolean;
  isDueToday?: boolean;
  steps?: CardTodoStepEntry[] | null;
}

export interface CardTodoDetail {
  activeCount: number;
  topItems: CardTodoEntry[];
  completedToday?: CardTodoEntry[];
}

export interface CardTopicTurn {
  id: string;
  role: "user" | "assistant" | string;
  text: string;
}

export interface CardTopicDetail {
  canQuickSend: boolean;
  isStreaming: boolean;
  modelLabel: string;
  statusText?: string | null;
  recentTurns: CardTopicTurn[];
  canStartNew?: boolean;
}

export interface CardScreenWindowEntry {
  token: string;
  title: string;
  application: string;
}

export interface CardScreenDetail {
  available: boolean;
  applicationsEnabled: boolean;
  modelApprovalCurrent: boolean;
  summary: string;
  activityContextEnabled?: boolean;
  backgroundEnabled?: boolean;
  requestsUsed?: number;
  dailyRequestLimit?: number;
  modelRecipient?: string;
  allowedWindows?: CardScreenWindowEntry[] | null;
}

export interface CardFedDetail {
  sourceKind: string;
  displayMeta: string;
  secondaryLabel?: string | null;
  previewSnippet?: string | null;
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
  topicDetail?: CardTopicDetail | null;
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
  hasClipboardImagePrompt?: boolean;
}

export interface CardDeckHitRect {
  x: number;
  y: number;
  width: number;
  height: number;
}
