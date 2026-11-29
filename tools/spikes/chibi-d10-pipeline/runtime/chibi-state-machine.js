/**
 * Model-agnostic P0-P4 desktop companion state machine for chibi-clip/2 & chibi-face-atlas/1.
 * Non-production spike runtime.
 */

export const PRIORITY_RANK = { P0: 0, P1: 1, P2: 2, P3: 3, P4: 4 };

const DEFAULT_SEGMENTS = {
  sit: {
    entry: { start_frame: 1, end_frame: 16, playback: "once" },
    loop: { start_frame: 17, end_frame: 62, playback: "loop" },
    exit: { start_frame: 63, end_frame: 79, playback: "once" },
  },
  write: {
    entry: { start_frame: 1, end_frame: 8, playback: "once" },
    loop: { start_frame: 9, end_frame: 40, playback: "loop" },
    exit: { start_frame: 41, end_frame: 49, playback: "once" },
  },
  sleep: {
    entry: { start_frame: 1, end_frame: 6, playback: "once" },
    loop: { start_frame: 7, end_frame: 44, playback: "loop" },
    exit: { start_frame: 45, end_frame: 49, playback: "once" },
  },
  greeting: {
    entry: { start_frame: 1, end_frame: 10, playback: "once" },
    loop: { start_frame: 11, end_frame: 34, playback: "loop" },
    exit: { start_frame: 35, end_frame: 44, playback: "once" },
  },
  run: {
    loop: { start_frame: 1, end_frame: 37, playback: "loop" },
  },
  "walk-drawer": {
    walk_loop: { start_frame: 1, end_frame: 78, playback: "loop" },
    reach_pull: { start_frame: 79, end_frame: 87, playback: "once" },
  },
  "drag-land": {
    lift: { start_frame: 1, end_frame: 12, playback: "once" },
    hold: { start_frame: 13, end_frame: 14, playback: "held" },
    land: { start_frame: 15, end_frame: 31, playback: "once" },
  },
  holding_letter: {
    entry: { start_frame: 1, end_frame: 10, playback: "once" },
    loop: { start_frame: 11, end_frame: 34, playback: "loop" },
    exit: { start_frame: 35, end_frame: 44, playback: "once" },
  },
  catch: {
    hover_in: { start_frame: 1, end_frame: 6, playback: "once" },
    hover_loop: { start_frame: 7, end_frame: 18, playback: "loop" },
    drop_catch: { start_frame: 19, end_frame: 38, playback: "once" },
  },
  pending_cue: {
    entry: { start_frame: 1, end_frame: 8, playback: "once" },
    loop: { start_frame: 9, end_frame: 32, playback: "loop" },
    exit: { start_frame: 33, end_frame: 40, playback: "once" },
  },
};

export class ChibiDeskStateMachine {
  constructor(options = {}) {
    this.fps = options.fps ?? 12;
    this.travelThresholdDip = options.travelThresholdDip ?? 140;
    this.runSpeedDipPerSec = options.runSpeedDipPerSec ?? 360;
    this.walkSpeedDipPerSec = options.walkSpeedDipPerSec ?? 160;
    this.standBufferMs = options.standBufferMs ?? 400;
    this.petSizeDip = options.petSizeDip ?? 220;
    this.viewport = { ...(options.viewport ?? { width: 1440, height: 900 }) };
    this.clipsMeta = options.clipsMeta ?? {};
    this.visemeSequence = options.visemeSequence ?? [
      "slight", "open", "round", "open", "slight", "closed",
      "open", "slight", "round", "open", "slight", "closed",
    ];
    this.onEvent = options.onEvent ?? (() => {});

    this.petPos = { ...(options.initialPos ?? { x: 820, y: 480 }) };
    this.facing = "right";
    this.lastNowMs = 0;

    // Context flags
    this.context = {
      pendingTicket: null,
      chatVisible: false,
      focusRunning: false,
      dnd: false,
      pendingMemory: false,
      quiet: false,
      sleeping: false,
    };

    // Active clip & segment state
    this.priority = "P4";
    this.clip = "sit";
    this.segment = "loop";
    this.segmentStartedAt = 0;
    this.phase = "loop"; // normal | stand_buffer | post_land_sit | locomotion | drawer_reach

    // Transient controllers
    this.locomotion = null;
    this.pendingDrawerOpenAt = null;
    this.pendingDrawerCallbackFired = false;
    this.bubble = {
      visible: false,
      text: "",
      topic: null,
      openAt: null,
      dismissAt: null,
      remainingMs: 0,
      hovered: false,
    };
    this.speech = {
      active: false,
      startAt: null,
      endAt: null,
      viseme: "closed",
    };
    this.blink = {
      nextAt: 2600,
      framesLeft: 0,
      lastStepMs: 0,
    };
    this.faceOverride = null; // { emotion, untilMs | null }
    this.queuedProactive = null;
    this.dragState = null;
  }

