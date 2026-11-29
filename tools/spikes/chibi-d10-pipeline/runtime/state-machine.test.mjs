import test from "node:test";
import assert from "node:assert/strict";
import { ChibiDeskStateMachine } from "./chibi-state-machine.js";

function makeSm() {
  const events = [];
  const sm = new ChibiDeskStateMachine({
    viewport: { width: 1440, height: 900 },
    initialPos: { x: 820, y: 480 },
    onEvent: (ev) => events.push(ev),
  });
  return { sm, events };
}

test("P0 drag preempts write/walk-drawer immediately and recovers via stand buffer -> sit.entry -> background", () => {
  const { sm } = makeSm();
  sm.setContext(0, { focusRunning: true });
  sm.tick(1000);
  assert.equal(sm.clip, "write");

  // Begin P0 drag at T=1000
  sm.beginDrag(1000, { x: 820, y: 480 });
  assert.equal(sm.priority, "P0");
  assert.equal(sm.clip, "drag-land");
  assert.equal(sm.segment, "lift");

  // After lift (~1000ms), enters hold
  sm.moveDrag(2100, { x: 950, y: 500 });
  sm.tick(2100);
  assert.equal(sm.segment, "hold");

  // Release enters land -> stand_buffer -> sit.entry -> restores write
  sm.endDrag(2200);
  assert.equal(sm.segment, "land");
  sm.tick(3700); // land finished -> stand_buffer
  assert.equal(sm.phase, "stand_buffer");
  sm.tick(4200); // stand_buffer finished -> sit.entry
  assert.equal(sm.clip, "sit");
  assert.equal(sm.segment, "entry");
  sm.tick(5650); // sit.entry finished -> restores focus write
  assert.equal(sm.clip, "write");
});

test("Drawer docking: long distance uses run + <=160ms non-blocking drawer open + zero overlap", () => {
  const { sm, events } = makeSm();
  const drawerRect = { left: 0, right: 220, top: 100, bottom: 760 };
  const res = sm.requestDrawerAction(0, { drawerRect, side: "left", isOpening: true });
  assert.equal(res.accepted, true);
  assert.equal(res.mode, "run");
  assert.equal(sm.clip, "run");

  // At 160ms drawer opens without waiting for run completion
  sm.tick(160);
  assert.ok(events.some((e) => e.type === "drawer_contact" && e.isOpening === true));

  // Run arrives outside expanded drawer with zero overlap
  sm.tick(3000);
  const arrived = events.find((e) => e.type === "drawer_arrived");
  assert.ok(arrived);
  assert.ok(sm.getPetRect().left >= drawerRect.right);

  // Short distance (<140 DIP) uses walk-drawer directly
  const shortRes = sm.requestDrawerAction(4000, { drawerRect, side: "left", isOpening: false });
  assert.equal(shortRes.mode, "walk");
  assert.equal(sm.clip, "walk-drawer");
});

test("Proactive light bubble timing, 12fps lip-sync closure, hover pause, and DND suppression", () => {
  const { sm } = makeSm();
  const res = sm.triggerProactiveGreeting(0, { text: "前辈，今天也要加油哦！", topic: "daily" });
  assert.equal(res.started, true);
  assert.equal(sm.clip, "greeting");
  assert.equal(sm.bubble.visible, false);

  // T=300ms: bubble opens and speech visemes run at 12fps
  sm.tick(350);
  assert.equal(sm.bubble.visible, true);
  assert.equal(sm.speech.active, true);
  assert.notEqual(sm.speech.viseme, "closed");

  // Hover pauses auto-dismiss past normal 5000ms TTL
  sm.hoverBubble(1000, true);
  sm.tick(7000);
  assert.equal(sm.bubble.visible, true);
  assert.equal(sm.speech.active, false);
  assert.equal(sm.speech.viseme, "closed"); // strictly closed when speech ends

  // Unhover resumes remaining TTL
  sm.hoverBubble(7000, false);
  sm.tick(12000);
  assert.equal(sm.bubble.visible, false);

  // DND suppresses bubble & greeting and enters pending_cue
  sm.setContext(13000, { dnd: true });
  const dndRes = sm.triggerProactiveGreeting(13100, { text: "打扰了", topic: "daily" });
  assert.equal(dndRes.started, false);
  assert.equal(dndRes.suppressedBy, "dnd");
  assert.equal(sm.bubble.visible, false);
  assert.equal(sm.clip, "pending_cue");
});

test("Catch dragOver -> dragLeave cancels vs dropOnPet delivers to chat", () => {
  const { sm, events } = makeSm();
  assert.equal(sm.dragOverPet(0), true);
  assert.equal(sm.clip, "catch");
  assert.equal(sm.segment, "hover_loop");
  assert.equal(sm.getActiveEmotion(), "surprised");

  sm.dragLeavePet(200);
  assert.equal(sm.clip, "sit");

  sm.dragOverPet(300);
  sm.dropOnPet(400, { kind: "image" });
  assert.equal(sm.clip, "catch");
  assert.equal(sm.segment, "drop_catch");
  assert.equal(sm.getActiveEmotion(), "happy");
  assert.ok(events.some((e) => e.type === "catch_delivered" && e.payload.kind === "image"));
});

test("Todo completion triggers 600ms happy pulse without resetting sit.loop", () => {
  const { sm } = makeSm();
  sm.tick(1000);
  const startBefore = sm.segmentStartedAt;
  sm.notifyTodoCompleted(1200);
  const snapDuring = sm.tick(1400);
  assert.equal(snapDuring.clip, "sit");
  assert.equal(snapDuring.emotion, "happy");
  assert.equal(sm.segmentStartedAt, startBefore);

  const snapAfter = sm.tick(1900);
  assert.equal(snapAfter.emotion, "ordinary");
});
