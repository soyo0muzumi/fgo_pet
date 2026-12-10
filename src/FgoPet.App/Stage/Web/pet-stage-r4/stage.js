'use strict';
const $ = selector => document.querySelector(selector);
const pet = $('#pet'), bubble = $('#proactiveBubble'), report = $('#report'), hardReminder = $('#hardReminder');
const portrait = $('#portrait'), defaultPortrait = portrait.src;
let model, player, loadVersion = 0, bubbleId, reminderId, action = 'sit', emotion = 'neutral', mouth = 'closed', held;
let bundleLoad, clipPending = null;
let actionAt = performance.now(), nextFrame = 0, facing = 'right';
let actionAssetMissing = false;
let blinkUntil = 0, emotionMotion, expressionEnd;
let prepareClip, pauseRendering = false, timer;
let hitBands = null, nextHitSample = 0, lastHitKey = null;
const hitCanvas = document.createElement?.('canvas');
if (hitCanvas) hitCanvas.width = hitCanvas.height = 24;
const hitContext = hitCanvas?.getContext?.('2d', { willReadFrequently: true }) || null;
const call = (type, payload) => StageHost.call(type, payload).catch(() => console.warn('STAGE_COMMAND_UNAVAILABLE'));

const clips = {
  idle: ['sit', 'loop'], sit: ['sit', 'loop'], sleep: ['sleep', 'loop'], run: ['run', 'loop'],
  'walk-drawer': ['walk-drawer', 'walk_loop'], write_journal: ['write', 'loop'],
  greet_proactive: ['greeting', 'loop'], greet_ack: ['greeting', 'ack'], greet_exit: ['greeting', 'exit'],
  nod: ['nod', 'once'], thinking: ['thinking', 'loop'], present_prop: ['holding_letter', 'loop'],
  react_touch: ['react_touch', 'once'],
  dragged: ['drag-land', 'hold'], land: ['drag-land', 'land'],
  holding_letter: ['holding_letter', 'loop'], pending_cue: ['pending_cue', 'loop'], catch: ['catch', 'hover_loop']
};
const oneShotActions = new Set(['nod', 'present_prop', 'react_touch', 'greet_ack', 'greet_exit']);
const proxyClips = new Set(['holding_letter', 'pending_cue', 'catch']);
const emotions = { neutral: 'ordinary', happy: 'happy', shy: 'shy', serious: 'thinking',
  troubled: 'thinking', thinking: 'thinking', sleepy: 'sleepy', surprised: 'surprised' };
const effects = { thinking: '…', sleepy: 'zZ', surprised: '!', happy: '✦', shy: '✧' };
const heldIcons = { letter: 'chat-preview.png', carrier: 'chat-preview.png', todo: 'todo-preview.png', focus: 'focus-preview.png', journal: 'journal-preview.png', settings: 'settings-preview.png' };

const diagnostic = id => StageHost.call('character.diagnostic', { id }).catch(() => {
  console.warn(id);
});

function fallback() {
  player = model = null;
  prepareClip = null;
  clipPending = null;
  hitBands = null;
  lastHitKey = null;
  actionAssetMissing = false;
  pet.classList.remove('chibi-live');
  StageHost.refreshRegions?.();
}

