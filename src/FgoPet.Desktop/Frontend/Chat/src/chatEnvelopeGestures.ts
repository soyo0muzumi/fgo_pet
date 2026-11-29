import type { ContextChip, ToolCall } from "./domain.ts";

export const ENVELOPE_PEEL_REVOKE_PX = 48;
export const ENVELOPE_TEAR_NEW_PX = 75;

export type ChatCarrierKind = "image" | "file" | "code" | "tool";

export interface ChatCarrierSummary {
  kind: ChatCarrierKind;
  label: string;
  count: number;
  active: boolean;
  iconSrc: string;
}

export function shouldRevokeAttachmentByPeel(peelDistancePx: number): boolean {
  return Number.isFinite(peelDistancePx) && peelDistancePx > ENVELOPE_PEEL_REVOKE_PX;
}

export function shouldStartNewThreadByTear(pullUpPx: number): boolean {
  return Number.isFinite(pullUpPx) && pullUpPx > ENVELOPE_TEAR_NEW_PX;
}

export function summarizeEnvelopeCarriers(input: {
  hasImage: boolean;
  contextChips: readonly ContextChip[];
  hasWorkspace: boolean;
  toolCalls?: readonly ToolCall[];
}): ChatCarrierSummary[] {
  const imageCount = input.hasImage ? 1 : 0;
  const fileChips = input.contextChips.filter((c) => !c.label.includes("窗口") && !c.label.includes("代码"));
  const codeCount = input.hasWorkspace ? 1 : 0;
  const toolCount = input.toolCalls?.length ?? 0;

  return [
    {
      kind: "image",
      label: "图像与窗图",
      count: imageCount,
      active: imageCount > 0,
      iconSrc: "./chat-envelope-v/06a-carrier-image.png",
    },
    {
      kind: "file",
      label: "硫酸纸文档",
      count: fileChips.length,
      active: fileChips.length > 0,
      iconSrc: "./chat-envelope-v/06b-carrier-file.png",
    },
    {
      kind: "code",
      label: "工作区代码",
      count: codeCount,
      active: codeCount > 0,
      iconSrc: "./chat-envelope-v/06c-carrier-code.png",
    },
    {
      kind: "tool",
      label: "工具回执",
      count: toolCount,
      active: toolCount > 0,
      iconSrc: "./chat-envelope-v/06d-carrier-tool.png",
    },
  ];
}
