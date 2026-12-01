'use strict';
const $ = selector => document.querySelector(selector);
const pet = $('#pet'), bubble = $('#proactiveBubble'), report = $('#report');
let model, player, loadVersion = 0, bubbleId, action = 'sit', emotion = 'neutral', mouth = 'closed', held;
let bundleLoad;
let actionAt = performance.now(), nextFrame = 0, facing = 'right';
let actionAssetMissing = false;
const call = (type, payload) => StageHost.call(type, payload).catch(() => console.warn('STAGE_COMMAND_UNAVAILABLE'));

const clips = {
  idle: ['sit', 'loop'], sit: ['sit', 'loop'], sleep: ['sleep', 'loop'], run: ['run', 'loop'],
  'walk-drawer': ['walk-drawer', 'walk_loop'], write_journal: ['write', 'loop'], greet_proactive: ['greeting', 'loop'],
  nod: ['nod', 'once'], thinking: ['thinking', 'loop'], present_prop: ['present_prop', 'once'],
  dragged: ['drag-land', 'hold'], land: ['drag-land', 'land'],
  holding_letter: ['holding_letter', 'loop'], pending_cue: ['pending_cue', 'loop'], catch: ['catch', 'hover_loop']
};
const oneShotActions = new Set(['greet_proactive', 'nod', 'present_prop']);
const proxyClips = new Set(['holding_letter', 'pending_cue', 'catch']);
const emotions = { neutral: 'ordinary', happy: 'happy', shy: 'shy', serious: 'troubled', sleepy: 'ordinary', surprised: 'surprised' };
const heldIcons = { letter: 'chat-preview.png', carrier: 'chat-preview.png', todo: 'todo-preview.png', focus: 'focus-preview.png', journal: 'journal-preview.png', settings: 'settings-preview.png' };

const diagnostic = id => StageHost.call('character.diagnostic', { id }).catch(() => {
  console.warn(id);
});

function fallback() {
  player = model = null;
  actionAssetMissing = false;
  pet.classList.remove('chibi-live');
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
      if (typeof uri !== 'string' || !uri.startsWith('data:image/png;base64,') &&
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
    await Promise.all([
      load(data.fgMaskUri).then(img => { images.fgMask = img; }),
      imagesFrom(images.facePatches, data.facePatchUris),
      imagesFrom(images.props, { ...data.propUris,
        letter: data.propUris?.letter || '../shared-r4/art/minis/chat-preview.png',
        journal: '../shared-r4/art/minis/journal-preview.png',
        focus: '../shared-r4/art/minis/focus-preview.png', todo: '../shared-r4/art/minis/todo-preview.png',
        settings: '../shared-r4/art/minis/settings-preview.png'
      }),
      ...Object.entries(clips).map(([, [id]]) => id).filter((id, index, ids) => ids.indexOf(id) === index)
        .filter(id => Object.hasOwn(data.clipPngUris, id))
        .map(id => imagesFrom(images.clips[id] = Object.create(null), data.clipPngUris[id]))
    ]);
    if (version !== loadVersion) return;
    model = { clips: data.clips, faceAtlas: data.faceAtlas, images };
    player = new ChibiCanvasPlayer($('#petCanvas'), model);
    if (paint(performance.now(), true)) {
      pet.classList.add('chibi-live');
      diagnostic('STAGE_CHIBI_READY');
    }
  } catch {
    if (version !== loadVersion) return;
    fallback();
    diagnostic('STAGE_CHIBI_DECODE_FAILED');
  }
}
function paint(now, force = false) {
  if (!player || (!force && now < nextFrame)) return false;
  const interval = 1000 / 12;
  nextFrame = force || now - nextFrame >= interval ? now + interval : nextFrame + interval;
  let [clip, segment] = clips[action];
  let elapsed = now - actionAt;
  let definition = model.clips[clip]?.segments?.[segment];
  let atRest = action === 'idle' || action === 'sit';
  if (proxyClips.has(clip)) {
    if (clip === 'catch' && elapsed >= 850) segment = 'drop_catch';
  } else if (!definition || !model.images.clips[clip]) {
    if (!atRest && !actionAssetMissing) {
      actionAssetMissing = true;
      diagnostic('STAGE_CHIBI_ACTION_ASSET_MISSING');
    }
    atRest = true;
  } else if (oneShotActions.has(action) &&
      elapsed >= (definition.end_frame - definition.start_frame + 1) * interval) {
    atRest = true;
    elapsed -= (definition.end_frame - definition.start_frame + 1) * interval;
  }
  if (atRest) {
    [clip, segment] = clips.idle;
    definition = model.clips[clip]?.segments?.[segment];
  }
  definition ??= { start_frame: 1, end_frame: 1, playback: 'once' };
  const span = Math.max(1, definition.end_frame - definition.start_frame + 1);
  const i = Math.max(0, Math.floor(elapsed / interval));
  const loop = definition.playback === 'loop' && (atRest || !oneShotActions.has(action));
  const frameIndex = definition.start_frame + (loop ? i % span : Math.min(i, span - 1));
  let variant = (emotions[emotion] || 'ordinary') + '_' + mouth;
  if (variant === 'ordinary_closed' && atRest && now % 4200 > 4050) variant = 'ordinary_blink_half';
  try {
    player.render({ clip, segment, frameIndex, facing, held, faceVariant: variant }, now);
    return true;
  } catch {
    fallback();
    diagnostic('STAGE_CHIBI_RENDER_FAILED');
    return false;
  }
}
function tick(now) { paint(now); requestAnimationFrame(tick); }