  setViewport(width, height) {
    this.viewport = { width, height };
    this.petPos = this.clampPos(this.petPos);
  }

  clampPos(pos) {
    const half = this.petSizeDip / 2;
    const minX = half + 8;
    const maxX = Math.max(minX, this.viewport.width - half - 8);
    const minY = half + 54;
    const maxY = Math.max(minY, this.viewport.height - half - 12);
    return {
      x: Math.min(Math.max(pos.x, minX), maxX),
      y: Math.min(Math.max(pos.y, minY), maxY),
    };
  }

  getPetRect() {
    const half = this.petSizeDip / 2;
    return {
      left: this.petPos.x - half,
      right: this.petPos.x + half,
      top: this.petPos.y - half,
      bottom: this.petPos.y + half,
    };
  }

  getSegmentDef(clipId, segName) {
    const segs = this.clipsMeta[clipId]?.segments ?? DEFAULT_SEGMENTS[clipId];
    if (!segs || !segs[segName]) {
      return { start_frame: 1, end_frame: 12, playback: "loop" };
    }
    return segs[segName];
  }

  getSegmentDurationMs(clipId, segName) {
    const def = this.getSegmentDef(clipId, segName);
    const count = Math.max(1, def.end_frame - def.start_frame + 1);
    return (count / this.fps) * 1000;
  }

  enterClip(nowMs, priority, clip, segment, phase = "normal") {
    this.priority = priority;
    this.clip = clip;
    this.segment = segment;
    this.segmentStartedAt = nowMs;
    this.phase = phase;
  }

  resolveBackgroundState(nowMs, useEntry = true) {
    if (this.context.pendingTicket && !this.context.chatVisible && !this.context.dnd && !this.context.quiet) {
      this.enterClip(nowMs, "P2", "holding_letter", useEntry ? "entry" : "loop");
      return;
    }
    if (this.context.focusRunning) {
      this.enterClip(nowMs, "P4", "write", useEntry ? "entry" : "loop");
      return;
    }
    if (this.context.dnd || this.context.pendingMemory) {
      this.enterClip(nowMs, "P4", "pending_cue", useEntry ? "entry" : "loop");
      return;
    }
    if (this.context.sleeping) {
      this.enterClip(nowMs, "P4", "sleep", useEntry ? "entry" : "loop");
      return;
    }
    this.enterClip(nowMs, "P4", "sit", "loop");
  }

  setContext(nowMs, patch) {
    const prev = { ...this.context };
    Object.assign(this.context, patch);
    if (this.context.dnd) {
      this.hideBubble(nowMs);
    }
    // If idle/background or transitioning out of an invalidated P2 holding_letter, reconcile immediately.
    if (this.priority === "P4" || (this.priority === "P2" && (this.context.chatVisible || !this.context.pendingTicket || this.context.dnd || this.context.quiet))) {
      if (
        prev.pendingTicket !== this.context.pendingTicket ||
        prev.chatVisible !== this.context.chatVisible ||
        prev.focusRunning !== this.context.focusRunning ||
        prev.dnd !== this.context.dnd ||
        prev.pendingMemory !== this.context.pendingMemory ||
        prev.quiet !== this.context.quiet ||
        prev.sleeping !== this.context.sleeping
      ) {
        if (this.clip === "write" && !this.context.focusRunning && prev.focusRunning) {
          this.enterClip(nowMs, "P4", "write", "exit");
        } else {
          this.resolveBackgroundState(nowMs, true);
        }
      }
    }
  }

  // --- P0: Hard Real-Time Drag Preemption ---
  beginDrag(nowMs, pointerPos) {
    this.locomotion = null;
    this.pendingDrawerOpenAt = null;
    this.hideBubble(nowMs);
    this.faceOverride = null;
    this.context.sleeping = false;
    this.dragState = {
      offsetX: this.petPos.x - pointerPos.x,
      offsetY: this.petPos.y - pointerPos.y,
    };
    this.enterClip(nowMs, "P0", "drag-land", "lift");
    this.onEvent({ type: "drag_started" });
  }

  moveDrag(nowMs, pointerPos) {
    if (!this.dragState) return;
    this.petPos = this.clampPos({
      x: pointerPos.x + this.dragState.offsetX,
      y: pointerPos.y + this.dragState.offsetY,
    });
  }