async function hydrate() {
  const version = ++loadVersion;
  fallback();
  bundleLoad?.abort();
  const controller = bundleLoad = new AbortController();
  const started = performance.now();
  let data;
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      const response = await fetch('character.bundle', { mode:'same-origin', cache:'no-store', signal:controller.signal });
      if (response.status === 404) return;
      if (!response.ok) throw new Error('STAGE_BUNDLE_UNAVAILABLE');
      data = await response.json();
      break;
    } catch {
      if (version !== loadVersion) return;
      diagnostic(attempt === 0 ? 'STAGE_BUNDLE_RETRY' : 'STAGE_BUNDLE_TRANSPORT_FAILED');
    }
  }
  if (version !== loadVersion || !data) return;
  performance.clearMeasures('character.bundle');
  performance.measure('character.bundle', { start: started, end: performance.now() });
  diagnostic('STAGE_BUNDLE_RECEIVED');
  try {
    const images = { clips: Object.create(null), facePatches: Object.create(null), props: Object.create(null) };
    async function load(uri) {
      if (typeof uri !== 'string' || !uri.startsWith('data:image/png;base64,') && !uri.startsWith('data:image/webp;base64,') &&
          !uri.startsWith('../shared-r4/art/minis/')) throw new Error('STAGE_INVALID_IMAGE');
      const img = new Image();
      img.src = uri;
      await img.decode();
      return img;
    }
    async function imagesFrom(target, sources) {
      await Promise.all(Object.entries(sources || {}).map(async ([id, uri]) => {
        target[id] = await load(uri);
      }));
    }
    const loading = new Map();
    const failed = new Set();
    const clipIds = new Set(data.clipIds);
    let wanted = 'sit';
    function activeFrameSet(id) {
      const segments = data.clips[id]?.segments;
      if (!segments) return null;
      const list = id === 'sit' && segments.loop ? [segments.loop] : Object.values(segments);
      const allowed = new Set();
      for (const seg of list) {
        for (let idx = seg.start_frame; idx <= seg.end_frame; idx++) allowed.add(String(idx));
      }
      return allowed.size > 0 ? allowed : null;
    }
    async function clipImages(id) {
      if (images.clips[id]) return;
      if (!clipIds.has(id)) return;
      if (loading.has(id)) return loading.get(id);
      const loaded = Object.create(null);
      const next = (async () => {
        const response = await fetch('character.bundle?clip=' + encodeURIComponent(id),
          { mode: 'same-origin', cache: 'no-store', signal: controller.signal });
        if (!response.ok) throw new Error('STAGE_CLIP_UNAVAILABLE');
        const frames = await response.json();
        if (version !== loadVersion) return;
        const allowed = activeFrameSet(id);
        const filtered = allowed
          ? Object.fromEntries(Object.entries(frames).filter(([k]) => allowed.has(k)))
          : frames;
        await imagesFrom(loaded, Object.keys(filtered).length > 0 ? filtered : frames);
        if (id === 'sit' || id === wanted) images.clips[id] = loaded;
      })().finally(() => loading.delete(id));
      loading.set(id, next);
      return next;
    }
    prepareClip = id => {
      if (!clipIds.has(id)) {
        if (id === 'holding_letter' || id === 'pending_cue') id = 'sit';
        if (id === 'catch') id = 'greeting';
      }
      wanted = id;
      for (const existing of Object.keys(images.clips)) {
        if (existing !== 'sit' && existing !== id) delete images.clips[existing];
      }
      if (failed.has(id) || !clipIds.has(id)) return false;
      if (images.clips[id]) return false;
      clipPending = id;
      if (!loading.has(id)) clipImages(id).then(() => {
        if (version === loadVersion && wanted === id) {
          if (clipPending === id && clips[action]?.[0] === id) {
            clipPending = null;
            actionAt = performance.now();
          }
          paint(performance.now(), true);
          schedulePaint();
        }
      }).catch(() => {
        if (version !== loadVersion) return;
        if (clipPending === id) clipPending = null;
        failed.add(id);
        diagnostic('STAGE_CHIBI_DECODE_FAILED');
      });
      return true;
    };
    await Promise.all([
      load(data.fgMaskUri).then(img => { images.fgMask = img; }),
      imagesFrom(images.facePatches, data.facePatchUris),
      imagesFrom(images.props, { ...data.propUris,
        letter: data.propUris?.letter || '../shared-r4/art/minis/chat-preview.png',
        journal: '../shared-r4/art/minis/journal-preview.png',
        focus: '../shared-r4/art/minis/focus-preview.png', todo: '../shared-r4/art/minis/todo-preview.png',
        settings: '../shared-r4/art/minis/settings-preview.png'
      }),
      clipImages('sit')
    ]);
    if (version !== loadVersion) return;
    model = { clips: data.clips, faceAtlas: data.faceAtlas, images };
    player = new ChibiCanvasPlayer($('#petCanvas'), model);
    if (paint(performance.now(), true)) {
      pet.classList.add('chibi-live');
      lastHitKey = null;
      StageHost.refreshRegions?.();
      diagnostic('STAGE_CHIBI_READY');
    }
  } catch {
    if (version !== loadVersion) return;
    fallback();
    diagnostic('STAGE_CHIBI_DECODE_FAILED');
  }
}
function frameCadence(action) {
  if (action === 'run') return 1000 / 30;
  return 1000 / (action === 'idle' || action === 'sit' || action === 'sleep' ? 6 : 12);
}

