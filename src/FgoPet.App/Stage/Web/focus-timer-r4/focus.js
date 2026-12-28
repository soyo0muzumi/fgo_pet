'use strict';

// Registration from Focus-IV motion.json. PNGs are full-stage exports.
const layerDefinitions = [
  ["00-chassis-shell", 0, [5, 8, 800, 539], "static"],
  ["01-bay-floor", 1, [44, 208, 767, 529], "static"],
  ["02a-gear-bg-barrel", 2, [221, 253, 343, 376], "rotate", [282.0, 314.0], 0.25],
  ["02b-gear-g1p", 3, [401, 363, 484, 447], "rotate", [442.0, 405.0], -1.0],
  ["02c-gear-g2", 4, [461, 270, 646, 456], "rotate", [553.0, 362.0], 0.416667],
  ["02d-gear-g5", 5, [390, 256, 490, 356], "rotate", [440.0, 306.0], -0.833333],
  ["03-coil-and-emblem", 6, [103, 334, 402, 452], "static"],
  ["04a-gear-g2p", 7, [501, 310, 605, 415], "rotate", [553.0, 362.0], 0.416667],
  ["04b-gear-g3", 8, [568, 241, 690, 362], "rotate", [629.0, 301.0], -0.357143],
  ["04c-gear-g4", 9, [614, 378, 700, 463], "rotate", [657.0, 420.0], -1.0],
  ["05b-bay-rails", 10, [84, 236, 733, 478], "static"],
  ["05-mid-bridge-r", 11, [537, 276, 730, 456], "static"],
  ["07a-arm-fork", 12, [377, 316, 469, 405], "oscillate", [452.0, 332.0], 6.0],
  ["06-gear-g1-star", 13, [396, 357, 488, 453], "rotate", [442.0, 405.0], -1.0],
  ["06b-g1-hub-static", 14, [424, 387, 460, 423], "static"],
  ["07b-pawl-brake", 15, [476, 280, 550, 320], "oscillate", [534.0, 294.0], 4.0],
  ["08-front-bridge-l", 16, [94, 272, 394, 366], "static"],
  ["09-guide-rods", 17, [63, 208, 753, 520], "slide_y", null, 240],
  ["10-fixed-collars", 18, [59, 292, 756, 475], "static"],
  ["11-bezel", 19, [41, 25, 766, 239], "static"],
  ["12a-btn-ruby-idle", 20, [630, 97, 746, 213], "state_sprite", null, "idle"],
  ["12b-btn-ruby-running", 20, [630, 97, 746, 213], "state_sprite", null, "running"],
  ["12c-btn-ruby-paused", 20, [630, 97, 746, 213], "state_sprite", null, "paused"],
  ["13-shutter", 21, [71, 235, 760, 533], "slide_y", null, 240],
  ["14-fixed-slot", 22, [774, 226, 806, 404], "static"],
  ["15-latch", 23, [766, 262, 823, 335], "slide_y", null, 40],
];

let scale = 0.56;
let stageX = 0;
let stageY = 0;
let stageZoomFrame = 0;
let unfoldClickTimer = 0;
let foldedProp = false;
const closedHeight = 542;
const travel = 240;
const px = value => value + 'px';
const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
const reduceMotion = StageHost.motion;
const byId = id => document.getElementById(id);
const stage = byId('stage');
const drums = byId('drums');
const ruby = byId('ruby');
const reset = byId('reset');
const stow = byId('stow');
const latch = byId('shutterLatch');
const handle = byId('shutterHandle');
const presetSlider = byId('presetSlider');
const presetShuttle = byId('presetShuttle');
const noticeEl = byId('notice');
const presets = [10, 25, 50];
const detentOffsets = [-52, 0, 52];
const barrelAngles = [-56, 0, 56];
const statusOutput = byId('status');
let noticeTimer = 0;
stage.style.setProperty('--stage-scale', scale);

function showNotice(message) {
  clearTimeout(noticeTimer);
  statusOutput.value = message || '';
  if (!message) {
    noticeEl.hidden = true;
    noticeEl.textContent = '';
    return;
  }
  noticeEl.textContent = message;
  noticeEl.hidden = false;
  noticeTimer = setTimeout(() => {
    noticeEl.hidden = true;
    noticeEl.textContent = '';
  }, 3200);
}