  endDrag(nowMs) {
    if (!this.dragState) return;
    this.dragState = null;
    this.enterClip(nowMs, "P0", "drag-land", "land");
    this.onEvent({ type: "drag_released" });
  }

  // --- P1: Drawer Docking & Locomotion ---
  computeDrawerDockPos(drawerRect, side) {
    const half = this.petSizeDip / 2;
    const rawX =
      side === "left"
        ? drawerRect.right + 16 + half
        : drawerRect.left - 16 - half;
    const earMidY = (drawerRect.top + drawerRect.bottom) / 2;
    return this.clampPos({ x: rawX, y: earMidY });
  }

  requestDrawerAction(nowMs, { drawerRect, side, isOpening }) {
    if (this.priority === "P0") return { accepted: false, reason: "p0_active" };
    this.context.sleeping = false;
    const target = this.computeDrawerDockPos(drawerRect, side);
    const dist = Math.hypot(target.x - this.petPos.x, target.y - this.petPos.y);
    this.facing = target.x >= this.petPos.x ? "right" : "left";

    const useRun = dist >= this.travelThresholdDip;
    const speed = useRun ? this.runSpeedDipPerSec : this.walkSpeedDipPerSec;
    this.locomotion = {
      target,
      speed,
      mode: useRun ? "run" : "walk",
      isOpening,
    };
    this.pendingDrawerOpenAt = nowMs + 160;
    this.pendingDrawerCallbackFired = false;

    if (useRun) {
      this.enterClip(nowMs, "P1", "run", "loop", "locomotion");
    } else {
      this.enterClip(nowMs, "P1", "walk-drawer", "walk_loop", "locomotion");
    }
    return { accepted: true, mode: this.locomotion.mode, target, distanceDip: Math.round(dist) };
  }

  // --- P1: Drag-over & Catch Drop ---
  dragOverPet(nowMs) {
    if (this.priority === "P0") return false;
    if (this.clip === "catch" && (this.segment === "hover_in" || this.segment === "hover_loop")) {
      return true;
    }
    this.context.sleeping = false;
    this.faceOverride = { emotion: "surprised", untilMs: null };
    this.enterClip(nowMs, "P1", "catch", "hover_loop");
    return true;
  }

  dragLeavePet(nowMs) {
    if (this.clip === "catch" && (this.segment === "hover_in" || this.segment === "hover_loop")) {
      this.faceOverride = null;
      this.resolveBackgroundState(nowMs, false);
    }
  }

  dropOnPet(nowMs, payload) {
    if (this.priority === "P0") return false;
    this.context.sleeping = false;
    this.faceOverride = { emotion: "happy", untilMs: nowMs + this.getSegmentDurationMs("catch", "drop_catch") };
    this.enterClip(nowMs, "P1", "catch", "drop_catch");
    this.onEvent({ type: "catch_delivered", payload });
    return true;
  }

  // --- P3: Proactive Greeting + Light Bubble + 12fps Lip Sync ---
  triggerProactiveGreeting(nowMs, { text, topic = "daily", emotion = "happy" }) {
    if (this.context.quiet || this.priority === "P0" || this.priority === "P1") {
      return { started: false, reason: this.context.quiet ? "quiet" : "busy" };
    }
    if (this.context.dnd) {
      this.queuedProactive = { text, topic, emotion };
      this.resolveBackgroundState(nowMs, true);
      return { started: false, suppressedBy: "dnd" };
    }
    this.context.sleeping = false;
    const speechMs = Math.max(900, Math.min(2400, (text?.length ?? 8) * 90));
    this.enterClip(nowMs, "P3", "greeting", "entry");
    this.faceOverride = { emotion, untilMs: nowMs + this.getSegmentDurationMs("greeting", "entry") + this.getSegmentDurationMs("greeting", "loop") };
    this.bubble = {
      visible: false,
      text,
      topic,
      openAt: nowMs + 300,
      dismissAt: nowMs + 300 + 5000,
      remainingMs: 5000,
      hovered: false,
    };
    this.speech = {
      active: false,
      startAt: nowMs + 300,
      endAt: nowMs + 300 + speechMs,
      viseme: "closed",
    };
    return { started: true, bubbleOpenAt: this.bubble.openAt, speechEndAt: this.speech.endAt };
  }

  hoverBubble(nowMs, hovered) {
    if (!this.bubble.visible) return;
    if (hovered && !this.bubble.hovered) {
      this.bubble.hovered = true;
      this.bubble.remainingMs = Math.max(0, (this.bubble.dismissAt ?? nowMs) - nowMs);
    } else if (!hovered && this.bubble.hovered) {
      this.bubble.hovered = false;
      this.bubble.dismissAt = nowMs + this.bubble.remainingMs;
    }
  }