function paint(now, force = false) {
  if (!player || pauseRendering || document.hidden || (!force && now < nextFrame)) return false;
  const frameInterval = 1000 / 12;
  const interval = action === 'run' ? frameInterval / 2.5 : frameInterval;
  const cadence = frameCadence(action);
  nextFrame = force || now - nextFrame >= cadence ? now + cadence : nextFrame + cadence;
  let [clip, segment] = clips[action];
  const clipSegments = model.clips[clip]?.segments;
  if (action === 'greet_ack' && !clipSegments?.ack) {
    segment = clipSegments?.exit ? 'exit' : 'loop';
  } else if (action === 'greet_exit' && !clipSegments?.exit) {
    segment = 'loop';
  }
  let definition = clipSegments?.[segment];
  let atRest = action === 'idle' || action === 'sit';
  const loading = !atRest && prepareClip?.(clip);
  let elapsed = loading ? 0 : now - actionAt;
  if (!atRest && !loading) {
    if (action === 'greet_proactive' && clipSegments?.entry) {
      const entryDef = clipSegments.entry;
      const entryMs = (entryDef.end_frame - entryDef.start_frame + 1) * interval;
      if (elapsed < entryMs) {
        segment = 'entry';
        definition = entryDef;
      } else {
        segment = 'loop';
        definition = clipSegments.loop;
        elapsed -= entryMs;
      }
    } else if (action === 'dragged' && clipSegments) {
      if (dragDir && now < dragDirUntil && clipSegments[dragDir]) {
        segment = dragDir;
        definition = clipSegments[dragDir];
        elapsed = Math.max(0, now - dragDirAt);
      } else if (clipSegments.lift &&
          elapsed < (clipSegments.lift.end_frame - clipSegments.lift.start_frame + 1) * interval) {
        segment = 'lift';
        definition = clipSegments.lift;
      }
    }
  }
  const isOneShot = oneShotActions.has(action) || (action === 'greet_proactive' && !clipSegments?.entry);
  if (proxyClips.has(clip) && !model.images.clips[clip]) {
    if (clip === 'catch' && (elapsed >= 850 || !model.images.clips.greeting)) segment = 'drop_catch';
  } else if (!definition || !model.images.clips[clip]) {
    if (!atRest && !actionAssetMissing && !loading) {
      actionAssetMissing = true;
      diagnostic('STAGE_CHIBI_ACTION_ASSET_MISSING');
    }
    atRest = true;
  } else if (isOneShot &&
      elapsed >= (definition.end_frame - definition.start_frame + 1) * interval) {
    atRest = true;
    elapsed -= (definition.end_frame - definition.start_frame + 1) * interval;
  }
  if (clip === 'catch' && model.images.clips.catch && elapsed >= 850) {
    segment = 'drop_catch';
    definition = model.clips.catch.segments[segment];
    elapsed -= 850;
  }
  if (atRest) {
    [clip, segment] = clips.idle;
    definition = model.clips[clip]?.segments?.[segment];
  }
  definition ??= { start_frame: 1, end_frame: 1, playback: 'once' };
  const span = Math.max(1, definition.end_frame - definition.start_frame + 1);
  const i = Math.max(0, Math.floor(elapsed / interval));
  const loop = definition.playback === 'loop' && (atRest || !isOneShot);
  const frameIndex = definition.start_frame + (loop ? i % span : Math.min(i, span - 1));
  const hasFaceOverlay = Boolean(model.clips[clip]?.face_overlay?.enabled);
  const face = emotion === 'neutral' && action === 'thinking' ? 'thinking' :
    emotion === 'neutral' && action === 'react_touch' && hasFaceOverlay ? 'surprised' : emotions[emotion] || 'ordinary';
  const variant = face + '_' + mouth;
  let eyeVariant;
  if (!StageHost.motion.matches && now < blinkUntil) eyeVariant = face + '_blink_half';
  else if (atRest && face === 'ordinary' && now % 4200 > 4030) eyeVariant = 'ordinary_blink_half';
  else if (face === 'sleepy' && now % 3800 > 2850) eyeVariant = 'sleepy_blink_closed';
  const hasDirectionalDrag = Boolean(model.clips['drag-land']?.segments?.drag_left);
  const renderFacing = clip === 'drag-land' && hasDirectionalDrag ? 'right' : facing;
  const showEffect = now - expressionEnd < 1200 || action === 'thinking' ||
    (action === 'react_touch' && hasFaceOverlay) || face === 'sleepy';
  try {
    player.render({ clip, segment, frameIndex, facing: renderFacing, held, faceVariant: variant, eyeVariant,
      effect: showEffect ? effects[face] : null }, now);
    const scaleValue = pet.style?.getPropertyValue?.('--role-scale') || '1';
    const liveFlag = pet.classList?.contains?.('chibi-live') ? 1 : 0;
    const hitKey = `${clip}|${segment}|${renderFacing}|${scaleValue}|${liveFlag}`;
    if (force || !hitBands || hitKey !== lastHitKey || (!atRest && now >= nextHitSample)) {
      nextHitSample = now + 250;
      if (!hitBands || hitKey !== lastHitKey || !atRest) {
        lastHitKey = hitKey;
        const bands = measureAlpha(player.canvas);
        if (JSON.stringify(bands) !== JSON.stringify(hitBands)) {
          hitBands = bands;
          StageHost.refreshRegions?.();
        }
      }
    }
    return true;
  } catch {
    fallback();
    diagnostic('STAGE_CHIBI_RENDER_FAILED');
    return false;
  }
}
function measureAlpha(source) {
  if (!hitContext) return [];
  const w = hitCanvas.width, h = hitCanvas.height;
  hitContext.clearRect(0, 0, w, h);
  hitContext.drawImage(source, 0, 0, w, h);
  const data = hitContext.getImageData(0, 0, w, h).data;
  const bands = [];
  for (let y = 0; y < h; y++) {
    let start = -1;
    for (let x = 0; x <= w; x++) {
      const opaque = x < w && data[(y * w + x) * 4 + 3] >= 100;
      if (opaque && start < 0) start = x;
      if (!opaque && start >= 0) {
        bands.push([start / w, y / h, (x - start) / w, 1 / h]);
        start = -1;
      }
    }
  }
  return bands.slice(0, 124);
}

