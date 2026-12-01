import assert from "node:assert/strict";
import test from "node:test";
import {
  ENVELOPE_PEEL_REVOKE_PX,
  ENVELOPE_TEAR_NEW_PX,
  shouldRevokeAttachmentByPeel,
  shouldStartNewThreadByTear,
  collectToolReceipts,
} from "../src/chatEnvelopeGestures.ts";
import type { Message, ToolCall } from "../src/domain.ts";

test("Chat-Envelope-V gesture thresholds enforce >48px peel and -Y>75px tear", () => {
  assert.equal(ENVELOPE_PEEL_REVOKE_PX, 48);
  assert.equal(ENVELOPE_TEAR_NEW_PX, 75);
  assert.equal(shouldRevokeAttachmentByPeel(48), false);
  assert.equal(shouldRevokeAttachmentByPeel(49), true);
  assert.equal(shouldStartNewThreadByTear(75), false);
  assert.equal(shouldStartNewThreadByTear(76), true);
});

test("the pocket shows each tool receipt once and updates it with the live status", () => {
  const read: ToolCall = { id: "read", name: "read_file", status: "complete" };
  const lookup: ToolCall = { id: "lookup", name: "lookup", status: "running" };
  const turns: Message[] = [{ id: "turn", role: "assistant", text: "", toolCalls: [read, lookup] }];
  const completed = { ...lookup, status: "complete" } as const;
  const later = { id: "new", name: "search", status: "pending" } as const;
  assert.equal(collectToolReceipts(turns, [completed, later]).length, 3);
  assert.deepEqual(collectToolReceipts(turns, [completed, later]), [later, completed, read]);
  assert.deepEqual(collectToolReceipts([], []), []);
});