  clickBubble(nowMs) {
    const topic = this.bubble.topic;
    this.hideBubble(nowMs);
    if (this.clip === "greeting") {
      this.enterClip(nowMs, "P3", "greeting", "exit");
    }
    this.onEvent({ type: "bubble_clicked", topic });
  }

  hideBubble(nowMs) {
    this.bubble.visible = false;
    this.bubble.openAt = null;
    this.bubble.dismissAt = null;
    this.bubble.hovered = false;
    this.speech.active = false;
    this.speech.viseme = "closed";
  }

  // --- P4 Helpers ---
  setFocusRunning(nowMs, running) {
    this.setContext(nowMs, { focusRunning: running, sleeping: false });
  }

  completeFocus(nowMs) {
    this.context.focusRunning = false;
    return this.triggerProactiveGreeting(nowMs, {
      text: "专注阶段完成啦，先喝口水休息一下吧，前辈。",
      topic: "focus_complete",
      emotion: "happy",
    });
  }

  notifyTodoCompleted(nowMs) {
    this.faceOverride = { emotion: "happy", untilMs: nowMs + 600 };
    // Intentionally does NOT reset body clip or segmentStartedAt!
  }

  enterSleep(nowMs) {
    if (this.priority === "P0" || this.priority === "P1") return;
    this.setContext(nowMs, { sleeping: true });
  }

  clickPet(nowMs) {
    if (this.clip === "holding_letter" && this.context.pendingTicket) {
      const ticket = this.context.pendingTicket;
      this.onEvent({ type: "wake_pending_letter", ticket });
      return "wake_pending_letter";
    }
    if (this.context.sleeping) {
      this.setContext(nowMs, { sleeping: false });
      return "wake_sleep";
    }
    return "pet_pat";
  }

  // --- Deterministic Tick ---
  tick(nowMs) {
    const dtSec = Math.max(0, (nowMs - this.lastNowMs) / 1000);
    this.lastNowMs = nowMs;

    // 1. Non-blocking drawer open trigger at <= 160ms
    if (this.pendingDrawerOpenAt !== null && !this.pendingDrawerCallbackFired && nowMs >= this.pendingDrawerOpenAt) {
      this.pendingDrawerCallbackFired = true;
      this.onEvent({ type: "drawer_contact", isOpening: this.locomotion?.isOpening ?? true });
    }

    // 2. Locomotion update
    if (this.locomotion && this.phase === "locomotion") {
      const dx = this.locomotion.target.x - this.petPos.x;
      const dy = this.locomotion.target.y - this.petPos.y;
      const dist = Math.hypot(dx, dy);
      const step = this.locomotion.speed * dtSec;
      if (dist <= step || dist <= 2) {
        this.petPos = { ...this.locomotion.target };
        this.locomotion = null;
        this.enterClip(nowMs, "P1", "walk-drawer", "reach_pull", "drawer_reach");
        this.onEvent({ type: "drawer_arrived", petPos: { ...this.petPos } });
      } else {
        this.petPos = {
          x: this.petPos.x + (dx / dist) * step,
          y: this.petPos.y + (dy / dist) * step,
        };
      }
    }

    // 3. Bubble & 12fps lip-sync scheduling
    if (this.bubble.openAt !== null && !this.bubble.visible && nowMs >= this.bubble.openAt) {
      this.bubble.visible = true;
      this.bubble.openAt = null;
      this.onEvent({ type: "bubble_opened", text: this.bubble.text, topic: this.bubble.topic });
    }
    if (this.bubble.visible && !this.bubble.hovered && this.bubble.dismissAt !== null && nowMs >= this.bubble.dismissAt) {
      this.hideBubble(nowMs);
      this.onEvent({ type: "bubble_dismissed" });
    }
    if (this.speech.startAt !== null && nowMs >= this.speech.startAt && nowMs < this.speech.endAt) {
      this.speech.active = true;
      const stepIdx = Math.floor(((nowMs - this.speech.startAt) * this.fps) / 1000);
      this.speech.viseme = this.visemeSequence[stepIdx % this.visemeSequence.length];
    } else if (this.speech.endAt !== null && nowMs >= this.speech.endAt) {
      this.speech.active = false;
      this.speech.startAt = null;
      this.speech.endAt = null;
      this.speech.viseme = "closed";
    }

    // 4. Blink & face override expiry
    if (this.faceOverride?.untilMs != null && nowMs >= this.faceOverride.untilMs) {
      this.faceOverride = null;
    }
    if (nowMs - this.blink.lastStepMs >= 1000 / this.fps) {
      this.blink.lastStepMs = nowMs;
      if (this.blink.framesLeft > 0) this.blink.framesLeft--;
      if (nowMs >= this.blink.nextAt) {
        this.blink.framesLeft = 3;
        this.blink.nextAt = nowMs + 2600 + ((nowMs * 37) % 1900);
      }
    }

    // 5. Segment progression & transitions
    const segDef = this.getSegmentDef(this.clip, this.segment);
    const elapsedMs = nowMs - this.segmentStartedAt;
    const durMs = this.getSegmentDurationMs(this.clip, this.segment);

    if (segDef.playback === "once" && elapsedMs >= durMs) {
      if (this.clip === "drag-land" && this.segment === "lift") {
        this.enterClip(nowMs, "P0", "drag-land", "hold");
      } else if (this.clip === "drag-land" && this.segment === "land") {
        this.enterClip(nowMs, "P0", "sit", "entry", "stand_buffer");
      } else if (this.phase === "post_land_sit" && this.clip === "sit" && this.segment === "entry") {
        this.resolveBackgroundState(nowMs, true);
      } else if (this.clip === "walk-drawer" && this.segment === "reach_pull") {
        this.resolveBackgroundState(nowMs, true);
      } else if (this.clip === "catch" && this.segment === "drop_catch") {
        this.faceOverride = null;
        this.resolveBackgroundState(nowMs, true);
      } else if (this.clip === "greeting" && this.segment === "entry") {
        this.enterClip(nowMs, "P3", "greeting", "loop");
      } else if (this.clip === "greeting" && this.segment === "exit") {
        this.faceOverride = null;
        this.resolveBackgroundState(nowMs, true);
      } else if (this.segment === "entry" && ["write", "sleep", "holding_letter", "pending_cue"].includes(this.clip)) {
        this.enterClip(nowMs, this.priority, this.clip, "loop");
      } else if (this.segment === "exit") {
        this.resolveBackgroundState(nowMs, false);
      }
    } else if (this.phase === "stand_buffer" && elapsedMs >= this.standBufferMs) {
      this.enterClip(nowMs, "P0", "sit", "entry", "post_land_sit");
    } else if (this.clip === "greeting" && this.segment === "loop" && !this.speech.active && elapsedMs >= durMs) {
      this.enterClip(nowMs, "P3", "greeting", "exit");
    }

    return this.getSnapshot(nowMs);
  }

