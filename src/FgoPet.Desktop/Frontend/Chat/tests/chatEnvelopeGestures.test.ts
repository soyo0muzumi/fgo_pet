import assert from "node:assert/strict";
import test from "node:test";
import {
  ENVELOPE_PEEL_REVOKE_PX,
  ENVELOPE_TEAR_NEW_PX,
  shouldRevokeAttachmentByPeel,
  shouldStartNewThreadByTear,
  summarizeEnvelopeCarriers,
} from "../src/chatEnvelopeGestures.ts";

test("Chat-Envelope-V gesture thresholds enforce >48px peel and -Y>75px tear", () => {
  assert.equal(ENVELOPE_PEEL_REVOKE_PX, 48);
  assert.equal(ENVELOPE_TEAR_NEW_PX, 75);
  assert.equal(shouldRevokeAttachmentByPeel(48), false);
  assert.equal(shouldRevokeAttachmentByPeel(49), true);
  assert.equal(shouldStartNewThreadByTear(75), false);
  assert.equal(shouldStartNewThreadByTear(76), true);
});

test("summarizeEnvelopeCarriers maps image, file, code, and tool carriers cleanly", () => {
  const carriers = summarizeEnvelopeCarriers({
    hasImage: true,
    contextChips: [{ id: "f1", label: "README.md" }],
    hasWorkspace: true,
    toolCalls: [{ id: "t1", name: "read_file", status: "complete" }],
  });
  assert.equal(carriers.length, 4);
  assert.deepEqual(
    carriers.map((c) => [c.kind, c.active, c.count]),
    [
      ["image", true, 1],
      ["file", true, 1],
      ["code", true, 1],
      ["tool", true, 1],
    ],
  );
  assert.ok(carriers.every((c) => c.iconSrc.includes("/chat-envelope-v/06")));
});