const gears = [];
const sprites = new Map();
const sliders = [];
let fork, pawl;

for (const [name, depth, [left, top, right, bottom], motion, pivot, value] of layerDefinitions) {
  const layer = document.createElement('div');
  layer.className = 'layer';
  layer.dataset.layer = name;
  Object.assign(layer.style, {
    left: px(left), top: px(top), width: px(right - left), height: px(bottom - top),
    zIndex: depth
  });
  if (pivot) layer.style.transformOrigin = px(pivot[0] - left) + ' ' + px(pivot[1] - top);
  const image = new Image(825, 778);
  image.src = 'layers/' + name + '.png';
  image.alt = '';
  image.draggable = false;
  image.style.left = px(-left);
  image.style.top = px(-top);
  layer.append(image);

  if (name === '09-guide-rods') {
    const clip = document.createElement('div');
    clip.className = 'rod-clip';
    clip.style.zIndex = depth;
    clip.style.clipPath = 'path("M44 208H767V488Q767 523 735 529H67Q44 525 44 495Z")';
    clip.append(layer);
    stage.insertBefore(clip, drums);
  } else {
    stage.insertBefore(layer, drums);
  }

  if (motion === 'rotate') gears.push({ layer, ratio: value });
  if (motion === 'slide_y') sliders.push({ layer, distance: value });
  if (motion === 'state_sprite') {
    sprites.set(value, layer);
    layer.hidden = value !== 'idle';
  }
  if (name === '07a-arm-fork') fork = { layer, angle: value };
  if (name === '07b-pawl-brake') pawl = { layer, angle: value };
}

// The export already contains ivory faces. Roll numerals only inside the four inset openings.
const columns = [
  ['M10', 156, 86, 10],
  ['M1', 274.5, 86, 1],
  ['S10', 428, 98, 0],
  ['S1', 542.5, 79, 0]
].map(([name, center, width, step]) => {
  const slot = document.createElement('div');
  slot.id = name;
  slot.className = 'drum';
  slot.style.left = px(center - width / 2);
  slot.style.width = px(width);
  const track = document.createElement('div');
  track.className = 'drum-track';
  track.setAttribute('aria-hidden', 'true');
  slot.append(track);
  drums.append(slot);
  if (step) {
    slot.tabIndex = 0;
    slot.setAttribute('role', 'spinbutton');
    slot.setAttribute('aria-label', step === 10 ? '分钟十位' : '分钟个位');
    slot.setAttribute('aria-valuemin', '0');
    slot.setAttribute('aria-valuemax', '9');
  } else {
    slot.setAttribute('aria-hidden', 'true');
  }
  return { slot, track, step, digit: '' };
});

function digitCell(digit) {
  const cell = document.createElement('span');
  cell.className = 'digit';
  cell.textContent = digit;
  return cell;
}

let minutes = 25;
let focusStatus = 'idle';
let ready = false;
let busy = false;
let polling = false;
let revision = 0;
let mechanismKey = '';

function showDigits(seconds, direction = -1, rewind = false) {
  const display = clamp(Math.floor(seconds), 0, 5999);
  const digits = String(Math.floor(display / 60)).padStart(2, '0') + String(display % 60).padStart(2, '0');
  columns.forEach((column, index) => {
    const { slot, track, digit: previous } = column;
    const digit = digits[index];
    if (digit === previous && !rewind) return;
    column.digit = digit;
    column.animation?.cancel();
    if (column.step) slot.setAttribute('aria-valuenow', digit);
    if (!previous || reduceMotion.matches) {
      track.replaceChildren(digitCell(digit));
      return;
    }

    const offset = percent => ({ transform: 'translateY(' + percent + '%)' });
    let frames;
    if (rewind) {
      track.replaceChildren(digitCell(previous), digitCell('0'), digitCell(digit));
      frames = [offset(0), { ...offset(-100), offset: .4 }, { ...offset(-204), offset: .86 }, offset(-200)];
    } else if (direction > 0) {
      track.replaceChildren(digitCell(digit), digitCell(previous));
      frames = [offset(-100), offset(0)];
    } else {
      track.replaceChildren(digitCell(previous), digitCell(digit));
      frames = [offset(0), offset(-100)];
    }
    const animation = track.animate(frames, {
      duration: rewind ? 390 : 165, easing: 'cubic-bezier(.25,.7,.2,1)', fill: 'forwards'
    });
    column.animation = animation;
    animation.onfinish = () => {
      track.replaceChildren(digitCell(digit));
      animation.cancel();
    };
  });
}

