'use strict';

const reducedMotion = matchMedia('(prefers-reduced-motion: reduce)');
const flap = $('#flap'), leatherFlap = $('#closedFlap');
const paper = $('#paper'), sheetMotion = $('#sheetMotion'), stationery = $('#stationery');
const carrierPreview = $('#carrierPreview'), cards = $$('.carrier');
let requestedPropState = 'folded', motionTask = null, activeCarrier = null;
let gesture = null, suppressClick = false, stowing = false;
let moveFrame = 0, moveX = 0, moveY = 0;
let offsetX = 0, offsetY = 0, scale = 1;
let regionFrame = 0, regionDeadline = 0, lastRegionAt = 0;

function resizeScene() {
  scale = Math.min(desk.clientWidth / 920, desk.clientHeight / 800, 1);
  envelope.style.setProperty('--scale', scale);
  StageHost.refreshRegions();
}
new ResizeObserver(resizeScene).observe(desk);
resizeScene();

function trackRegions(duration) {
  StageHost.refreshRegions();
  if (reducedMotion.matches) return;
  regionDeadline = Math.max(regionDeadline, performance.now() + duration);
  if (regionFrame) return;
  function track(now) {
    if (now - lastRegionAt >= 24 || now >= regionDeadline) {
      StageHost.refreshRegions();
      lastRegionAt = now;
    }
    regionFrame = now < regionDeadline ? requestAnimationFrame(track) : 0;
  }
  regionFrame = requestAnimationFrame(track);
}

function footprintRegions() {
  const regions = [];
  function rect(node) {
    if (node.closest('[hidden]') || getComputedStyle(node).visibility !== 'visible') return null;
    return node.getBoundingClientRect();
  }
  function add(left, top, right, bottom) {
    const x = Math.max(0, left), y = Math.max(0, top);
    const r = Math.min(desk.clientWidth, right), b = Math.min(desk.clientHeight, bottom);
    if (r - x >= 1 && b - y >= 1) regions.push([x, y, r - x, b - y]);
  }
  function box(node, inset = 0) {
    const r = rect(node);
    if (r) add(r.left + scale * inset, r.top + scale * inset, r.right - scale * inset, r.bottom - scale * inset);
  }
  box($('#closedFootprint'));
  if (envelope.dataset.state === 'folded' && !envelope.dataset.motion) return regions;
  box($('#back'), 10);
  box($('#paperEdge'));
  const lid = rect(flap);
  if (lid) {
    // Native hit testing takes rectangles. Bands follow the triangular lid without claiming its corners.
    const top = lid.top + lid.height * .07, base = lid.top + lid.height * .96;
    for (let i = 1; i <= 8; i++) {
      const band = (base - top) / 8, half = (lid.width * .45) * i / 8;
      const center = lid.left + lid.width / 2;
      add(center - half, top + (i - 1) * band, center + half, top + i * band);
    }
  }

  box($('#paperUnder'), 9);
  box($('#readingSheet'), 9);
  box($('#newCorner'));
  box($('#historyTrigger'));
  box($('#latch'));
  for (const part of $$('.paper-part')) box(part, 9);
  for (const element of $$('#historySearch button,#historyQuery,.history-leaf,.history-empty,#load')) box(element);
  const sleeve = rect($('#sleeve'));
  if (sleeve) {
    const boundary = sleeve.right - 8 * scale;
    add(sleeve.left + 8 * scale, sleeve.top + 8 * scale, boundary, sleeve.bottom - 8 * scale);
    for (const card of cards) {
      const r = rect(card);
      if (r) add(Math.max(boundary, r.left + 8 * scale), r.top + 8 * scale, r.right - 8 * scale, r.bottom - 8 * scale);
    }
  }
  return regions;
}

function animation(node, frames, duration, easing = 'cubic-bezier(.24,.7,.25,1)') {
  return node.animate(frames, { duration: reducedMotion.matches ? 1 : duration, easing, fill: 'both' });
}
async function settle(animations) {
  await Promise.allSettled(animations.map(effect => effect.finished));
  for (const effect of animations) effect.cancel();
}

function setScene(name) {
  envelope.dataset.state = name;
  const open = name === 'open';
  paper.hidden = stationery.hidden = $('#carriers').hidden = !open;
  leatherFlap.inert = name !== 'folded';
  flap.inert = name === 'folded';
  $('#paperEdge').inert = name !== 'flap-open';
  if (open) pages.layout();
  StageHost.refreshRegions();
}

async function hinge(open) {
  if (!open) setHistory(false);
  envelope.dataset.motion = 'hinge';
  trackRegions(360);
  const outgoing = open ? leatherFlap : flap;
  const incoming = open ? flap : leatherFlap;
  const waiting = animation(incoming, [{ transform: 'scaleY(0)' }], 154);
  await settle([animation(outgoing, [{ transform: 'scaleY(1)' }, { transform: 'scaleY(0)' }], 154, 'ease-in')]);
  const reveal = animation(incoming, [{ transform: 'scaleY(0)' }, { transform: 'scaleY(1)' }], 182, 'ease-out');
  const gone = animation(outgoing, [{ transform: 'scaleY(0)' }], 182);
  waiting.cancel();
  await settle([reveal, gone]);
  setScene(open ? 'flap-open' : 'folded');
  delete envelope.dataset.motion;
}

