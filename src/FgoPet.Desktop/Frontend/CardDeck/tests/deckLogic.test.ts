import assert from "node:assert/strict";
import test from "node:test";
import {
  chooseOpenFlyDirection,
  clampHitRects,
  computeSafeSwingX,
  formatClock,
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