function rotate(part, angle, duration) {
  const from = getComputedStyle(part.layer).transform;
  part.animation?.cancel();
  part.animation = part.layer.animate(
    [{ transform: from }, { transform: 'rotate(' + angle + 'deg)' }],
    { duration: reduceMotion.matches ? 0 : duration, easing: 'ease-out', fill: 'forwards' }
  );
}

function showMechanism(elapsed) {
  const base = barrelAngles[detent()];
  const key = focusStatus + ':' + elapsed + ':' + base;
  if (key === mechanismKey) return;
  mechanismKey = key;

  for (const gear of gears) {
    // Consecutive angles preserve full turns across the 360 degree boundary.
    const angle = elapsed * 36 * gear.ratio + (gear.layer.dataset.layer === '02a-gear-bg-barrel' ? base : 0);
    const previous = gear.angle ?? angle;
    const from = focusStatus === 'idle' ? previous % 360 : previous;
    gear.animation?.cancel();
    gear.animation = gear.layer.animate(
      [{ transform: 'rotate(' + from + 'deg)' }, { transform: 'rotate(' + angle + 'deg)' }],
      { duration: reduceMotion.matches || Math.abs(angle - from) > 360 ? 0 : 180,
        easing: 'ease-out', fill: 'forwards' }
    );
    gear.angle = angle;
  }
  if (focusStatus === 'running' && !reduceMotion.matches) {
    fork.animation?.cancel();
    fork.animation = fork.layer.animate(
      [{ transform: 'rotate(0deg)' }, { transform: 'rotate(' + fork.angle + 'deg)' }, { transform: 'rotate(0deg)' }],
      { duration: 250, easing: 'ease-in-out' }
    );
  } else {
    fork.animation?.cancel();
  }
  const lockAngle = focusStatus === 'paused' ? pawl.angle : 0;
  if (pawl.lockAngle !== lockAngle) {
    rotate(pawl, lockAngle, 105);
    pawl.lockAngle = lockAngle;
  }
}

const actions = {
  idle: ['start', '开始专注'],
  running: ['pause', '暂停专注'],
  paused: ['resume', '继续专注']
};

function updateControls() {
  const idle = focusStatus === 'idle';
  const actionsDisabled = !ready || busy;
  if (ruby.disabled !== actionsDisabled) ruby.disabled = actionsDisabled;
  if (reset.disabled !== (actionsDisabled || idle)) reset.disabled = actionsDisabled || idle;
  const drumsDisabled = String(actionsDisabled || !idle);
  if (presetSlider.getAttribute('aria-disabled') !== drumsDisabled) presetSlider.setAttribute('aria-disabled', drumsDisabled);
  presetSlider.toggleAttribute('data-locked', !idle);
  for (const { slot, step } of columns) {
    if (step && slot.getAttribute('aria-disabled') !== drumsDisabled) slot.setAttribute('aria-disabled', drumsDisabled);
  }
}

function render(state, rewind = false) {
  focusStatus = state.status;
  if (!ready || focusStatus !== 'idle') minutes = clamp(state.presetMinutes, 5, 99);
  ready = true;
  const idle = focusStatus === 'idle';
  const seconds = idle ? minutes * 60 : state.remainingSeconds;
  showDigits(seconds, -1, rewind);
  showMechanism(idle ? 0 : Math.max(0, state.presetMinutes * 60 - seconds));
  paintPreset();
  if (ruby.getAttribute('aria-label') !== actions[focusStatus][1]) {
    ruby.setAttribute('aria-label', actions[focusStatus][1]);
  }
  for (const [name, sprite] of sprites) {
    if (sprite.hidden !== (name !== focusStatus)) sprite.hidden = name !== focusStatus;
  }
  updateControls();
  if (statusOutput.value && !noticeEl.textContent) statusOutput.value = '';
}

