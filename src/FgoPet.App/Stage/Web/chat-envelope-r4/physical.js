'use strict';

const reducedMotion = StageHost.motion;
const flap = $('#flap'), leatherFlap = $('#closedFlap');
const paper = $('#paper'), sheetMotion = $('#sheetMotion'), stationery = $('#stationery');
let requestedPropState = 'folded', motionTask = null;
let gesture = null, suppressClick = false, stowing = false;
let moveFrame = 0, moveX = 0, moveY = 0;
let offsetX = 0, offsetY = 0, scale = 1;
let regionFrame = 0, regionDeadline = 0, lastRegionAt = 0;

function resizeScene() {
  scale = Math.min(desk.clientWidth / 1080, desk.clientHeight / 760, 1);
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
    if (!node || node.closest('[hidden]') || getComputedStyle(node).visibility !== 'visible') return null;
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
  if ($('#zoomOverlay').classList.contains('is-open')) {
    add(0, 0, desk.clientWidth, desk.clientHeight);
    return regions;
  }
  box($('#closedFootprint'));
  if (envelope.dataset.state === 'folded' && !envelope.dataset.motion && !envelope.dataset.dragging) return regions;
  box($('#back'), 10);
  box($('#paperEdge'));
  const lid = rect(flap);
  if (lid) {
    if (envelope.dataset.state === 'open' && !envelope.dataset.motion) {
      box(flap);
    } else {
      const top = lid.top + lid.height * .07, base = lid.top + lid.height * .96;
      for (let i = 1; i <= 8; i++) {
        const band = (base - top) / 8, half = (lid.width * .45) * i / 8;
        const center = lid.left + lid.width / 2;
        add(center - half, top + (i - 1) * band, center + half, top + i * band);
      }
    }
  }

  box($('#paperUnder2'), 4);
  box($('#paperUnder'), 4);
  box($('#readingSheet'));
  box($('#newCorner'));
  for (const part of $$('.paper-part')) box(part, 4);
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
  if (name !== 'open') {
    if ($('#zoomOverlay').classList.contains('is-open')) closeZoom();
  }
  envelope.dataset.state = name;
  const open = name === 'open';
  paper.hidden = stationery.hidden = !open;
  leatherFlap.inert = name !== 'folded';
  flap.inert = name === 'folded';
  $('#paperEdge').inert = name !== 'flap-open';
  StageTips?.setHelpVisible?.(open);
  if (!open) StageTips?.hideLocal?.();
  if (open) {
    renderPager(shown());
    void refreshHistory({ showErrors: false });
    void StageTips?.trigger?.('letter.compose');
  }
  renderImageTray();
  StageHost.refreshRegions();
}

async function hinge(open, fromProgress = null) {
  envelope.dataset.motion = 'hinge';
  delete envelope.dataset.dragging;
  StageHost.propSound();
  leatherFlap.style.transform = leatherFlap.style.opacity = '';
  flap.style.transform = flap.style.opacity = '';
  $('#paperEdge').style.transform = '';
  trackRegions(360);
  const outgoing = open ? leatherFlap : flap;
  const incoming = open ? flap : leatherFlap;
  if (fromProgress != null && open && fromProgress > 0.5) {
    const inFrom = (1 - fromProgress) * -180;
    const reveal = animation(flap, [{ transform: `rotateX(${inFrom.toFixed(1)}deg)`, opacity: 1 }, { transform: 'rotateX(0deg)', opacity: 1 }], 160, 'ease-out');
    const hideOut = animation(leatherFlap, [{ transform: 'rotateX(90deg)', opacity: 0 }], 160);
    await settle([reveal, hideOut]);
  } else {
    const startDeg = open && fromProgress != null ? Math.min(90, fromProgress * 180) : 0;
    const outEnd = open ? 'rotateX(90deg)' : 'rotateX(-90deg)';
    const inStart = open ? 'rotateX(-90deg)' : 'rotateX(90deg)';
    const durOut = Math.max(45, Math.round(150 * (1 - startDeg / 90)));
    const waiting = animation(incoming, [{ transform: inStart, opacity: 0 }], durOut);
    await settle([animation(outgoing, [{ transform: `rotateX(${startDeg.toFixed(1)}deg)` }, { transform: outEnd }], durOut, 'ease-in')]);
    const reveal = animation(incoming, [{ transform: inStart, opacity: 1 }, { transform: 'rotateX(0deg)', opacity: 1 }], 180, 'ease-out');
    const gone = animation(outgoing, [{ transform: outEnd, opacity: 0 }], 180);
    waiting.cancel();
    await settle([reveal, gone]);
  }
  setScene(open ? 'flap-open' : 'folded');
  delete envelope.dataset.motion;
}