let pointer = null, dragged = false, moveRaf = 0;
pet.onpointerdown = event => {
  if (event.button !== 0) return;
  pointer = [event.screenX, event.screenY];
  dragged = false;
  pet.setPointerCapture(event.pointerId);
  call('character.grab');
};
pet.onpointermove = event => {
  if (!pointer || !dragged && Math.hypot(event.screenX - pointer[0], event.screenY - pointer[1]) < 7) return;
  dragged = true;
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
  call('character.release');
}
pet.onpointerup = pet.onpointercancel = pet.onlostpointercapture = release;
pet.onclick = event => { if (!dragged || event.detail === 0) call('proactive.click'); dragged = false; };
$('#bubbleOpen').onclick = () => call('proactive.open', { id: bubbleId });
$('#bubbleDismiss').onclick = () => call('proactive.dismiss', { id: bubbleId });
$('#reportOpen').onclick = () => call('proactive.click');
$('#reportDismiss').onclick = () => call('report.dismiss');

StageHost.on('character.preferences', e => pet.style.setProperty('--role-scale', (e.preferences?.scale || 100) / 100));
StageHost.on('proactive.bubble', e => {
  bubbleId = e.id;
  bubble.hidden = !bubbleId;
  $('#bubbleOpen').textContent = e.text || '';
});
StageHost.on('character.report', e => { report.hidden = !e.visible; });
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
  if (requestedAction !== e.action) {
    requestedAction = e.action;
    action = Object.hasOwn(clips, e.action) ? e.action : 'idle';
    if (action !== e.action) diagnostic('STAGE_CHIBI_UNKNOWN_ACTION');
    actionAt = performance.now();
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
});
StageHost.ready(() => {
  const rect = pet.getBoundingClientRect();
  const regions = [[rect.x + rect.width * 0.22, rect.y + rect.height * 0.06, rect.width * 0.56, rect.height * 0.88]];
  for (const panel of [bubble, report]) {
    if (!panel.hidden) {
      const { x, y, width, height } = panel.getBoundingClientRect();
      regions.push([x, y, width, height]);
    }
  }
  return regions;
});
hydrate();
requestAnimationFrame(tick);
