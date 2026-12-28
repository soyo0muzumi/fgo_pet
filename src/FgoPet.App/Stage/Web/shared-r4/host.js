'use strict';
window.StageHost = (() => {
  const web = window.chrome?.webview;
  const calls = new Map(), listeners = new Map();
  let seq = 0;
  web?.addEventListener('message', ({ data }) => {
    if (data?.type === 'command.result') {
      const resolve = calls.get(data.requestId);
      if (resolve) resolve(data);
      return;
    }
    for (const handle of listeners.get(data?.type) || []) handle(data);
  });
  function call(type, payload = {}, timeoutMs = 20000) {
    return new Promise((resolve, reject) => {
      if (!web) { reject(new Error('STAGE_OFFLINE')); return; }
      const requestId = 'r4_' + (++seq);
      const timer = timeoutMs === null ? null :
        setTimeout(() => { calls.delete(requestId); reject(new Error('STAGE_TIMEOUT')); }, timeoutMs);
      calls.set(requestId, response => {
        clearTimeout(timer);
        calls.delete(requestId);
        if (response.success) resolve(response.payload);
        else reject(new Error(response.errorCode || 'STAGE_UNAVAILABLE'));
      });
      web.postMessage({ type, requestId, payload });
    });
  }
  function on(type, handler) {
    if (!listeners.has(type)) listeners.set(type, []);
    listeners.get(type).push(handler);
  }
  let attention;
  let localReducedMotion = false;
  let themeMode = null;
  let surfaceVisible = true;
  const systemMotion = matchMedia('(prefers-reduced-motion: reduce)');
  const systemDark = matchMedia('(prefers-color-scheme: dark)');
  const motion = { get matches() { return localReducedMotion || systemMotion.matches; } };
  function applyTheme(mode) {
    if (!mode || !['system', 'light', 'dark'].includes(mode)) return;
    themeMode = mode;
    const resolved = mode === 'system' ? (systemDark.matches ? 'dark' : 'light') : mode;
    document.documentElement.dataset.theme = resolved;
    window.StageTips?.applyTheme?.(mode);
  }
  systemDark.addEventListener('change', () => {
    if (themeMode === 'system') applyTheme('system');
  });
  if (document.querySelector('link[href$="shared-r4/paper.css"]')) {
    const updatePaperTone = () => {
      const hour = new Date().getHours();
      document.documentElement.toggleAttribute('data-night-paper', hour >= 23 || hour < 5);
    };
    updatePaperTone();
    setInterval(updatePaperTone, 60_000);
  }
  for (const type of ['settings.changed', 'prop.open', 'character.preferences', 'drawer.placement']) {
    on(type, event => {
      if (!event.preferences) return;
      if (event.preferences.theme) applyTheme(event.preferences.theme);
      localReducedMotion = event.preferences.reduceMotion === true;
      document.documentElement.toggleAttribute('data-reduce-motion', localReducedMotion);
      if (motion.matches) attention?.cancel();
    });
  }
  on('prop.visibility', event => {
    surfaceVisible = event?.visible !== false;
  });
  on('prop.attention', () => {
    if (motion.matches) return;
    attention?.cancel();
    attention = document.body.animate([
      { translate: '0' }, { translate: '-2px' }, { translate: '2px' }, { translate: '0' }
    ], { duration: 180, easing: 'ease-out' });
  });

  let capturedMouse;
  document.addEventListener('pointerdown', event => {
    if (event.pointerType !== 'mouse' || event.button !== 0) return;
    const target = event.composedPath().find(node => node.hasPointerCapture?.(event.pointerId));
    capturedMouse = target ? { target, id: event.pointerId } : null;
  });
  document.addEventListener('lostpointercapture', event => {
    if (event.pointerId === capturedMouse?.id) capturedMouse = null;
  });
  on('window.pointerCancel', () => {
    const pointer = capturedMouse;
    capturedMouse = null;
    if (!pointer) return;
    const { target, id } = pointer;
    target.dispatchEvent(new PointerEvent('pointercancel', {
      pointerId: id, pointerType: 'mouse', isPrimary: true, bubbles: true,
    }));
    if (target.hasPointerCapture(id)) target.releasePointerCapture(id);
  });
  let regionSource, frame = 0, resizeObserver;
  let observedNodes = new Set();
  function reportRegions() {
    frame = 0;
    const custom = typeof regionSource === 'function';
    const nodes = new Set(custom ? [document.body] :
      regionSource.flatMap(selector => [...document.querySelectorAll(selector)]));
    for (const node of observedNodes) {
      if (!nodes.has(node)) resizeObserver.unobserve(node);
    }
    for (const node of nodes) {
      if (!observedNodes.has(node)) resizeObserver.observe(node, { box: 'border-box' });
    }
    observedNodes = nodes;

    const customRegions = custom ? regionSource() : [];
    const payload = Array.isArray(customRegions) ? {regions:customRegions} : customRegions;
    if (!custom) {
      for (const node of nodes) {
        if (node.closest('[hidden]')) continue;
        const { x, y, width, height } = node.getBoundingClientRect();
        if (width <= 0 || height <= 0) continue;
        const box = [x, y, width, height];
        payload.regions.push(box);
        if (node.matches('#drawer, #ear')) (payload.drawerRegions ??= []).push(box);
      }
    }
    for (const tipHit of document.querySelectorAll('[data-stage-tip-hit="true"]')) {
      if (tipHit.closest('[hidden],[inert]')) continue;
      if (tipHit.hasAttribute('popover') && !tipHit.matches(':popover-open') && !tipHit.classList.contains('is-open')) continue;
      const { x, y, width, height } = tipHit.getBoundingClientRect();
      const left = Math.max(0, x), top = Math.max(0, y);
      const w = Math.min(innerWidth, x + width) - left, h = Math.min(innerHeight, y + height) - top;
      if (w <= 0 || h <= 0) continue;
      if (!custom && nodes.has(tipHit)) continue;
      payload.regions.push([left, top, w, h]);
    }
    call('window.regions', payload).catch(() => {});
  }
  function refreshRegions() {
    if (regionSource && !frame) frame = requestAnimationFrame(reportRegions);
  }
  function ready(selectorsOrFn) {
    if (!regionSource) {
      resizeObserver = new ResizeObserver(refreshRegions);
      new MutationObserver(refreshRegions).observe(document.body, { subtree: true, childList: true, attributes: true });
      addEventListener('resize', refreshRegions);
      addEventListener('animationend', refreshRegions);
      addEventListener('transitionend', refreshRegions);
    }
    regionSource = selectorsOrFn;
    web?.postMessage({ type: 'ready' });
    refreshRegions();
  }

  // The mechanical focus view has separate native surfaces while its legacy controller still expects #card.
  document.addEventListener('DOMContentLoaded', () => {
    if (!regionSource && document.querySelector('#rigBar') && document.querySelector('#rigShell'))
      ready(['#rigBar', '#rigShell']);
  }, { once: true });
  const propSound = (cue, sessionId) => { void call('prop.sound', { cue, sessionId }).catch(() => {}); };
  return { call, on, ready, refreshRegions, motion, propSound, applyTheme, get visible() { return surfaceVisible; } };
})();
