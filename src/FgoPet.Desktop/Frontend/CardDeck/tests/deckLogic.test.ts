import assert from "node:assert/strict";
import test from "node:test";
import {
  chooseOpenFlyDirection,
  clampHitRects,
  computeFocusProgress,
  computeSafeSwingX,
  describeDeckError,
  describeFedDisclosure,
  describeKnockDisclosure,
  formatClock,
  getFedQuickPrompts,
  hitRectsEqual,
  orderCardsForStack,
  resolveSwipeAdvance,
  stepActiveCardId,
} from "../src/deckLogic.ts";
import type { CardDeckItem } from "../src/types.ts";

const sampleCards: CardDeckItem[] = [
  {
    id: "focus",
    indexLabel: "01",
    kind: "focus",
    pill: "Focus",
    title: "专注节律",
    subtitle: "25:00",
    primaryActionLabel: "开始",
    primaryActive: false,
    canExpand: true,
    isTemporary: false,
  },
  {
    id: "todo",
    indexLabel: "02",
    kind: "todo",
    pill: "待办",
    title: "今日待办",
    subtitle: "测试包",
    primaryActionLabel: "完成",
    primaryActive: false,
    canExpand: true,
    isTemporary: false,
  },
  {
    id: "topic",
    indexLabel: "03",
    kind: "topic",
    pill: "Topic",
    title: "主动话题",
    subtitle: "聊聊最近",
    primaryActionLabel: "深聊",
    primaryActive: false,
    canExpand: true,
    isTemporary: false,
  },
];

test("orderCardsForStack rotates active card to index 0", () => {
  const ordered = orderCardsForStack(sampleCards, "todo");
  assert.deepEqual(
    ordered.map((c) => c.id),
    ["todo", "topic", "focus"],
  );
});

test("stepActiveCardId wraps forward and backward", () => {
  assert.equal(stepActiveCardId(sampleCards, "topic", 1), "focus");
  assert.equal(stepActiveCardId(sampleCards, "focus", -1), "topic");
});

test("resolveSwipeAdvance always advances forward cleanly in either peel direction", () => {
  assert.deepEqual(resolveSwipeAdvance(84), { flyDir: 1, stepDir: 1 });
  assert.deepEqual(resolveSwipeAdvance(-84), { flyDir: -1, stepDir: 1 });
});

test("computeSafeSwingX stays symmetric when centered and respects edge room when clamped", () => {
  assert.equal(computeSafeSwingX(1, 0), 122);
  assert.equal(computeSafeSwingX(-1, 0), 122);
  assert.equal(computeSafeSwingX(1, -137), 122);
  assert.equal(computeSafeSwingX(-1, -137), 72);
});

test("chooseOpenFlyDirection picks the side with more horizontal room", () => {
  assert.equal(chooseOpenFlyDirection(-80), 1);
  assert.equal(chooseOpenFlyDirection(0), 1);
  assert.equal(chooseOpenFlyDirection(80), -1);
});

test("clampHitRects filters empty rects, clamps to viewport and deduplicates", () => {
  const rects = clampHitRects(
    [
      { x: -10, y: 10, width: 100, height: 80 },
      { x: -9.8, y: 10.2, width: 100, height: 80 },
      { x: 50, y: 50, width: 0, height: 20 },
    ],
    420,
    360,
  );
  assert.equal(rects.length, 1);
  assert.deepEqual(rects[0], { x: 0, y: 10, width: 90, height: 80 });
  assert.equal(hitRectsEqual(rects, [{ x: 0, y: 10, width: 90, height: 80 }]), true);
});

test("formatClock formats remaining seconds cleanly", () => {
  assert.equal(formatClock(1500), "25:00");
  assert.equal(formatClock(65), "01:05");
  assert.equal(formatClock(-3), "00:00");
});

test("describeDeckError maps window and file backend codes with actionable metadata", () => {
  const winDenied = describeDeckError("WINDOW_PERMISSION_DENIED");
  assert.equal(winDenied.code, "WINDOW_PERMISSION_DENIED");
  assert.match(winDenied.message, /隐私|权限/);
  assert.equal(winDenied.suggestDismiss, true);

  const winVisualUnsupported = describeDeckError("WINDOW_VISUAL_ROUTE_UNSUPPORTED");
  assert.match(winVisualUnsupported.message, /截图/);
  assert.equal(winVisualUnsupported.canOpenSettings, true);
  assert.equal(winVisualUnsupported.canOpenDialogue, true);

  const fileLarge = describeDeckError("FILE_TOO_LARGE");
  assert.match(fileLarge.message, /16 KB/);
  assert.equal(fileLarge.suggestDismiss, true);
  assert.equal(fileLarge.canOpenDialogue, true);

  const fileDenied = describeDeckError("FILE_PATH_DENIED");
  assert.match(fileDenied.message, /云端|符号链接/);

  const unknown = describeDeckError("UNKNOWN_CODE");
  assert.equal(unknown.code, "UNKNOWN_CODE");
  assert.match(unknown.message, /重试/);
});