async function foldPaper(open) {
  if (!open && stationery.contains(document.activeElement)) document.activeElement.blur();
  StageHost.propSound('fold');
  envelope.dataset.motion = 'paper';
  paper.hidden = stationery.hidden = true;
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
  if (open && !reducedMotion.matches) {
    const fadeNodes = [stationery, $('#readingSheet'), $('#paperUnder'), $('#paperUnder2'), $('#newCorner')].filter(n => n && !n.hidden);
    const fades = fadeNodes.map(node => animation(node, [{ opacity: 0 }, { opacity: 1 }], 150, 'ease-out'));
    void settle(fades);
  }
  if (open && !state.viewing && !$('#zoomOverlay').classList.contains('is-open')) {
    $('#draft')?.focus({ preventScroll: true });
  }
}

function showProp(target, fromHost = false, fromProgress = null) {
  if (!['folded', 'flap-open', 'open'].includes(target)) return Promise.resolve();
  if (!fromHost && motionTask && !(target === 'open' && requestedPropState === 'flap-open')) return motionTask;
  if (fromHost) stowing = false;
  requestedPropState = target;
  if (motionTask || target === envelope.dataset.state) return motionTask || Promise.resolve();
  motionTask = (async () => {
    let initialProgress = fromProgress;
    while (envelope.dataset.state !== requestedPropState) {
      const scene = envelope.dataset.state, goal = requestedPropState;
      if (scene === 'folded') {
        await hinge(true, initialProgress);
        initialProgress = null;
      }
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

async function animateLetterTurn(direction, applyUpdate) {
  const turnGhost = $('#turnGhost');
  StageHost.propSound();
  if (paper.hidden || !turnGhost || reducedMotion.matches) {
    await applyUpdate();
    return;
  }
  const header = $('.letter-head', stationery);
  const stack = $('#stack', stationery);
  const pager = $('#letterPager', stationery);
  const scrollPos = pageEl.scrollTop;
  const hClone = header.cloneNode(true);
  const sClone = stack.cloneNode(true);
  const pClone = pager.cloneNode(true);
  for (const clone of [hClone, sClone, pClone]) {
    if (clone.id) clone.removeAttribute('id');
    for (const n of clone.querySelectorAll('[id]')) n.removeAttribute('id');
  }
  const pageClone = sClone.firstElementChild;
  if (pageClone) pageClone.classList.add('paper-page-clone');
  turnGhost.replaceChildren(hClone, sClone, pClone);
  turnGhost.style.zIndex = direction === 'prev' ? '36' : '33';
  turnGhost.hidden = false;
  if (pageClone) pageClone.scrollTop = scrollPos;

  await applyUpdate();

  let anims;
  if (direction === 'prev') {
    anims = [
      animation(turnGhost, [
        { transform: 'none', opacity: 1 },
        { transform: 'translate(-96px, -24px) rotate(-6deg)', opacity: 0 }
      ], 310, 'cubic-bezier(.22,.72,.28,1)'),
      animation($('#readingSheet'), [
        { transform: 'translate(-5px, 4px) scale(.985) rotate(-.5deg)', filter: 'brightness(.94)' },
        { transform: 'none', filter: 'none' }
      ], 310, 'ease-out'),
      animation(stationery, [
        { transform: 'translate(-5px, 4px) scale(.985) rotate(-.5deg)', filter: 'brightness(.94)' },
        { transform: 'none', filter: 'none' }
      ], 310, 'ease-out')
    ];
  } else {
    anims = [
      animation(stationery, [
        { transform: 'translate(-90px, -20px) rotate(-5.5deg)', opacity: .25 },
        { transform: 'none', opacity: 1 }
      ], 300, 'cubic-bezier(.22,.72,.28,1)'),
      animation($('#readingSheet'), [
        { transform: 'translate(-90px, -20px) rotate(-5.5deg)', opacity: .25 },
        { transform: 'none', opacity: 1 }
      ], 300, 'cubic-bezier(.22,.72,.28,1)'),
      animation(turnGhost, [
        { transform: 'none', opacity: 1 },
        { transform: 'translate(-4px, 3px) scale(.988)', opacity: 0 }
      ], 300, 'ease-out')
    ];
  }
  trackRegions(330);
  await settle(anims);
  turnGhost.hidden = true;
  turnGhost.replaceChildren();
}

function animateTopSheet(source) {
  if (paper.hidden) return;
  const frames = source === 'history'
    ? [{ transform: 'translateX(-36px) rotate(-4deg)', opacity: .7 }, { transform: 'none', opacity: 1 }]
    : [{ transform: 'translateY(-13px) rotate(1.4deg)', opacity: .57 }, { transform: 'none', opacity: 1 }];
  const motion = [animation($('#readingSheet'), frames, 245), animation(stationery, frames, 245)];
  if (source === 'tear') {
    motion.push(animation($('#paperUnder'), [
      { transform: 'translate(-5px, 4px) rotate(-.6deg)', opacity: 1 },
      { transform: 'translate(-118px, -21px) rotate(-7deg)', opacity: 0, offset: .72 },
      { transform: 'translate(-5px, 4px) rotate(-.6deg)', opacity: 0 }
    ], 245));
  }
  void settle(motion);
  trackRegions(270);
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
  if (handle.classList.contains('letter-head') && event.target.closest('button, a, input, textarea, select, [data-act]')) return;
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
      if (aim.startedLift || (aim.dy < -3 && Math.abs(aim.dy) > Math.abs(aim.dx))) {
        aim.startedLift = true;
        envelope.dataset.dragging = 'lift';
        const p = Math.max(0, Math.min(1, -aim.dy / (170 * scale)));
        aim.liftProgress = p;
        if (p <= 0.5) {
          leatherFlap.style.opacity = '1';
          leatherFlap.style.transform = `rotateX(${(p * 180).toFixed(1)}deg)`;
          flap.style.opacity = '0';
          flap.style.transform = 'rotateX(-90deg)';
        } else {
          leatherFlap.style.opacity = '0';
          leatherFlap.style.transform = 'rotateX(90deg)';
          flap.style.opacity = '1';
          flap.style.transform = `rotateX(${((1 - p) * -180).toFixed(1)}deg)`;
        }
        const peek = Math.max(0, (p - 0.45) / 0.55);
        $('#paperEdge').style.transform = `translateY(${(92 - peek * 20).toFixed(1)}px)`;
      } else if (aim.moved && Math.hypot(aim.dx, aim.dy) > 10) {
        delete envelope.dataset.dragging;
        leatherFlap.style.transform = leatherFlap.style.opacity = '';
        flap.style.transform = flap.style.opacity = '';
        $('#paperEdge').style.transform = '';
        aim.type = 'move';
        moveClosed(event, aim);
      }
      break;
    case 'extract': {
      envelope.dataset.dragging = 'extract';
      const pull = Math.max(0, Math.min(180, -aim.dy / scale));
      aim.pull = pull;
      $('#paperEdge').style.transform = `translateY(${(72 - pull).toFixed(1)}px) scale(${(1 + (pull / 180) * 0.05).toFixed(4)})`;
      break;
    }
    case 'tear':
      if (!isOffline() && !working() && !pending() && !state.viewing) {
        envelope.style.setProperty('--sheet-tug', `translateY(${Math.min(0, Math.max(-29, aim.dy * .32 / scale))}px)`);
      }
      break;
  }
});

function endGesture(event, commit) {
  const aim = gesture;
  if (!aim || aim.id !== event.pointerId) return;
  gesture = null;
  suppressClick = aim.moved;
  delete envelope.dataset.dragging;
  leatherFlap.style.transform = leatherFlap.style.opacity = '';
  flap.style.transform = flap.style.opacity = '';
  $('#paperEdge').style.transform = '';
  envelope.style.removeProperty('--sheet-tug');
  if (aim.type === 'move' && aim.moved && window.chrome?.webview) {
    if (moveFrame) { cancelAnimationFrame(moveFrame); flushMove(); }
    StageHost.call('window.drop', { cancelled: !commit }).catch(() => {});
  }
  if (!commit) return;
  const dx = event.clientX - aim.x, dy = event.clientY - aim.y;
  switch (aim.type) {
    case 'lift':
      if ((aim.liftProgress || 0) >= 0.35 || dy < -45) showProp('flap-open', false, aim.liftProgress || 0);
      break;
    case 'press': if (dy > 16) showProp('folded'); break;
    case 'extract':
      if ((aim.pull || 0) >= 48 || dy < -42) showProp('open');
      break;
    case 'tear': if (-dy > 75) tear(); break;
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

let lastWaxTapAt = 0;
function onWaxOrFlapTap() {
  const now = performance.now();
  const doubleTap = now - lastWaxTapAt < 340;
  lastWaxTapAt = now;
  if (doubleTap && (envelope.dataset.state === 'folded' || envelope.dataset.state === 'flap-open')) {
    showProp('open');
  } else if (envelope.dataset.state === 'folded') {
    showProp('flap-open');
  }
}
$('#wax').onclick = onWaxOrFlapTap;
$('#wax').ondblclick = event => {
  event.stopPropagation();
  if (envelope.dataset.state === 'folded' || envelope.dataset.state === 'flap-open') showProp('open');
};
leatherFlap.ondblclick = event => {
  event.stopPropagation();
  if (envelope.dataset.state === 'folded' || envelope.dataset.state === 'flap-open') showProp('open');
};
flap.onclick = () => showProp('folded');
$('#paperEdge').onclick = () => showProp('open');
$('#backClasp').onclick = stow;
$('#newCorner').onclick = () => tear();

const pagerEl = $('#letterPager');
let pagerSwipe = null;
pagerEl?.addEventListener('pointerdown', event => {
  if (event.button !== 0 || event.target.closest('button')) return;
  pagerSwipe = { id: event.pointerId, x: event.clientX };
  pagerEl.setPointerCapture(event.pointerId);
});
pagerEl?.addEventListener('pointerup', event => {
  if (!pagerSwipe || pagerSwipe.id !== event.pointerId) return;
  const dx = event.clientX - pagerSwipe.x;
  pagerSwipe = null;
  if (dx < -42) void stepLetter(1);
  else if (dx > 42) void stepLetter(-1);
});
pagerEl?.addEventListener('pointercancel', () => { pagerSwipe = null; });
envelope.addEventListener('dblclick', event => {
  if (event.target.closest('#closedFootprint') && !event.target.closest('#closedFlap, #wax')) stow();
});
StageTips?.init?.({
  helpTips: ['letter.compose', 'letter.tear'],
  helpAnchor: '#stationery',
  helpCorner: 'top-right',
  helpOffset: [12, 12],
  tipAnchor: '#stationery',
  tipPlacement: 'bottom-inside-right'
});
StageHost.on('prop.open', event => {
  if (Array.isArray(event.preferences?.seenTips)) StageTips?.syncSeen?.(event.preferences.seenTips);
  showProp(event.initialState, true);
});
StageHost.on('prop.fold', () => {
  if (envelope.dataset.state !== 'folded' && !working() && !pending() && !$('#zoomOverlay').classList.contains('is-open'))
    showProp('folded');
});