function schedulePaint() {
  clearTimeout(timer);
  if (pauseRendering || document.hidden) return;
  timer = setTimeout(() => {
    paint(performance.now());
    schedulePaint();
  }, Math.ceil(frameCadence(action)));
}


let pointer = null, dragged = false, moveRaf = 0;
let dragLastPos = null, dragDir = null, dragDirAt = 0, dragDirUntil = 0;
pet.onpointerdown = event => {
  if (event.button !== 0) return;
  pointer = [event.screenX, event.screenY];
  dragLastPos = [event.screenX ?? 0, event.screenY ?? 0];
  dragDir = null;
  dragDirAt = 0;
  dragDirUntil = 0;
  dragged = false;
  pet.setPointerCapture(event.pointerId);
  call('character.grab');
};
pet.onpointermove = event => {
  if (!pointer || !dragged && Math.hypot(event.screenX - pointer[0], event.screenY - pointer[1]) < 7) return;
  dragged = true;
  if (dragLastPos) {
    const sx = event.screenX ?? dragLastPos[0];
    const sy = event.screenY ?? dragLastPos[1];
    const dx = sx - dragLastPos[0];
    const dy = sy - dragLastPos[1];
    if (Math.hypot(dx, dy) >= 6) {
      dragLastPos = [sx, sy];
      const nextDir = Math.abs(dx) >= Math.abs(dy)
        ? (dx < 0 ? 'drag_left' : 'drag_right')
        : (dy < 0 ? 'drag_up' : 'drag_down');
      const now = performance.now();
      if (nextDir !== dragDir) {
        dragDir = nextDir;
        dragDirAt = now;
      }
      dragDirUntil = now + 260;
    }
  }
  if (!moveRaf) moveRaf = requestAnimationFrame(() => {
    moveRaf = 0;
    if (pointer) call('character.move');
  });
};
function release(event) {
  if (!pointer) return;
  if (moveRaf) { cancelAnimationFrame(moveRaf); moveRaf = 0; }
  if (dragged && event.type === 'pointerup') call('character.move');
  pointer = null;
  dragLastPos = null;
  dragDir = null;
  dragDirUntil = 0;
  call('character.release');
}
pet.onpointerup = pet.onpointercancel = pet.onlostpointercapture = release;
pet.onclick = event => { if (!dragged || event.detail === 0) call('proactive.click'); dragged = false; };
$('#bubbleOpen').onclick = () => call('proactive.open', { id: bubbleId });
$('#bubbleDismiss').onclick = () => call('proactive.dismiss', { id: bubbleId });
$('#reportOpen').onclick = () => call('proactive.click');
$('#reportDismiss').onclick = () => call('report.dismiss');
$('#reminderOpen').onclick = () => call('reminder.open', { id: reminderId });
$('#reminderDismiss').onclick = () => call('reminder.dismiss');

