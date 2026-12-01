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

    const payload = { regions: custom ? regionSource() : [] };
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
  return { call, on, ready, refreshRegions };
})();
