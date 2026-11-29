import assert from "node:assert/strict";
import test from "node:test";
import {
  computeTodoVLayerPose,
  filterTodoEntries,
  shouldDetachUpward,
  TODO_V_TRAVEL,
  UPWARD_DETACH_THRESHOLD_PX,
} from "../src/todoVLogic.ts";
import type { CardTodoEntry } from "../src/types.ts";

test("Todo-V lower assembly travels +176px while clip jaws lift and reveal springs", () => {
  const closedBack = computeTodoVLayerPose("backboard-bottom", {
    progress: 0,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  const openBack = computeTodoVLayerPose("backboard-bottom", {
    progress: 1,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  assert.equal(closedBack.y, 0);
  assert.equal(openBack.y, TODO_V_TRAVEL);

  const openJaw = computeTodoVLayerPose("clip-jaw-grooved", {
    progress: 1,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  assert.equal(openJaw.y, -38);
  assert.equal(openJaw.rotate, -2.5);
});

test("Todo-V torn slips tuck behind front pocket when closed and pop out on expand", () => {
  const closedSlip = computeTodoVLayerPose("torn-slip-1", {
    progress: 0,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  const openSlip2 = computeTodoVLayerPose("torn-slip-2", {
    progress: 1,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  const hiddenSlip3 = computeTodoVLayerPose("torn-slip-3", {
    progress: 1,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  assert.equal(closedSlip.y, 54);
  assert.equal(openSlip2.y, TODO_V_TRAVEL);
  assert.equal(openSlip2.opacity, 1);
  assert.equal(hiddenSlip3.opacity, 0);
});

test("Todo-V pencil hops upward -12px and tilts -7deg while tabs pop +12px when selected", () => {
  const pencil = computeTodoVLayerPose("brass-pencil", {
    progress: 1,
    filter: "all",
    slipCount: 2,
    pencilHop: 1,
  });
  assert.equal(pencil.y, TODO_V_TRAVEL - 12);
  assert.equal(pencil.rotate, -7);

  const ddlTab = computeTodoVLayerPose("tab-ddl", {
    progress: 1,
    filter: "ddl",
    slipCount: 2,
    pencilHop: 0,
  });
  const ribbonClosed = computeTodoVLayerPose("tab-ribbon", {
    progress: 0,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  const ribbonOpen = computeTodoVLayerPose("tab-ribbon", {
    progress: 1,
    filter: "all",
    slipCount: 2,
    pencilHop: 0,
  });
  assert.equal(ddlTab.x, 12);
  assert.equal(ribbonClosed.opacity, 1);
  assert.equal(ribbonOpen.x, -48);
  assert.equal(ribbonOpen.opacity, 0);
});

test("Upward stack detach requires -Y > 75px and vertical dominance", () => {
  assert.equal(UPWARD_DETACH_THRESHOLD_PX, 75);
  assert.equal(shouldDetachUpward(10, -75), false);
  assert.equal(shouldDetachUpward(10, -76), true);
  assert.equal(shouldDetachUpward(120, -90), false);
  assert.equal(shouldDetachUpward(0, 90), false);
});

test("filterTodoEntries filters ddl, today, and done slips accurately", () => {
  const items: CardTodoEntry[] = [
    { id: "1", title: "Urgent", meta: "18:00", hasIncompleteSteps: false, priority: "high" },
    { id: "2", title: "Normal today", meta: "今天", hasIncompleteSteps: false, priority: "normal" },
    { id: "3", title: "Overdue", meta: "已逾期", hasIncompleteSteps: false, priority: "normal", isOverdue: true },
    { id: "4", title: "Tomorrow", meta: "明天 18:00", hasIncompleteSteps: false, priority: "normal" },
    { id: "5", title: "Undated", meta: "无截止", hasIncompleteSteps: false, priority: "normal" },
  ];
  const archived: CardTodoEntry[] = [
    { id: "done-1", title: "Archived slip", meta: "已完成", hasIncompleteSteps: false },
  ];

  assert.deepEqual(filterTodoEntries(items, "ddl", archived).map((x) => x.id), ["1", "3"]);
  assert.deepEqual(filterTodoEntries(items, "today", archived).map((x) => x.id), ["2"]);
  assert.deepEqual(filterTodoEntries(items, "done", archived).map((x) => x.id), ["done-1"]);
  assert.equal(filterTodoEntries(items, "all", archived).length, 5);
});