async function foldPaper(open) {
  if (!open) {
    setHistory(false);
    selectCarrier(null);
    if (stationery.contains(document.activeElement)) document.activeElement.blur();
  }
  envelope.dataset.motion = 'paper';
  paper.hidden = stationery.hidden = $('#carriers').hidden = true;
  sheetMotion.hidden = false;
  trackRegions(440);
  const first = $('#firstFold'), second = $('#secondFold'), third = $('#thirdFold');
  const direction = open ? 'normal' : 'reverse';
  const parts = [
    [first, [{ transform: 'translateY(17px) rotateX(-79deg)' }, { transform: 'translateY(27px) rotateX(-18deg)', offset: .42 }, { transform: 'none' }]],
    [second, [{ transform: 'rotateX(156deg)' }, { transform: 'rotateX(153deg)', offset: .24 }, { transform: 'rotateX(0)' }]],
    [third, [{ transform: 'rotateX(-160deg)' }, { transform: 'rotateX(-147deg)', offset: .51 }, { transform: 'rotateX(0)' }]]
  ];
  await settle(parts.map(([part, frames]) => part.animate(frames, {
    duration: reducedMotion.matches ? 1 : 415, fill: 'both', direction, easing: 'cubic-bezier(.22,.61,.35,1)'
  })));
  sheetMotion.hidden = true;
  setScene(open ? 'open' : 'flap-open');
  delete envelope.dataset.motion;
}

function showProp(target, fromHost = false) {
  if (!['folded', 'flap-open', 'open'].includes(target)) return Promise.resolve();
  if (!fromHost && motionTask) return motionTask;
  if (fromHost) stowing = false;
  requestedPropState = target;
  if (motionTask || target === envelope.dataset.state) return motionTask || Promise.resolve();
  motionTask = (async () => {
    while (envelope.dataset.state !== requestedPropState) {
      const scene = envelope.dataset.state, goal = requestedPropState;
      if (scene === 'folded') await hinge(true);
      else if (scene === 'open') await foldPaper(false);
      else if (goal === 'open') await foldPaper(true);
      else await hinge(false);
    }
    if (envelope.dataset.state !== 'flap-open') {
      StageHost.call('prop.state', { state: envelope.dataset.state }).catch(() => {});
    }
  })().finally(() => { motionTask = null; });
  return motionTask;
}

function animateTopSheet(source) {
  if (paper.hidden) return;
  const frames = source === 'history'
    ? [{ transform: 'translateX(-36px) rotate(-4deg)', opacity: .7 }, { transform: 'none', opacity: 1 }]
    : [{ transform: 'translateY(-13px) rotate(1.4deg)', opacity: .57 }, { transform: 'none', opacity: 1 }];
  const motion = [animation($('#readingSheet'), frames, 245), animation(stationery, frames, 245)];
  if (source === 'tear') {
    motion.push(animation($('#paperUnder'), [
      { transform: 'translate(-5px, 3px) rotate(-.65deg)', opacity: 1 },
      { transform: 'translate(-118px, -21px) rotate(-7deg)', opacity: 0, offset: .72 },
      { transform: 'translate(-5px, 3px) rotate(-.65deg)', opacity: 0 }
    ], 245));
  }
  void settle(motion);
  trackRegions(270);
}

function selectCarrier(kind) {
  activeCarrier = kind;
  for (const card of cards) card.setAttribute('aria-pressed', String(card.dataset.carrier === kind));
  carrierPreview.hidden = !kind;
  carrierPreview.dataset.kind = kind || '';
  trackRegions(240);
}
for (const card of cards) {
  for (const event of ['pointerenter', 'pointerleave', 'focus', 'blur']) {
    card.addEventListener(event, () => trackRegions(240));
  }
}

async function stow() {
  if (stowing || envelope.dataset.state !== 'folded') return;
  stowing = true;
  try { await StageHost.call('prop.stow'); }
  catch { notify('暂时无法收回信封'); stowing = false; }
}

function flushMove() {
  moveFrame = 0;
  const dx = moveX, dy = moveY;
  moveX = moveY = 0;
  if (dx || dy) StageHost.call('window.move', { dx, dy }).catch(() => {});
}
function moveClosed(event, aim) {
  if (window.chrome?.webview) {
    moveX += event.screenX - aim.sx;
    moveY += event.screenY - aim.sy;
    aim.sx = event.screenX;
    aim.sy = event.screenY;
    if (!moveFrame) moveFrame = requestAnimationFrame(flushMove);
  } else {
    offsetX = aim.offsetX + event.clientX - aim.x;
    offsetY = aim.offsetY + event.clientY - aim.y;
    envelope.style.setProperty('--offset-x', offsetX + 'px');
    envelope.style.setProperty('--offset-y', offsetY + 'px');
    StageHost.refreshRegions();
  }
}

