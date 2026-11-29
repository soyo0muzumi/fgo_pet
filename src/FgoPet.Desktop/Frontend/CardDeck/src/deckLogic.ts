import type { CardDeckHitRect, CardDeckItem } from "./types";

export function orderCardsForStack(
  cards: readonly CardDeckItem[],
  activeCardId: string,
): CardDeckItem[] {
  if (cards.length === 0) return [];
  const idx = cards.findIndex((c) => c.id === activeCardId);
  if (idx <= 0) return [...cards];
  return [...cards.slice(idx), ...cards.slice(0, idx)];
}

export function stepActiveCardId(
  cards: readonly CardDeckItem[],
  activeCardId: string,
  direction: 1 | -1,
): string | null {
  if (cards.length === 0) return null;
  const idx = Math.max(
    0,
    cards.findIndex((c) => c.id === activeCardId),
  );
  const nextIdx = (idx + direction + cards.length) % cards.length;
  return cards[nextIdx].id;
}

/**
 * Peeling the top card away in either horizontal direction exposes the card
 * stacked directly underneath (`depth 1`, i.e., `stepDir = 1`).
 */
export function resolveSwipeAdvance(dx: number): { flyDir: 1 | -1; stepDir: 1 } {
  return {
    flyDir: dx >= 0 ? 1 : -1,
    stepDir: 1,
  };
}

export function computeSafeSwingX(
  flyDir: 1 | -1,
  anchorOffsetX: number,
  stageWidth = 540,
): number {
  const halfStage = stageWidth / 2;
  const sideRoom = flyDir > 0 ? halfStage - anchorOffsetX : halfStage + anchorOffsetX;
  return Math.max(72, Math.min(122, Math.round(sideRoom - 130)));
}

export function chooseOpenFlyDirection(anchorOffsetX: number): 1 | -1 {
  return anchorOffsetX > 20 ? -1 : 1;
}

export function clampHitRects(
  rects: readonly CardDeckHitRect[],
  viewportWidth: number,
  viewportHeight: number,
): CardDeckHitRect[] {
  const out: CardDeckHitRect[] = [];
  for (const r of rects) {
    if (
      !Number.isFinite(r.x) ||
      !Number.isFinite(r.y) ||
      !Number.isFinite(r.width) ||
      !Number.isFinite(r.height)
    ) {
      continue;
    }
    const left = Math.max(0, Math.floor(r.x));
    const top = Math.max(0, Math.floor(r.y));
    const right = Math.min(viewportWidth, Math.ceil(r.x + r.width));
    const bottom = Math.min(viewportHeight, Math.ceil(r.y + r.height));
    const width = right - left;
    const height = bottom - top;
    if (width < 2 || height < 2) continue;
    const duplicate = out.some(
      (existing) =>
        Math.abs(existing.x - left) <= 1 &&
        Math.abs(existing.y - top) <= 1 &&
        Math.abs(existing.width - width) <= 1 &&
        Math.abs(existing.height - height) <= 1,
    );
    if (!duplicate) {
      out.push({ x: left, y: top, width, height });
    }
  }
  return out;
}

export function hitRectsEqual(
  a: readonly CardDeckHitRect[],
  b: readonly CardDeckHitRect[],
): boolean {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) {
    if (
      Math.abs(a[i].x - b[i].x) > 1 ||
      Math.abs(a[i].y - b[i].y) > 1 ||
      Math.abs(a[i].width - b[i].width) > 1 ||
      Math.abs(a[i].height - b[i].height) > 1
    ) {
      return false;
    }
  }
  return true;
}

export interface DeckActionFeedback {
  code: string;
  message: string;
  canOpenDialogue?: boolean;
  canOpenSettings?: boolean;
  suggestDismiss?: boolean;
}