test("describeFedDisclosure provides transparent single-action disclosures", () => {
  const base = {
    indexLabel: "NEW",
    title: "item",
    subtitle: "sub",
    primaryActionLabel: "go",
    primaryActive: false,
    canExpand: true,
    isTemporary: true,
  };

  assert.match(
    describeFedDisclosure({ ...base, id: "w1", kind: "fedWindow", pill: "窗口" }),
    /单窗截图/,
  );
  assert.match(
    describeFedDisclosure({
      ...base,
      id: "f1",
      kind: "fedFile",
      pill: "DIR",
      fedDetail: { sourceKind: "folder", displayMeta: "本地目录" },
    }),
    /工作区路径/,
  );
  assert.match(
    describeFedDisclosure({
      ...base,
      id: "f2",
      kind: "fedFile",
      pill: "PNG",
      fedDetail: { sourceKind: "image", displayMeta: "32 KB" },
    }),
    /图片/,
  );
  assert.match(
    describeFedDisclosure({
      ...base,
      id: "f3",
      kind: "fedFile",
      pill: "PACK",
      fedDetail: { sourceKind: "file", displayMeta: "2 MB", secondaryLabel: "PACK" },
    }),
    /角色包/,
  );
  assert.match(
    describeFedDisclosure({
      ...base,
      id: "f4",
      kind: "fedFile",
      pill: "MD",
      fedDetail: { sourceKind: "file", displayMeta: "2 KB", secondaryLabel: "MD" },
    }),
    /16 KB/,
  );
});

test("computeFocusProgress and getFedQuickPrompts cover Phase 3 expanded card helpers", () => {
  assert.equal(computeFocusProgress(1500, 1500), 0);
  assert.equal(computeFocusProgress(750, 1500), 0.5);
  assert.equal(computeFocusProgress(0, 1500), 1);
  assert.equal(computeFocusProgress(-10, 1500), 1);
  assert.equal(computeFocusProgress(100, 0), 0);

  const base = {
    indexLabel: "NEW",
    title: "item",
    subtitle: "sub",
    primaryActionLabel: "go",
    primaryActive: false,
    canExpand: true,
    isTemporary: true,
  };
  assert.equal(getFedQuickPrompts({ ...base, id: "w", kind: "fedWindow", pill: "窗口" }).length, 3);
  assert.equal(
    getFedQuickPrompts({
      ...base,
      id: "p",
      kind: "fedFile",
      pill: "PACK",
      fedDetail: { sourceKind: "file", displayMeta: "2 MB", secondaryLabel: "PACK" },
    }).length,
    0,
  );
  assert.equal(
    getFedQuickPrompts({
      ...base,
      id: "f",
      kind: "fedFile",
      pill: "TS",
      fedDetail: { sourceKind: "file", displayMeta: "1 KB", secondaryLabel: "TS" },
    }).length,
    3,
  );

  const topicErr = describeDeckError("TOPIC_MODEL_OFFLINE");
  assert.equal(topicErr.canOpenSettings, true);
  assert.match(topicErr.message, /模型/);

  assert.deepEqual(
    getFedQuickPrompts({
      ...base,
      id: "u1",
      kind: "fedFile",
      pill: "URL",
      fedDetail: { sourceKind: "url", displayMeta: "HTTPS", secondaryLabel: "URL" },
    }),
    ["总结网页/链接要点", "解释链接内容", "提取关键信息"],
  );
  assert.deepEqual(
    getFedQuickPrompts({
      ...base,
      id: "t1",
      kind: "fedFile",
      pill: "TEXT",
      fedDetail: { sourceKind: "text", displayMeta: "12 字", secondaryLabel: "TEXT" },
    }),
    ["解释这段内容", "总结核心要点", "润色或翻译"],
  );
  assert.match(
    describeFedDisclosure({
      ...base,
      id: "u2",
      kind: "fedFile",
      pill: "URL",
      fedDetail: { sourceKind: "url", displayMeta: "HTTPS" },
    }),
    /外网/,
  );

  const imgRouteErr = describeDeckError("IMAGE_ROUTE_UNSUPPORTED");
  assert.equal(imgRouteErr.canOpenSettings, true);
  assert.match(imgRouteErr.message, /视觉/);

  const clipErr = describeDeckError("CLIPBOARD_IMAGE_UNAVAILABLE");
  assert.match(clipErr.message, /剪贴板/);

  assert.match(
    describeKnockDisclosure({ ...base, id: "k1", kind: "knock", pill: "待确认" }),
    /原生确认/,
  );
  assert.match(
    describeKnockDisclosure({ ...base, id: "k2", kind: "knock", pill: "待回答" }),
    /澄清/,
  );
  assert.match(
    describeKnockDisclosure({ ...base, id: "k3", kind: "knock", pill: "新话题" }),
    /预填话题/,
  );
});