  getActiveEmotion() {
    if (this.faceOverride) return this.faceOverride.emotion;
    if (this.clip === "pending_cue") return "shy";
    if (this.clip === "holding_letter") return "ordinary";
    return "ordinary";
  }

  getActiveFaceVariant() {
    const emotion = this.getActiveEmotion();
    if (emotion === "ordinary" && this.blink.framesLeft > 0 && !this.speech.active) {
      return this.blink.framesLeft === 2 ? "ordinary_blink_closed" : "ordinary_blink_half";
    }
    const vis = this.speech.active ? this.speech.viseme : "closed";
    if (vis !== "closed") {
      return `${emotion}_mouth_${vis}`;
    }
    return `${emotion}_closed`;
  }

  getSnapshot(nowMs = this.lastNowMs) {
    const segDef = this.getSegmentDef(this.clip, this.segment);
    const frameCount = Math.max(1, segDef.end_frame - segDef.start_frame + 1);
    const step = Math.floor(((nowMs - this.segmentStartedAt) * this.fps) / 1000);
    let localIdx;
    if (this.phase === "stand_buffer") {
      localIdx = 0;
    } else if (segDef.playback === "loop" || segDef.playback === "held") {
      localIdx = ((step % frameCount) + frameCount) % frameCount;
    } else {
      localIdx = Math.min(frameCount - 1, Math.max(0, step));
    }
    const frameIndex = segDef.start_frame + localIdx;

    return {
      priority: this.priority,
      clip: this.clip,
      segment: this.segment,
      phase: this.phase,
      frameIndex,
      facing: this.facing,
      petPos: { ...this.petPos },
      petRect: this.getPetRect(),
      emotion: this.getActiveEmotion(),
      faceVariant: this.getActiveFaceVariant(),
      speechViseme: this.speech.viseme,
      speechActive: this.speech.active,
      bubble: {
        visible: this.bubble.visible,
        text: this.bubble.text,
        topic: this.bubble.topic,
        hovered: this.bubble.hovered,
      },
      context: { ...this.context },
    };
  }
}