const DECK_ERROR_MAP: Record<string, Omit<DeckActionFeedback, "code">> = {
  WINDOW_TARGET_UNAVAILABLE: {
    message: "目标窗口已关闭、最小化或标题已变更，请重新悬停捕获",
    suggestDismiss: true,
  },
  WINDOW_SELECTION_UNAVAILABLE: {
    message: "当前对话正忙或暂不可挂载窗口",
    canOpenDialogue: true,
  },
  WINDOW_PERMISSION_DENIED: {
    message: "该窗口受系统隐私或权限保护，无法读取或截图",
    suggestDismiss: true,
  },
  WINDOW_CAPTURE_FAILED: {
    message: "窗口无可读文字，且单窗截图失败（请确认窗口未最小化）",
  },
  WINDOW_VISUAL_ROUTE_UNSUPPORTED: {
    message: "该窗口无可读文字，且当前模型不支持附上窗口截图",
    canOpenSettings: true,
    canOpenDialogue: true,
  },
  WINDOW_NO_READABLE_TEXT: {
    message: "未在该窗口中识别到可读文字",
    canOpenDialogue: true,
  },
  WINDOW_READ_TIMEOUT: {
    message: "读取窗口超时（3 秒），请稍后重试",
  },
  WINDOW_READ_BUSY: {
    message: "正在读取其他窗口，请稍候重试",
  },
  WINDOW_SELECTION_STALE: {
    message: "对话上下文已切换，请重新点击挂载",
  },
  WINDOW_ATTACH_FAILED: {
    message: "窗口内容或截图挂载失败，请重试",
  },
  FILE_SELECTION_UNAVAILABLE: {
    message: "当前对话正忙或暂不可挂载文件",
    canOpenDialogue: true,
  },
  FILE_SELECTION_STALE: {
    message: "对话上下文已切换，请重新点击挂载",
  },
  FILE_PATH_DENIED: {
    message: "安全限制：不支持云端占位文件、符号链接或非本地路径",
    suggestDismiss: true,
  },
  FILE_TYPE_UNSUPPORTED: {
    message: "暂仅支持纯文本与代码文件直接挂载（其它文件可拖入所在文件夹）",
    suggestDismiss: true,
    canOpenDialogue: true,
  },
  FILE_PERMISSION_DENIED: {
    message: "无权读取该文件，请检查文件访问权限",
  },
  FILE_EMPTY: {
    message: "文件内容为空，无法作为对话附件",
    suggestDismiss: true,
  },
  FILE_TOO_LARGE: {
    message: "单文件超过 16 KB 上限，建议拖入所在文件夹绑定工作区",
    suggestDismiss: true,
    canOpenDialogue: true,
  },
  FILE_ENCODING_UNSUPPORTED: {
    message: "文件编码暂不支持（需 UTF-8 或 UTF-16 文本）",
    suggestDismiss: true,
  },
  FILE_READ_FAILED: {
    message: "读取文件失败，请确认文件未被占用或移动",
  },
  FOCUS_ROLE_REQUIRED: {
    message: "请先激活角色后再开始专注",
    canOpenSettings: true,
  },
  SCREEN_APPROVAL_REQUIRED: {
    message: "需先在设置中完成桌面感知授权",
    canOpenSettings: true,
  },
  SCREEN_WINDOW_STALE: {
    message: "该窗口已关闭或列表已过期，请重新刷新窗口列表",
  },
  SCREEN_CAPTURE_UNAVAILABLE: {
    message: "当前环境暂无法启动框选截图",
  },
  CLIPBOARD_IMAGE_UNAVAILABLE: {
    message: "剪贴板中的图片已失效或无法读取",
  },
  IMAGE_ROUTE_UNSUPPORTED: {
    message: "当前模型路线不支持图片输入，请在设置中切换到支持视觉的模型",
    canOpenSettings: true,
    canOpenDialogue: true,
  },
  IMAGE_IMPORT_FAILED: {
    message: "图片导入失败（需 ≤ 8 MiB 且单边 ≤ 4096px）",
  },
  TODO_HAS_INCOMPLETE_STEPS: {
    message: "该待办含未完成子步骤，请先勾选完成全部子步骤",
  },
  TODO_STEP_NOT_FOUND: {
    message: "该子步骤不存在或已被更新，请重试",
  },
  TODO_CONFLICT: {
    message: "待办列表已更新，请重新核对后再操作",
  },
  TODO_TITLE_INVALID: {
    message: "待办标题不能为空且不超过 160 字",
  },
  TOPIC_TEXT_INVALID: {
    message: "发送内容不能为空且不超过 500 字",
  },
  TOPIC_MODEL_OFFLINE: {
    message: "当前尚未配置模型，请先前往设置完成连接",
    canOpenSettings: true,
  },
  TOPIC_BUSY: {
    message: "当前正在生成回复，请稍候再试",
  },
  TOPIC_SEND_UNAVAILABLE: {
    message: "当前暂不可发送消息，请打开对话窗核对角色与模型状态",
    canOpenDialogue: true,
  },
  DECK_CARD_NOT_FOUND: {
    message: "该卡片已失效或被移除",
    suggestDismiss: true,
  },
  DECK_COMMAND_TIMEOUT: {
    message: "操作响应超时，请稍后重试",
  },
};

