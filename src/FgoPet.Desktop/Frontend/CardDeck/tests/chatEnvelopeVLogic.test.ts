import assert from "node:assert/strict";
import test from "node:test";
import {
  CHAT_ENVELOPE_MODES,
  computeChatEnvelopeFoldAngle,
  computeChatEnvelopeLayerPose,
  modeForProgress,
  PEEL_REVOKE_PX,
  resolveCarrierClick,
  shouldRevokeWindowPeel,
  shouldTearNewThread,
  TEAR_NEW_THREAD_PX,
} from "../src/chatEnvelopeVLogic.ts";

test("Chat-Envelope-V covers F0, F35, F75, and F105 mode thresholds", () => {
  assert.equal(CHAT_ENVELOPE_MODES.closed, 0);
  assert.equal(CHAT_ENVELOPE_MODES.halfOpen, 0.35);
  assert.equal(CHAT_ENVELOPE_MODES.readingSheet, 0.75);
  assert.equal(CHAT_ENVELOPE_MODES.agentWorkspace, 1.05);

  assert.equal(modeForProgress(0), "closed");
  assert.equal(modeForProgress(0.35), "halfOpen");
  assert.equal(modeForProgress(0.75), "readingSheet");
  assert.equal(modeForProgress(1.05), "agentWorkspace");
});

test("the flap and paper turn at different hinge phases and settle flat", () => {
  assert.equal(Math.abs(computeChatEnvelopeFoldAngle("02-flap-closed-leather", 0)), 0);
  assert.ok(computeChatEnvelopeFoldAngle("02-flap-closed-leather", 0.09) < 0);
  assert.ok(computeChatEnvelopeFoldAngle("03-flap-open-damask", 0.18) > 0);
  assert.ok(computeChatEnvelopeFoldAngle("04-reading-sheet", 0.6) > 0);
  assert.equal(computeChatEnvelopeFoldAngle("04-reading-sheet", 0.75), 0);
  assert.equal(computeChatEnvelopeFoldAngle("08-history-drawer", 0.75), 0);
});

test("Left history drawer slides open at F35+ and peeks brass handle when closed at F35", () => {
  const closedPose = computeChatEnvelopeLayerPose("08-history-drawer", {
    progress: 0,
    drawerOpen: false,
    windowCapture: false,
    peelDx: 0,
    tearDy: 0,
    activeCarrier: null,
  });
  const peekHandlePose = computeChatEnvelopeLayerPose("08-history-drawer", {
    progress: 0.35,
    drawerOpen: false,
    windowCapture: false,
    peelDx: 0,
    tearDy: 0,
    activeCarrier: null,
  });
  const openDrawerPose = computeChatEnvelopeLayerPose("08-history-drawer", {
    progress: 0.35,
    drawerOpen: true,
    windowCapture: false,
    peelDx: 0,
    tearDy: 0,
    activeCarrier: null,
  });

  assert.equal(closedPose.visible, false);
  assert.equal(peekHandlePose.visible, true);
  assert.equal(peekHandlePose.x, 148);
  assert.equal(openDrawerPose.visible, true);
  assert.equal(openDrawerPose.x, 0);
});

test("Peel corner revokes window capture strictly above 48px and tear strip starts new thread above 75px", () => {
  assert.equal(PEEL_REVOKE_PX, 48);
  assert.equal(TEAR_NEW_THREAD_PX, 75);
  assert.equal(shouldRevokeWindowPeel(48), false);
  assert.equal(shouldRevokeWindowPeel(49), true);
  assert.equal(shouldTearNewThread(75), false);
  assert.equal(shouldTearNewThread(76), true);

  const peeling = computeChatEnvelopeLayerPose("05c-peel-corner", {
    progress: 0.75,
    drawerOpen: false,
    windowCapture: true,
    peelDx: 30,
    tearDy: 0,
    activeCarrier: null,
  });
  assert.equal(peeling.visible, true);
  assert.ok(peeling.x < 0 && peeling.y < 0);
});

test("Right 4 carrier cards emerge at F105 and selecting an image carrier never creates an attachment", () => {
  const hiddenCarrier = computeChatEnvelopeLayerPose("06a-carrier-image", {
    progress: 0.35,
    drawerOpen: false,
    windowCapture: false,
    peelDx: 0,
    tearDy: 0,
    activeCarrier: null,
  });
  const activeTool = computeChatEnvelopeLayerPose("06d-carrier-tool", {
    progress: 1.05,
    drawerOpen: false,
    windowCapture: false,
    peelDx: 0,
    tearDy: 0,
    activeCarrier: "tool",
  });
  assert.equal(hiddenCarrier.visible, false);
  assert.equal(activeTool.visible, true);
  assert.equal(activeTool.x, 12);

  const clickedImage = resolveCarrierClick(null, "image", 0.75, false);
  assert.equal(clickedImage.nextCarrier, "image");
  assert.equal(clickedImage.nextProgress, 1.05);
  assert.equal(clickedImage.nextWindowCapture, false);
  assert.equal(resolveCarrierClick(null, "image", 0.75, true).nextWindowCapture, true);
});
