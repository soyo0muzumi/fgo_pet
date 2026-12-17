'use strict';
(() => {
  const web = window.chrome?.webview;
  if (!web || location.hostname !== 'stage-r4.fgopet.invalid' ||
      location.pathname !== '/journal-diary-v5/index.html') return;
  const {call} = StageHost;
  window.JOURNAL_DESKTOP_READER = {
    save: anchor => call('journal.position', anchor),
    read: () => call('journal.read'),
    image: (entryId, assetId) => call('journal.image.read', {entryId, assetId}),
    close: () => call('window.close')
  };

  // Keep clicks on the cover intact until movement crosses the drag threshold.
  const canvas = document.querySelector('#stage-canvas');
  let drag, suppress = false;
  canvas.addEventListener('pointerdown', event => {
    if (event.button !== 0 || !event.isPrimary || event.target.closest('button:not(#cover-open-hit),dialog')) return;
    suppress = false;
    drag = {id:event.pointerId, x:event.screenX, y:event.screenY, active:false};
    event.target.setPointerCapture(event.pointerId);
  });
  canvas.addEventListener('pointermove', event => {
    if (drag?.id !== event.pointerId) return;
    const dx = event.screenX - drag.x, dy = event.screenY - drag.y;
    if (!drag.active && Math.hypot(dx, dy) < 5) return;
    drag.active = true;
    drag.x = event.screenX;
    drag.y = event.screenY;
    if (dx || dy) void call('window.move', {dx,dy}).catch(() => {});
  });
  function finish(event) {
    if (drag?.id !== event.pointerId) return;
    if (drag.active) {
      suppress = true;
      setTimeout(() => { suppress = false; }, 0);
      void call('window.drop', {cancelled:event.type !== 'pointerup'}).catch(() => {});
    }
    drag = null;
  }
  for (const type of ['pointerup','pointercancel','lostpointercapture']) canvas.addEventListener(type,finish);
  canvas.addEventListener('click', e => {
    if (suppress) { e.preventDefault(); e.stopImmediatePropagation(); }
  },true);
})();
