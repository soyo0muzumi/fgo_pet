'use strict';
const $ = selector => document.querySelector(selector);
const drawer = $('#drawer'), slots = $('#slots'), ear = $('#ear');
const names = { focus:'专注', todo:'待办', chat:'信笺', journal:'手记', settings:'设置' };
let side = 'left', expanded = true, compact = false, taken = new Set(), slotDrag, slide = 0;

function call(type, payload, onError) {
  return StageHost.call(type, payload).catch(() => {
    onError?.();
    const message = $('#message');
    message.textContent = '暂时不可用';
    setTimeout(() => { message.textContent = ''; }, 1800);
  });
}

function place(node, [x, y, width, height]) {
  Object.assign(node.style, { left: x + 'px', top: y + 'px', width: width + 'px', height: height + 'px' });
}

function occupancy(items) {
  taken = new Set(items || []);
  for (const slot of slots.children) {
    const unavailable = taken.has(slot.dataset.kind) || slotDrag?.started === true && slotDrag.kind === slot.dataset.kind;
    slot.classList.toggle('taken', unavailable);
    slot.setAttribute('aria-disabled', String(unavailable));
  }
}

function size() {
  const [width, height] = drawerDesign.open;
  const [closedWidth, closedHeight] = drawerDesign.closed;
  const scale = Math.min(1, innerHeight / height, compact ? innerWidth / closedWidth : innerWidth / width);
  const open = !compact && (expanded || slide !== 0);
  const wood = width - closedWidth;
  const anchor = side === 'right' ? innerWidth - width * scale : 0;
  const offset = Math.min(wood * scale, Math.max(0, (expanded ? 0 : wood * scale) - slide));
  const direction = side === 'right' ? 1 : -1;
  const x = anchor + direction * offset;
  drawer.hidden = !open;
  place(drawer, [x + (side === 'right' ? closedWidth * scale : 0), (innerHeight - height * scale) / 2, wood, height]);
  drawer.style.transform = 'scale(' + scale + ')';
  const handleLeft = open
    ? Math.max(0, Math.min(innerWidth - closedWidth * scale, x + drawerDesign.sides[side].handle[0] * scale))
    : side === 'right' ? innerWidth - closedWidth * scale : 0;
  place(ear, [handleLeft, (innerHeight - closedHeight * scale) / 2, closedWidth, closedHeight]);
  ear.style.transform = 'scale(' + scale + ')';
  ear.setAttribute('aria-expanded', String(open));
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
    slots.append(button);
    wireSlot(button);
  }
  document.documentElement.dataset.side = side;
  occupancy(taken);
  size();
}

function setExpanded(value, animate = true) {
  if (expanded === value) { size(); return; }
  expanded = value;
  size();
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
    if (!taken.has(kind) && (!suppressClick || e.detail === 0))
      call('drawer.open', { kind, initialState: 'folded' });
    suppressClick = false;
  };
}

let handleDrag, ignoreHandleClick = false;
function beginHandle(e) {
  if (e.button !== 0 || e.target.closest('.slot')) return;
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
    if (step) call('drawer.move', { dy:step });
  } else {
    slide = dx * (side === 'left' ? 1 : -1);
    size();
  }
}
function endHandle(e) {
  if (!handleDrag) return;
  const motion = handleDrag.mode;
  handleDrag = null;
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
ear.onclick = () => { if (!ignoreHandleClick) setExpanded(!expanded); ignoreHandleClick = false; };
ear.oncontextmenu = event => { event.preventDefault(); call(event.shiftKey ? 'drawer.collect' : 'drawer.side'); };
document.addEventListener('keydown', event => {
  if (event.altKey && event.code === 'KeyD') { event.preventDefault(); setExpanded(!expanded); }
});
addEventListener('resize', size);
StageHost.on('drawer.placement', e => {
  const changed = side !== e.side;
  side = e.side;
  compact = e.compact;
  if (changed) build();
  else size();
  occupancy(e.openProps);
});
StageHost.on('drawer.occupancy', e => occupancy(e.open));
StageHost.on('drawer.dropTarget', e => {
  drawer.classList.toggle('drop-target', !!e.active);
  if (e.active) setExpanded(true, false);
});
build();
StageHost.ready(['#ear', '#drawer']);
