import type { Message, ToolCall } from "./domain.ts";

export const ENVELOPE_PEEL_REVOKE_PX = 48;
export const ENVELOPE_TEAR_NEW_PX = 75;

export function shouldRevokeAttachmentByPeel(peelDistancePx: number): boolean {
  return Number.isFinite(peelDistancePx) && peelDistancePx > ENVELOPE_PEEL_REVOKE_PX;
}

export function shouldStartNewThreadByTear(pullUpPx: number): boolean {
  return Number.isFinite(pullUpPx) && pullUpPx > ENVELOPE_TEAR_NEW_PX;
}

/** Live receipts replace an older copy of the same tool call. */
export function collectToolReceipts(messages: readonly Message[], active: readonly ToolCall[] = []) {
  const byId = new Map<string, ToolCall>();
  for (const message of messages) {
    for (const receipt of message.toolCalls || []) byId.set(receipt.id, receipt);
  }
  for (const receipt of active) byId.set(receipt.id, receipt);
  return Array.from(byId.values()).reverse();
}
