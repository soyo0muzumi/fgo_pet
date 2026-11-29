import assert from "node:assert/strict";
import test from "node:test";
import {
  GUIDE_BLUEPRINTS,
  guideTargetForCardKind,
  JOURNAL_CHAPTERS,
  loadSeenGuides,
  markGuideSeen,
} from "../src/archivalVLogic.ts";

test("Chat guide blueprint reflects final Chat-Envelope-V private letter design without old book copy", () => {
  const chatGuide = GUIDE_BLUEPRINTS.chat;
  const joined = [chatGuide.title, ...chatGuide.steps].join(" ");
  assert.match(joined, /私人信笺/);
  assert.match(joined, /超过 48 像素/);
  assert.match(joined, /向上拉.*超过 75 像素/);
  assert.doesNotMatch(joined, /翻页手账|INDEX/);
});

test("Journal chapters cover memory, understanding, and topics", () => {
  assert.deepEqual(
    JOURNAL_CHAPTERS.map((c) => c.key),
    ["memory", "understanding", "topics"],
  );
  assert.equal(guideTargetForCardKind("focus"), "focus");
  assert.equal(guideTargetForCardKind("todo"), "todo");
  assert.equal(guideTargetForCardKind("topic"), "chat");
  assert.equal(guideTargetForCardKind("screen"), null);
});

test("Seen guides persist cleanly with safe storage fallback", () => {
  const map = new Map<string, string>();
  const memStorage = {
    getItem: (k: string) => map.get(k) ?? null,
    setItem: (k: string, v: string) => {
      map.set(k, v);
    },
  };
  assert.deepEqual(loadSeenGuides(memStorage), {
    focus: false,
    todo: false,
    chat: false,
    journal: false,
  });
  const afterTodo = markGuideSeen("todo", memStorage);
  assert.equal(afterTodo.todo, true);
  assert.equal(afterTodo.chat, false);
  assert.equal(loadSeenGuides(memStorage).todo, true);
});