async function refresh() {
  if (polling || busy || document.hidden) return;
  polling = true;
  const generation = revision;
  try {
    const state = await StageHost.call('focus.state');
    if (generation === revision) render(state);
  } catch {
    if (generation === revision) showNotice('专注状态暂不可用');
  } finally {
    polling = false;
  }
}

async function command(action, extra = {}) {
  if (busy || !ready) return;
  if (action === 'start') void StageTips.complete('focus.shutter');
  busy = true;
  revision++;
  updateControls();
  let failed = false;
  try {
    const payload = action === 'start' ? { command: action, minutes, ...extra } : { command: action, ...extra };
    const next = await StageHost.call('focus.command', payload);
    render(next, action === 'stop');
    if (['start','pause','resume','stop'].includes(action)) StageHost.propSound('button');
  } catch {
    failed = true;
    showNotice('无法切换专注状态');
  } finally {
    busy = false;
    updateControls();
  }
  if (failed) refresh();
}

ruby.addEventListener('click', () => {
  if (foldedProp) { setFolded(false, true); return; }
  command(actions[focusStatus][0]);
});
reset.addEventListener('click', () => {
  if (foldedProp) { setFolded(false, true); return; }
  command('stop');
});

function adjustMinutes(delta) {
  if (!ready || busy || focusStatus !== 'idle' || !delta) return;
  // The shared FocusPreset contract accepts a minimum of five minutes.
  const next = clamp(minutes + delta, 5, 99);
  if (next === minutes) return;
  minutes = next;
  StageHost.propSound();
  showDigits(minutes * 60, Math.sign(delta));
  showMechanism(0);
  paintPreset();
}

function detent() {
  return minutes <= 17 ? 0 : minutes <= 37 ? 1 : 2;
}

function paintPreset() {
  const nearest = detent();
  presetShuttle.setAttribute('transform', 'translate(' + detentOffsets[nearest] + ' 0)');
  const value = presets[nearest];
  presetSlider.setAttribute('aria-valuenow', String(value));
  presetSlider.setAttribute('aria-valuetext', value === minutes ? value + ' 分钟' : '自定 ' + minutes + ' 分钟');
}

function choosePreset(index) {
  if (presetSlider.hidden) return;
  if (presetSlider.getAttribute('aria-disabled') === 'true') {
    if (!reduceMotion.matches) presetShuttle.animate(
      [{ translate: '0' }, { translate: '-3px' }, { translate: '3px' }, { translate: '0' }], 125
    );
    return;
  }
  adjustMinutes(presets[clamp(index, 0, presets.length - 1)] - minutes);
}

let presetPointer;
function pointPreset(event) {
  const track = presetSlider.getBoundingClientRect();
  choosePreset(Math.round(((event.clientX - track.left) / scale - 22) / 52));
}
presetSlider.addEventListener('pointerdown', event => {
  if (!event.isPrimary || event.button !== 0) return;
  presetPointer = event.pointerId;
  presetSlider.setPointerCapture(presetPointer);
  pointPreset(event);
});
presetSlider.addEventListener('pointermove', event => {
  if (presetPointer === event.pointerId && focusStatus === 'idle') pointPreset(event);
});
presetSlider.addEventListener('lostpointercapture', () => { presetPointer = null; });
presetSlider.addEventListener('keydown', event => {
  const steps = { ArrowLeft: -1, ArrowDown: -1, ArrowRight: 1, ArrowUp: 1 };
  const index = event.key === 'Home' ? 0 : event.key === 'End' ? 2 :
    Object.hasOwn(steps, event.key) ? detent() + steps[event.key] : null;
  if (index === null) return;
  event.preventDefault();
  choosePreset(index);
});