StageHost.on('character.preferences', e => {
  pet.style?.setProperty?.('--role-scale', (e.preferences?.scale || 100) / 100);
  lastHitKey = null;
  if (player) paint(performance.now(), true);
  else StageHost.refreshRegions?.();
});
StageHost.on('character.preview', e => {
  portrait.src = e.image?.startsWith('data:image/png;base64,') ? e.image : defaultPortrait;
  if (!player) { hitBands = null; lastHitKey = null; }
});
portrait.addEventListener?.('load', () => StageHost.refreshRegions?.());
StageHost.on('character.suspend', e => {
  pauseRendering = e.suspended === true;
  if (!pauseRendering && player) {
    pet.classList.toggle('chibi-live', paint(performance.now(), true));
  }
  schedulePaint();
});
StageHost.on('proactive.bubble', e => {
  bubbleId = e.id;
  bubble.hidden = !bubbleId;
  $('#bubbleOpen').textContent = e.text || '';
  StageHost.refreshRegions?.();
});
StageHost.on('character.report', e => { report.hidden = !e.visible; StageHost.refreshRegions?.(); });
StageHost.on('character.reminder', e => {
  reminderId = e.id || null;
  hardReminder.hidden = !e.title;
  $('#reminderOpen').textContent = e.title ? '到点提醒：' + e.title : '';
  StageHost.refreshRegions?.();
});
StageHost.on('character.drop-target', e => { pet.dataset.dropTarget = String(e.active); });
let dropErrorTimer;
StageHost.on('character.drop-error', () => {
  const notice = $('#dropError');
  notice.hidden = false;
  clearTimeout(dropErrorTimer);
  dropErrorTimer = setTimeout(() => { notice.hidden = true; }, 2800);
});
StageHost.on('character.changed', hydrate);
let requestedAction = action;
StageHost.on('character.frame', e => {
  if (!StageHost.motion.matches && (e.emotion !== emotion || (e.facing !== facing && e.action !== 'dragged'))) {
    const changingFace = e.emotion !== emotion;
    emotionMotion?.cancel();
    emotionMotion = pet.animate(
      [{ scale: '1' }, { scale: changingFace ? '1.025 .96' : '.86 1' }, { scale: '1' }],
      { duration: changingFace ? 150 : 60 }
    );
    if (changingFace) {
      expressionEnd = performance.now();
      blinkUntil = expressionEnd + 80;
      setTimeout(() => paint(performance.now(), true), 82);
    }
  }
  if (requestedAction !== e.action) {
    requestedAction = e.action;
    action = Object.hasOwn(clips, e.action) ? e.action : 'idle';
    if (action !== e.action) diagnostic('STAGE_CHIBI_UNKNOWN_ACTION');
    actionAt = performance.now();
    clipPending = null;
    actionAssetMissing = false;
    pet.dataset.state = action;
  }
  ({ emotion, mouth, facing, held } = e);
  pet.dataset.facing = e.facing || 'right';
  pet.dataset.held = e.held || '';
  const sealed = $('#sealed');
  if (e.held && heldIcons[e.held]) sealed.src = '../shared-r4/art/minis/' + heldIcons[e.held];
  else if (e.action === 'holding_letter') sealed.src = '../shared-r4/art/minis/chat-preview.png';
  if (pet.dataset.priority !== 'P' + e.priority) pet.dataset.priority = 'P' + e.priority;
  if (player) {
    paint(performance.now(), true);
    schedulePaint();
  }
});
StageHost.ready(() => {
  const rect = pet.getBoundingClientRect();
  if (!hitBands && !player && portrait.complete && portrait.naturalWidth > 0) hitBands = measureAlpha(portrait);
  const shape = player ? rect : portrait.getBoundingClientRect();
  const regions = hitBands?.length
    ? hitBands.map(([x, y, w, h]) => [shape.x + x * shape.width, shape.y + y * shape.height, w * shape.width, h * shape.height])
    : [[rect.x + rect.width * 0.22, rect.y + rect.height * 0.06, rect.width * 0.56, rect.height * 0.88]];
  for (const panel of [bubble, report, hardReminder]) {
    if (!panel.hidden) {
      const { x, y, width, height } = panel.getBoundingClientRect();
      regions.push([x, y, width, height]);
    }
  }
  return regions;
});
hydrate();
addEventListener?.('pageshow', schedulePaint);
document.addEventListener?.('visibilitychange', schedulePaint);
schedulePaint();