envelope.addEventListener('pointerdown', event => {
  const handle = event.target.closest('[data-gesture]');
  if (event.button !== 0 || !handle || gesture || motionTask) return;
  suppressClick = false;
  gesture = {
    node: handle, type: handle.dataset.gesture, id: event.pointerId,
    x: event.clientX, y: event.clientY, sx: event.screenX, sy: event.screenY,
    offsetX, offsetY, dx: 0, dy: 0, moved: false
  };
  handle.setPointerCapture(event.pointerId);
});
envelope.addEventListener('pointermove', event => {
  const aim = gesture;
  if (!aim || aim.id !== event.pointerId) return;
  if (aim.type !== 'move' || !aim.moved) {
    aim.dx = event.clientX - aim.x;
    aim.dy = event.clientY - aim.y;
    aim.moved ||= Math.hypot(aim.dx, aim.dy) > 5;
  }
  switch (aim.type) {
    case 'move': if (aim.moved) moveClosed(event, aim); break;
    case 'lift':
      if (aim.dy < -3 && Math.abs(aim.dy) > Math.abs(aim.dx)) {
        leatherFlap.style.transform = `scaleY(${1 - Math.min(-aim.dy / 200, .35)})`;
      } else if (aim.moved && Math.hypot(aim.dx, aim.dy) > 10) {
        leatherFlap.style.transform = '';
        aim.type = 'move';
        moveClosed(event, aim);
      }
      break;
    case 'extract':
      $('#paperEdge').style.transform = `translateY(${Math.min(14, Math.max(0, aim.dy / scale))}px)`;
      break;
    case 'tear':
      if (!isOffline() && !working() && !pending() && !state.viewing) {
        envelope.style.setProperty('--sheet-tug', `translateY(${Math.min(0, Math.max(-29, aim.dy * .32 / scale))}px)`);
      }
      break;
    case 'peel':
      envelope.style.setProperty('--peel-tug', `translate(${aim.dx * .38 / scale}px,${aim.dy * .38 / scale}px) rotate(8deg)`);
      break;
    case 'carrier':
      if (aim.dx > 0 && activeCarrier !== aim.node.dataset.carrier) {
        aim.node.style.setProperty('--carrier-pull', Math.min(137, 24 + aim.dx / scale) + 'px');
      }
      break;
  }
});

function endGesture(event, commit) {
  const aim = gesture;
  if (!aim || aim.id !== event.pointerId) return;
  gesture = null;
  suppressClick = aim.moved;
  leatherFlap.style.transform = '';
  $('#paperEdge').style.transform = '';
  envelope.style.removeProperty('--sheet-tug');
  envelope.style.removeProperty('--peel-tug');
  aim.node.style.removeProperty('--carrier-pull');
  if (aim.type === 'move' && aim.moved && window.chrome?.webview) {
    if (moveFrame) { cancelAnimationFrame(moveFrame); flushMove(); }
    StageHost.call('window.drop', { cancelled: !commit }).catch(() => {});
  }
  if (!commit) return;
  const dx = event.clientX - aim.x, dy = event.clientY - aim.y;
  switch (aim.type) {
    case 'lift': if (dy < -20) showProp('flap-open'); break;
    case 'press': if (dy > 16) showProp('folded'); break;
    case 'extract': if (dy > 16) showProp('open'); break;
    case 'history': if (dx < -12) setHistory(true, { pin: true }); break;
    case 'tear': if (-dy > 75) tear(); break;
    case 'peel': if (Math.hypot(dx, dy) > 48) selectCarrier(null); break;
    case 'carrier': if (dx > 18) selectCarrier(aim.node.dataset.carrier); break;
  }
}
envelope.addEventListener('pointerup', event => endGesture(event, true));
envelope.addEventListener('pointercancel', event => endGesture(event, false));
envelope.addEventListener('lostpointercapture', event => endGesture(event, false));
envelope.addEventListener('click', event => {
  if (!event.detail || !suppressClick) return;
  suppressClick = false;
  event.stopImmediatePropagation();
}, true);

$('#wax').onclick = () => {
  if (envelope.dataset.state === 'folded') showProp('flap-open');
};
flap.onclick = () => showProp('folded');
$('#paperEdge').onclick = () => showProp('open');
$('#backClasp').onclick = stow;
$('#newCorner').onclick = () => tear();
$('#peelCorner').onclick = event => { if (event.detail === 0) selectCarrier(null); };
$('#latch').onclick = async () => {
  if (motionTask) await motionTask;
  setHistory(historyPane.hidden, { pin: true });
};
for (const card of cards) {
  card.onclick = () => selectCarrier(activeCarrier === card.dataset.carrier ? null : card.dataset.carrier);
}
envelope.addEventListener('dblclick', event => {
  if (event.target.closest('#closedFootprint,#closedFlap')) stow();
});
StageHost.on('prop.open', event => showProp(event.initialState, true));