for (const { slot, step } of columns.filter(column => column.step)) {
  let drag;
  let wheelDelta = 0;
  let lastWheel = 0;
  slot.addEventListener('wheel', event => {
    if (!ready || busy || focusStatus !== 'idle' || !event.deltaY) return;
    event.preventDefault();
    if (event.deltaMode !== WheelEvent.DOM_DELTA_PIXEL || Math.abs(event.deltaY) >= 48) {
      wheelDelta = 0;
      adjustMinutes(-Math.sign(event.deltaY) * step);
      return;
    }
    if (event.timeStamp - lastWheel > 180) wheelDelta = 0;
    lastWheel = event.timeStamp;
    wheelDelta += event.deltaY;
    const ticks = Math.trunc(wheelDelta / 48);
    wheelDelta -= ticks * 48;
    adjustMinutes(-ticks * step);
  }, { passive: false });
  slot.addEventListener('keydown', event => {
    if (event.key !== 'ArrowUp' && event.key !== 'ArrowDown') return;
    event.preventDefault();
    adjustMinutes((event.key === 'ArrowUp' ? 1 : -1) * step);
  });
  slot.addEventListener('pointerdown', event => {
    if (!event.isPrimary || event.button !== 0 || slot.getAttribute('aria-disabled') !== 'false') return;
    drag = { pointer: event.pointerId, y: event.clientY, ticks: 0 };
    slot.setPointerCapture(event.pointerId);
  });
  slot.addEventListener('pointermove', event => {
    if (event.pointerId !== drag?.pointer) return;
    const ticks = Math.trunc((drag.y - event.clientY) / (36 * scale));
    adjustMinutes((ticks - drag.ticks) * step);
    drag.ticks = ticks;
  });
  slot.addEventListener('lostpointercapture', () => { drag = null; });
}

let shutter = 0;
let shutterTarget = 0;
let shutterFrame = 0;

function paintShutter(position) {
  shutter = position;
  stage.style.setProperty('--body-height', px(closedHeight + position));
  for (const { layer, distance } of sliders) {
    layer.style.transform = 'translateY(' + px(position * distance / travel) + ')';
  }
  latch.style.transform = 'translateY(' + px(position / 6) + ')';
  handle.style.transform = 'translateY(' + px(position) + ')';
  noticeEl.style.transform = 'translate(-50%, ' + px(position) + ')';
  stow.hidden = position > 0;
  presetSlider.hidden = position < 96;
  StageHost.refreshRegions();
}

function targetPlacement(folded = foldedProp) {
  const height = folded ? closedHeight : 533 + travel;
  const targetScale = Math.min(folded ? 0.32 : 0.56, innerWidth / 825, innerHeight / height);
  return {
    scale: targetScale,
    x: folded ? (innerWidth - 825 * targetScale) / 2 : 0,
    y: folded ? (innerHeight - height * targetScale) / 2 : 0
  };
}

function applyStagePlacement(x, y, nextScale) {
  stageX = x;
  stageY = y;
  scale = nextScale;
  stage.style.setProperty('--stage-x', px(x));
  stage.style.setProperty('--stage-y', px(y));
  stage.style.setProperty('--stage-scale', nextScale);
  StageHost.refreshRegions();
}

function sizeStage() {
  const { x, y, scale: nextScale } = targetPlacement(foldedProp);
  cancelAnimationFrame(stageZoomFrame);
  applyStagePlacement(x, y, nextScale);
}

function setFolded(nextFolded, animate = true, publish = true) {
  clearTimeout(unfoldClickTimer);
  cancelAnimationFrame(stageZoomFrame);
  const changed = foldedProp !== nextFolded;
  foldedProp = nextFolded;
  stage.dataset.state = nextFolded ? 'folded' : 'open';
  StageTips.setHelpVisible(!nextFolded);
  if (nextFolded) StageTips.hideLocal();
  const target = targetPlacement(nextFolded);
  if (!animate || reduceMotion.matches || (stageX === target.x && stageY === target.y && scale === target.scale)) {
    applyStagePlacement(target.x, target.y, target.scale);
  } else {
    const startX = stageX, startY = stageY, startScale = scale;
    const started = performance.now();
    const step = now => {
      const progress = clamp((now - started) / 280, 0, 1);
      const eased = 1 - (1 - progress) ** 3;
      applyStagePlacement(
        startX + (target.x - startX) * eased,
        startY + (target.y - startY) * eased,
        startScale + (target.scale - startScale) * eased
      );
      if (progress < 1) stageZoomFrame = requestAnimationFrame(step);
    };
    stageZoomFrame = requestAnimationFrame(step);
  }
  if (changed && publish) {
    StageHost.call('prop.state', { state: nextFolded ? 'folded' : 'open' }).catch(() => {});
  }
  if (!nextFolded) {
    void StageTips.trigger('focus.shutter');
    refresh();
  }
}