export function describeDeckError(errorCode: string): DeckActionFeedback {
  const normalized = errorCode.trim();
  const entry = DECK_ERROR_MAP[normalized];
  if (entry) {
    return { code: normalized, ...entry };
  }
  return {
    code: normalized || "DECK_COMMAND_FAILED",
    message: "操作未完成，请稍后重试",
  };
}

export function describeFedDisclosure(card: CardDeckItem): string {
  if (card.kind === "fedWindow") {
    return "仅在点击后读取此窗口当前文字；若无可读文字，将自动附上单窗截图并带入本次对话。";
  }
  if (card.fedDetail?.sourceKind === "folder") {
    return "仅将此本地目录绑定为本次对话的工作区路径，不会自动扫描或上传无关文件。";
  }
  if (card.fedDetail?.sourceKind === "image") {
    return "仅在点击后将此图片作为本次对话附件发送给当前模型。";
  }
  if (card.fedDetail?.sourceKind === "url") {
    return "仅将此链接文本带入本次对话，不会自动访问外网抓包。";
  }
  if (card.fedDetail?.sourceKind === "text") {
    return "仅在点击后将这段拖入文本带入本次对话，可搭配上方问题发送。";
  }
  if (card.pill === "PACK" || card.fedDetail?.secondaryLabel === "PACK") {
    return "检测到角色包文件，点击将前往设置页面进行安全校验与导入。";
  }
  return "仅在点击后按需读取此本地纯文本/代码文件（上限 16 KB）并作为单次对话附件挂载。";
}

export function describeKnockDisclosure(card: CardDeckItem): string {
  if (card.pill === "待确认") {
    return "将在对话窗打开独立原生确认，核对冻结草稿并明确允许后才会创建。";
  }
  if (card.pill === "待回答") {
    return "玛修需要补充澄清细节，点击将打开对话回答；回答仅提供澄清信息，不会直接执行写入。";
  }
  if (card.pill === "DDL 临近" || card.pill === "已逾期") {
    return "无未完成子步骤时将直接标为完成，否则打开待办工作区处理子步骤。";
  }
  if (card.pill === "新记忆") {
    return "点击将前往对话审阅待确认记忆，未经确认不会写入长期记忆。";
  }
  return "点击将打开对话并在输入框为空时预填话题，由您决定何时发送。";
}

export function computeFocusProgress(remainingSeconds: number, totalSeconds: number): number {
  if (!Number.isFinite(remainingSeconds) || !Number.isFinite(totalSeconds) || totalSeconds <= 0) {
    return 0;
  }
  const elapsed = (totalSeconds - remainingSeconds) / totalSeconds;
  return Math.max(0, Math.min(1, elapsed));
}

export function getFedQuickPrompts(card: CardDeckItem): string[] {
  if (card.kind === "fedWindow") {
    return ["总结窗口重点", "解释当前界面问题", "提取待办事项"];
  }
  if (card.fedDetail?.sourceKind === "folder") {
    return ["梳理目录结构", "说明核心模块", "定位待修改点"];
  }
  if (card.fedDetail?.sourceKind === "image") {
    return ["描述画面内容", "识别图中文字", "帮我排查截图问题"];
  }
  if (card.fedDetail?.sourceKind === "url") {
    return ["总结网页/链接要点", "解释链接内容", "提取关键信息"];
  }
  if (card.fedDetail?.sourceKind === "text") {
    return ["解释这段内容", "总结核心要点", "润色或翻译"];
  }
  if (card.pill === "PACK" || card.fedDetail?.secondaryLabel === "PACK") {
    return [];
  }
  return ["总结文件重点", "解释关键逻辑", "从中提取待办"];
}

export function formatClock(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds));
  const m = String(Math.floor(safe / 60)).padStart(2, "0");
  const s = String(safe % 60).padStart(2, "0");
  return `${m}:${s}`;
}
