'use strict';
const $ = selector => document.querySelector(selector);
const work = $('#work'), drawer = $('#drawer'), slots = $('#slots'), ear = $('#ear'), earMenu = $('#earMenu');
const names = { focus:'专注', todo:'待办', chat:'信笺', journal:'手记', settings:'设置' };
let side = 'left', expanded = true, compact = false, taken = new Set(), slotDrag, slide = 0;
let msgTimer = 0, slideHideTimer = 0, regionUntil = 0, regionTracking = false, tempExpandedForDrop = false;

function showMessage(text) {
  clearTimeout(msgTimer);
  const message = $('#message');
  message.textContent = text || '';
  if (text) msgTimer = setTimeout(() => { message.textContent = ''; }, 2400);
}

function trackDrawerRegions(ms) {
  StageHost.refreshRegions();
  if (StageHost.motion.matches) return;
  regionUntil = Math.max(regionUntil, performance.now() + ms);
  if (regionTracking) return;
  regionTracking = true;
  const tick = now => {
    StageHost.refreshRegions();
    regionTracking = now < regionUntil;
    if (regionTracking) requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
}

function call(type, payload, onError) {
  return StageHost.call(type, payload).catch(() => {
    onError?.();
    showMessage('暂时不可用');
  });
}

function place(node, [x, y, width, height]) {
  Object.assign(node.style, { left: x + 'px', top: y + 'px', width: width + 'px', height: height + 'px' });
}

function occupancy(items) {
  taken = new Set(items || []);
  for (const slot of slots.children) {
    const occupied = taken.has(slot.dataset.kind);
    const dragging = slotDrag?.started === true && slotDrag.kind === slot.dataset.kind;
    slot.classList.toggle('taken', occupied || dragging);
    slot.classList.toggle('occupied', occupied);
    slot.setAttribute('aria-disabled', String(dragging && !occupied));
    const name = names[slot.dataset.kind === 'letter' ? 'chat' : slot.dataset.kind];
    slot.title = occupied ? name + ' · 已在桌面' : name;
    slot.setAttribute('aria-label', slot.title);
  }
}

function size(keepVisible = false) {
  const [width, height] = drawerDesign.open;
  const [closedWidth, closedHeight] = drawerDesign.closed;
  const scale = Math.min(1, innerHeight / height, compact ? innerWidth / closedWidth : innerWidth / width);
  const open = !compact && (expanded || slide !== 0);
  const wood = width - closedWidth;
  const anchor = side === 'right' ? innerWidth - width * scale : 0;
  const offset = Math.min(wood * scale, Math.max(0, (expanded ? 0 : wood * scale) - slide));
  const direction = side === 'right' ? 1 : -1;
  const x = anchor + direction * offset;
  if (open || keepVisible) drawer.hidden = false;
  else drawer.hidden = true;
  place(drawer, [x + (side === 'right' ? closedWidth * scale : 0), (innerHeight - height * scale) / 2, wood, height]);
  drawer.style.transform = 'scale(' + scale + ')';
  const handleLeft = open
    ? Math.max(0, Math.min(innerWidth - closedWidth * scale, x + drawerDesign.sides[side].handle[0] * scale))
    : side === 'right' ? innerWidth - closedWidth * scale : 0;
  place(ear, [handleLeft, (innerHeight - closedHeight * scale) / 2, closedWidth, closedHeight]);
  ear.style.transform = 'scale(' + scale + ')';
  ear.setAttribute('aria-expanded', String(!compact && expanded));
  StageTips.setHelpVisible(!compact && expanded);
  if (compact || !expanded) StageTips.hideLocal();
  if (compact || !expanded) closeEarMenu();
  StageTips.reposition();
}

function build() {
  const design = drawerDesign.sides[side];
  const offset = side === 'right' ? drawerDesign.closed[0] : 0;
  for (const layer of drawer.querySelectorAll(':scope > .layer')) layer.remove();
  slots.replaceChildren();
  for (const layer of design.layers) {
    const img = new Image();
    img.className = 'layer';
    img.alt = '';
    img.dataset.layer = layer.id;
    img.src = layer.file;
    if (layer.id === 'pull') { ear.replaceChildren(img); continue; }
    const [x, y, width, height] = layer.rect;
    const slot = design.slots.find(item => item.id === layer.id);
    if (!slot) {
      place(img, [x - offset, y, width, height]);
      drawer.append(img);
      continue;
    }
    const button = document.createElement('button');
    button.className = 'slot';
    button.dataset.kind = layer.id === 'chat' ? 'letter' : layer.id;
    button.setAttribute('aria-label', names[layer.id]);
    button.title = names[layer.id];
    const [sx, sy, sw, sh] = slot.rect;
    place(button, [sx - offset, sy, sw, sh]);
    place(img, [x - sx, y - sy, width, height]);
    button.append(img);
    const status = document.createElement('span');
    status.className = 'slot-status';
    status.setAttribute('aria-hidden', 'true');
    status.textContent = '已在桌面';
    button.append(status);
    if (layer.id === 'journal') {
      const ribbon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
      ribbon.setAttribute('class', 'journal-ribbon');
      ribbon.setAttribute('viewBox', '0 0 18 25');
      ribbon.setAttribute('aria-hidden', 'true');
      const tail = document.createElementNS(ribbon.namespaceURI, 'path');
      tail.setAttribute('d', 'M2 1H16V22L9 17L2 22Z');
      tail.setAttribute('fill', '#97465A');
      tail.setAttribute('stroke', '#4E2640');
      const shine = document.createElementNS(ribbon.namespaceURI, 'path');
      shine.setAttribute('d', 'M5 2V17');
      shine.setAttribute('stroke', '#D38388');
      ribbon.append(tail, shine);
      button.append(ribbon);
    }
    slots.append(button);
    wireSlot(button);
  }
  document.documentElement.dataset.side = side;
  occupancy(taken);
  size();
}

function setExpanded(value, animate = true) {
  clearTimeout(slideHideTimer);
  if (expanded === value) {
    work.classList.remove('sliding');
    size();
    return;
  }
  const willSlide = animate && !compact && !StageHost.motion.matches;
  work.classList.toggle('sliding', willSlide);
  if (willSlide && !value) {
    drawer.hidden = false;
    void drawer.offsetWidth;
  }
  expanded = value;
  if (willSlide && value) {
    expanded = false;
    size(true);
    void drawer.offsetWidth;
    expanded = true;
  }
  size(willSlide && !value);
  if (willSlide) {
    StageHost.propSound?.(value ? 'open' : 'close');
    trackDrawerRegions(260);
    slideHideTimer = setTimeout(() => {
      work.classList.remove('sliding');
      if (!expanded || compact) drawer.hidden = true;
      StageHost.refreshRegions();
    }, 255);
  }
  if (!expanded) StageTips.complete('drawer.first');
  if (animate && expanded) call('character.action', { id: 'walk-drawer' });
}

function wireSlot(button) {
  let frame = 0, suppressClick = false;
  const kind = button.dataset.kind;
  button.onpointerdown = e => {
    if (e.button !== 0 || !e.isPrimary || slotDrag || taken.has(kind)) return;
    slotDrag = { id:e.pointerId, x:e.clientX, kind, started:false };
    suppressClick = false;
    button.setPointerCapture(e.pointerId);
  };
  button.onpointermove = e => {
    if (slotDrag?.id !== e.pointerId) return;
    const inward = (e.clientX - slotDrag.x) * (side === 'left' ? 1 : -1);
    if (!slotDrag.started && inward > drawerDesign.dragOutDip) {
      const drag = slotDrag;
      slotDrag.started = true;
      suppressClick = true;
      occupancy(taken);
      StageTips.complete('drawer.first');
      call('drawer.drag.start', { kind }, () => {
        if (slotDrag === drag) clearDrag();
      });
    } else if (slotDrag.started && !frame) {
      frame = requestAnimationFrame(() => {
        frame = 0;
        if (slotDrag?.started) call('drawer.drag.move');
      });
    }
  };
  function end(e) {
    if (slotDrag?.id !== e.pointerId) return;
    const drag = slotDrag;
    clearDrag();
    if (!drag.started) return;
    call('drawer.drag.end', { kind: drag.kind, outside: e.type === 'pointerup' });
  }
  function clearDrag() {
    slotDrag = null;
    if (frame) { cancelAnimationFrame(frame); frame = 0; }
    occupancy(taken);
  }
  button.onpointerup = button.onpointercancel = button.onlostpointercapture = end;
  button.onclick = e => {
    StageTips.complete('drawer.first');
    if (!slotDrag?.started && (!suppressClick || e.detail === 0))
      call('drawer.open', { kind, initialState: 'folded' });
    suppressClick = false;
  };
}

let handleDrag, ignoreHandleClick = false, vMoveFrame = 0, vPendingDy = 0;
function flushVerticalMove(persist = false) {
  vMoveFrame = 0;
  const dy = vPendingDy;
  vPendingDy = 0;
  if (dy || persist) call('drawer.move', persist ? { dy, persist: true } : { dy });
}
function beginHandle(e) {
  if (e.button !== 0 || e.target.closest('.slot')) return;
  closeEarMenu();
  work.classList.remove('sliding');
  e.currentTarget.setPointerCapture(e.pointerId);
  handleDrag = { x:e.screenX, y:e.screenY, lastY:e.screenY, mode:e.currentTarget === drawer ? 'v' : null };
  ignoreHandleClick = false;
}
function moveHandle(e) {
  if (!handleDrag) return;
  const dx = e.screenX - handleDrag.x, dy = e.screenY - handleDrag.y;
  if (!handleDrag.mode && Math.hypot(dx, dy) > 7)
    handleDrag.mode = Math.abs(dx) > Math.abs(dy) ? 'h' : 'v';
  if (!handleDrag.mode) return;
  ignoreHandleClick = true;
  if (handleDrag.mode === 'v') {
    const step = e.screenY - handleDrag.lastY;
    handleDrag.lastY = e.screenY;
    if (step) {
      vPendingDy += step;
      if (!vMoveFrame) vMoveFrame = requestAnimationFrame(() => flushVerticalMove(false));
    }
  } else {
    slide = dx * (side === 'left' ? 1 : -1);
    size();
  }
}
function endHandle(e) {
  if (!handleDrag) return;
  const motion = handleDrag.mode;
  handleDrag = null;
  if (motion === 'v') {
    cancelAnimationFrame(vMoveFrame);
    flushVerticalMove(e.type === 'pointerup');
    return;
  }
  const offset = slide;
  slide = 0;
  setExpanded(motion === 'h' && e.type === 'pointerup'
    ? expanded ? offset > -drawerDesign.dragOutDip : offset > drawerDesign.dragOutDip
    : expanded);
}
for (const handle of [ear, drawer]) {
  handle.onpointerdown = beginHandle;
  handle.onpointermove = moveHandle;
  handle.onpointerup = handle.onpointercancel = handle.onlostpointercapture = endHandle;
}
function closeEarMenu() {
  if (!earMenu.hidden) {
    earMenu.hidden = true;
    StageHost.refreshRegions();
  }
}
function openEarMenu() {
  const rect = ear.getBoundingClientRect();
  earMenu.hidden = false;
  const menuW = earMenu.offsetWidth || 120;
  const menuH = earMenu.offsetHeight || 68;
  const left = side === 'right'
    ? Math.max(4, rect.left - menuW - 6)
    : Math.min(innerWidth - menuW - 4, rect.right + 6);
  const top = Math.max(4, Math.min(innerHeight - menuH - 4, rect.top + (rect.height - menuH) / 2));
  earMenu.style.left = left + 'px';
  earMenu.style.top = top + 'px';
  StageHost.refreshRegions();
}
ear.onclick = () => {
  closeEarMenu();
  if (ignoreHandleClick) { ignoreHandleClick = false; return; }
  if (compact) { showMessage('边缘空间被道具占用，移开或先收纳即可展开'); return; }
  setExpanded(!expanded);
};
ear.oncontextmenu = event => {
  event.preventDefault();
  if (event.shiftKey) { closeEarMenu(); call('drawer.collect'); return; }
  if (earMenu.hidden) openEarMenu();
  else closeEarMenu();
};
earMenu.addEventListener('click', event => {
  const item = event.target.closest('button[data-act]');
  if (!item) return;
  closeEarMenu();
  if (item.dataset.act === 'side') call('drawer.side');
  else if (item.dataset.act === 'collect') call('drawer.collect');
});
document.addEventListener('pointerdown', event => {
  if (!earMenu.hidden && !event.target.closest('#earMenu, #ear')) closeEarMenu();
});
document.addEventListener('keydown', event => {
  if (event.key === 'Escape' && !earMenu.hidden) { event.preventDefault(); closeEarMenu(); return; }
  if (event.altKey && event.code === 'KeyD') {
    event.preventDefault();
    if (compact) { showMessage('边缘空间被道具占用，移开或先收纳即可展开'); return; }
    setExpanded(!expanded);
  }
});
addEventListener('resize', size);
StageTips.init({
  helpTips: ['drawer.first'],
  helpAnchor: '#drawer',
  helpCorner: 'top-right',
  helpOffset: [10, 10],
  tipAnchor: '#drawer',
  tipPlacement: 'bottom-inside'
});
StageHost.on('drawer.placement', e => {
  drawer.toggleAttribute('data-journal-unread', e.journalUnread === true);
  const changed = side !== e.side;
  side = e.side;
  compact = e.compact;
  if (e.preferences?.theme) StageTips.applyTheme(e.preferences.theme);
  if (Array.isArray(e.preferences?.seenTips)) StageTips.syncSeen(e.preferences.seenTips);
  if (changed) build();
  else size();
  occupancy(e.openProps);
  if (!compact && expanded) void StageTips.trigger('drawer.first');
});
StageHost.on('drawer.occupancy', e => occupancy(e.open));
StageHost.on('drawer.journalUnread', e => drawer.toggleAttribute('data-journal-unread', e.unread === true));
StageHost.on('drawer.dropTarget', e => {
  const active = !!e.active;
  drawer.classList.toggle('drop-target', active);
  ear.classList.toggle('drop-target', active);
  if (active && !expanded && !compact) {
    tempExpandedForDrop = true;
    setExpanded(true, false);
  } else if (!active && tempExpandedForDrop) {
    tempExpandedForDrop = false;
    setExpanded(false, true);
  }
});
build();
StageHost.ready(['#ear', '#drawer', '#earMenu']);