function settleShutter(target, animate = true) {
  cancelAnimationFrame(shutterFrame);
  shutterTarget = target;
  if (target > 0) {
    if (foldedProp) setFolded(false, true);
    void StageTips.complete('focus.shutter');
  }
  for (const control of [latch, handle]) control.setAttribute('aria-expanded', String(target > 0));
  if (!animate || reduceMotion.matches || target === shutter) {
    paintShutter(target);
    return;
  }
  const start = shutter;
  const started = performance.now();
  function animate(now) {
    const progress = clamp((now - started) / 210, 0, 1);
    paintShutter(start + (target - start) * (1 - (1 - progress) ** 3));
    if (progress < 1) shutterFrame = requestAnimationFrame(animate);
  }
  shutterFrame = requestAnimationFrame(animate);
}

function toggleShutter() {
  settleShutter(shutterTarget > 0 ? 0 : travel);
}

for (const control of [latch, handle]) {
  let drag;
  control.addEventListener('click', event => {
    if (event.detail === 0) toggleShutter();
  });
  control.addEventListener('pointerdown', event => {
    if (!event.isPrimary || event.button !== 0) return;
    cancelAnimationFrame(shutterFrame);
    drag = { pointer: event.pointerId, y: event.clientY, start: shutter, moved: false };
    control.setPointerCapture(event.pointerId);
  });
  control.addEventListener('pointermove', event => {
    if (event.pointerId !== drag?.pointer) return;
    const delta = (event.clientY - drag.y) / scale;
    if (Math.abs(delta) >= 5) {
      drag.moved = true;
      if (foldedProp) setFolded(false, true);
      void StageTips.complete('focus.shutter');
    }
    if (drag.moved) paintShutter(clamp(drag.start + delta, 0, travel));
  });
  control.addEventListener('pointerup', event => {
    if (event.pointerId !== drag?.pointer) return;
    if (drag.moved) settleShutter(Math.round(shutter / (travel / 2)) * (travel / 2));
    else toggleShutter();
    drag = null;
  });
  control.addEventListener('lostpointercapture', () => {
    if (drag) settleShutter(shutterTarget);
    drag = null;
  });
}

function stowProp() {
  clearTimeout(unfoldClickTimer);
  StageTips.hideLocal();
  StageHost.call('prop.stow').catch(() => showNotice('无法收纳怀表'));
}

stow.addEventListener('dblclick', stowProp);
stow.addEventListener('click', event => { if (event.detail === 0) stowProp(); });
stage.addEventListener('click', event => {
  if (suppressStageClick) { suppressStageClick = false; return; }
  if (!foldedProp || event.detail !== 1 || event.target.closest('button, .drum')) return;
  clearTimeout(unfoldClickTimer);
  unfoldClickTimer = setTimeout(() => { if (foldedProp) setFolded(false, true); }, 220);
});
stage.addEventListener('dblclick', event => {
  clearTimeout(unfoldClickTimer);
  if (shutter <= 0 && shutterTarget <= 0 && !event.target.closest('button, .drum')) stowProp();
});

document.addEventListener('keydown', event => {
  if (event.key !== 'Escape') return;
  event.preventDefault();
  if (shutter > 0 || shutterTarget > 0) settleShutter(0);
  else if (!foldedProp) setFolded(true, true);
});

let windowDrag;
let suppressStageClick = false;
let moveFrame = 0;
let movePending = Promise.resolve();
let dx = 0;
let dy = 0;

function flushMove() {
  moveFrame = 0;
  if (!dx && !dy) return;
  const delta = { dx, dy };
  dx = dy = 0;
  movePending = movePending.then(() => StageHost.call('window.move', delta)).catch(() => {});
}

stage.addEventListener('pointerdown', event => {
  if (!event.isPrimary || event.button !== 0 || event.target.closest('button, .drum, #presetSlider')) return;
  windowDrag = { pointer: event.pointerId, x: event.screenX, y: event.screenY, moved: false };
  stage.setPointerCapture(event.pointerId);
});
stage.addEventListener('pointermove', event => {
  if (event.pointerId !== windowDrag?.pointer) return;
  const nextX = event.screenX - windowDrag.x;
  const nextY = event.screenY - windowDrag.y;
  if (!windowDrag.moved && Math.hypot(nextX, nextY) < 3) return;
  windowDrag.moved = true;
  dx += nextX;
  dy += nextY;
  windowDrag.x = event.screenX;
  windowDrag.y = event.screenY;
  if (!moveFrame) moveFrame = requestAnimationFrame(flushMove);
});
async function endWindowDrag(event) {
  if (event.pointerId !== windowDrag?.pointer) return;
  const moved = windowDrag.moved;
  windowDrag = null;
  if (!moved) return;
  suppressStageClick = true;
  setTimeout(() => { suppressStageClick = false; }, 0);
  cancelAnimationFrame(moveFrame);
  flushMove();
  await movePending;
  StageHost.call('window.drop', { cancelled: event.type !== 'pointerup' }).catch(() => {});
}
stage.addEventListener('pointerup', endWindowDrag);
stage.addEventListener('pointercancel', endWindowDrag);
stage.addEventListener('lostpointercapture', endWindowDrag);

for (const [control, hint] of [
  [ruby, '按下红宝石开始、暂停或继续专注'],
  [reset, '按下左键复位'],
  [latch, '点击或上下拨动铜栓'],
  [handle, '点击或上下拖动把手'],
  [stow, '双击底扣收纳'],
  [columns[0].slot, '滚动或拨动调整十分钟'],
  [columns[1].slot, '滚动或拨动调整一分钟']
]) {
  let timer;
  let shown = false;
  control.addEventListener('pointerenter', event => {
    if (shown || event.pointerType !== 'mouse') return;
    timer = setTimeout(() => {
      control.title = hint;
      shown = true;
    }, 600);
  });
  control.addEventListener('pointerleave', () => {
    clearTimeout(timer);
    control.removeAttribute('title');
  });
}

StageTips.init({
  helpTips: ['focus.shutter'],
  helpAnchor: '#stage',
  helpCorner: 'top-left',
  helpOffset: [10, 10],
  tipAnchor: '#stage',
  tipPlacement: rect => ({ left: (rect?.left ?? 0) + 10, top: (rect?.top ?? 0) + 162 })
});
async function syncTipPreferences() {
  try {
    const state = await StageHost.call('stage.state');
    if (state?.preferences?.theme) StageTips.applyTheme(state.preferences.theme);
    if (Array.isArray(state?.preferences?.seenTips)) StageTips.syncSeen(state.preferences.seenTips);
  } catch { /* ignore */ }
}
StageHost.ready(() => {
  const { x, y, width } = stage.getBoundingClientRect();
  const regions = [[x, y, width, closedHeight * scale]];
  // Below the chassis only the moving shutter occupies the window.
  if (533 + shutter > closedHeight) {
    regions.push([x + 71 * scale, y + closedHeight * scale, (760 - 71) * scale,
      (533 + shutter - closedHeight) * scale]);
  }
  return regions;
});
StageHost.on('prop.open', event => {
  const isFolded = event.initialState === 'folded';
  settleShutter(0, false);
  setFolded(isFolded, false, false);
  refresh();
  void syncTipPreferences().then(() => {
    if (!isFolded) void StageTips.trigger('focus.shutter');
  });
});
StageHost.on('prop.fold', () => {
  if (!foldedProp) {
    settleShutter(0, false);
    setFolded(true, true);
  }
});
StageHost.on('prop.visibility', event => {
  if (event?.visible !== false) refresh();
});
addEventListener('resize', sizeStage);
sizeStage();
document.addEventListener('visibilitychange', refresh);
showDigits(minutes * 60);
updateControls();
refresh();
setInterval(() => { if (StageHost.visible) refresh(); }, 500);
