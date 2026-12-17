'use strict';
window.StageTips = (() => {
  const CATALOG = {
    'drawer.first': {
      title: '◇ 桌面文具匣',
      voice: '前辈，常用的桌面文具都收在这只木匣里哦。',
      action: '点一下或直接拖出来',
      kbd: 'Alt+D'
    },
    'focus.shutter': {
      title: '◇ 机械怀表',
      voice: '想换时长的话，表盘滚轮和下方机械窗都能拨动。',
      action: '下拉底盖看机芯与快捷档',
      kbd: '滚轮调分'
    },
    'todo.quick': {
      title: '◇ 亚麻待办夹',
      voice: '想到什么小事，就在顶部一行写下回车，或抽右下铅笔。',
      action: '回车速记 / 点铅笔写详情',
      kbd: 'Ctrl+Alt+T'
    },
    'todo.undo': {
      title: '◇ 底袋暂存条',
      voice: '刚才勾掉的待办已经滑进绿亚麻底袋里啦。',
      action: '误勾了点底袋纸条撤销',
      kbd: '保留 8 秒'
    },
    'letter.compose': {
      title: '◇ 私人信笺',
      voice: '写好信按回车就能寄出，底部翻页栏可翻阅往日信笺。',
      action: 'Enter 寄出 / Shift+Enter 换行',
      kbd: '底部翻页'
    },
    'letter.tear': {
      title: '◇ 另起新笺',
      voice: '聊到新话题时，可以封好这封信另起一张新信纸。',
      action: '点右下「新页」折角或上拉',
      kbd: 'Ctrl+N'
    },
    'journal.reader': {
      title: '◇ 玛修的日记',
      voice: '香槟金丝带翻到月历，蔷薇色丝带带你回到上次读的地方。',
      action: '点页边翻页，扣上搭扣收回',
      kbd: '← →'
    },
    'journal.memo': {
      title: '◇ 玛修的手记',
      voice: '这里保留了以前的备忘。记错的地方，前辈可以直接纠正。',
      action: '点备忘正文原地纠正',
      kbd: '丝带回目录'
    }
  };

  let config = null;
  let card = null;
  let titleEl = null;
  let voiceEl = null;
  let cueEl = null;
  let navEl = null;
  let nextBtn = null;
  let closeBtn = null;
  let helpBtn = null;
  let activeTip = null;
  let activeManual = false;
  let helpIndex = 0;
  let helpVisible = false;
  let seenSet = new Set();
  let returnFocusTo = null;
  let lastTriggerAnchor = null;
  let lastTriggerPlacement = null;
  let anchorObserver = null;
  let observedNodes = new Set();
  const nativePopover = Object.hasOwn(HTMLElement.prototype, 'popover');

  function ensureDom() {
    if (card) return;
    card = document.createElement('aside');
    card.className = 'stage-tip-card';
    card.setAttribute('role', 'dialog');
    card.setAttribute('aria-labelledby', 'stage-tip-title');
    card.setAttribute('data-stage-tip-hit', 'true');
    if (nativePopover) card.setAttribute('popover', 'manual');

    const tape = document.createElement('div');
    tape.className = 'stage-tip-tape';
    tape.setAttribute('aria-hidden', 'true');

    const head = document.createElement('div');
    head.className = 'stage-tip-head';

    titleEl = document.createElement('h2');
    titleEl.id = 'stage-tip-title';
    titleEl.className = 'stage-tip-title';

    navEl = document.createElement('span');
    navEl.className = 'stage-tip-nav';
    navEl.hidden = true;
    nextBtn = document.createElement('button');
    nextBtn.type = 'button';
    nextBtn.className = 'stage-tip-next';
    nextBtn.setAttribute('aria-label', '下一条提示');
    navEl.append(nextBtn);

    closeBtn = document.createElement('button');
    closeBtn.type = 'button';
    closeBtn.className = 'stage-tip-close';
    closeBtn.textContent = '×';
    closeBtn.setAttribute('aria-label', '收起提示');
    closeBtn.title = '收起提示';

    head.append(titleEl, navEl, closeBtn);

    voiceEl = document.createElement('p');
    voiceEl.className = 'stage-tip-voice';

    cueEl = document.createElement('p');
    cueEl.className = 'stage-tip-cue';

    card.append(tape, head, voiceEl, cueEl);
    document.body.append(card);

    closeBtn.addEventListener('click', () => {
      if (activeTip) void dismiss(activeTip, { markSeen: true, restoreFocus: true });
    });

    nextBtn.addEventListener('click', () => {
      const list = config?.helpTips || [];
      if (list.length < 2) return;
      helpIndex = (helpIndex + 1) % list.length;
      void trigger(list[helpIndex], { manual: true, anchor: lastTriggerAnchor, placement: lastTriggerPlacement });
    });

    if (config?.helpTips?.length) {
      helpBtn = document.createElement('button');
      helpBtn.type = 'button';
      helpBtn.className = 'stage-tip-help';
      helpBtn.textContent = '?';
      helpBtn.setAttribute('aria-label', '查看桌面使用提示');
      helpBtn.title = '使用提示';
      helpBtn.setAttribute('data-stage-tip-hit', 'true');
      helpBtn.hidden = true;
      helpBtn.addEventListener('click', () => {
        if (activeTip && activeManual) {
          void dismiss(activeTip, { markSeen: true, restoreFocus: true });
          return;
        }
        void openHelp();
      });
      document.body.append(helpBtn);
    }

    document.addEventListener('keydown', event => {
      if (event.key !== 'Escape' || event.isComposing || event.keyCode === 229 || !activeTip) return;
      event.preventDefault();
      event.stopImmediatePropagation();
      const inside = card.contains(document.activeElement);
      void dismiss(activeTip, { markSeen: true, restoreFocus: inside });
    }, true);

    document.addEventListener('focusin', event => {
      if (!activeTip || card.contains(event.target) || event.target === helpBtn) return;
      if (!(event.target instanceof Element)) return;
      const focusRect = event.target.getBoundingClientRect();
      const tipRect = card.getBoundingClientRect();
      if (overlaps(focusRect, tipRect)) {
        reposition(true);
        if (overlaps(focusRect, card.getBoundingClientRect())) {
          void dismiss(activeTip, { markSeen: false, restoreFocus: false });
        }
      }
    });

    addEventListener('resize', () => {
      positionHelp();
      if (activeTip) reposition();
    });

    document.addEventListener('transitionend', event => {
      if (event.target === card || event.target === helpBtn) return;
      if (helpVisible) positionHelp();
      if (activeTip) reposition();
    });
  }

  function overlaps(a, b) {
    return a.width > 0 && a.height > 0 && b.width > 0 && b.height > 0 &&
      a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
  }

  function resolveNode(target) {
    if (!target) return null;
    if (typeof target === 'string') return document.querySelector(target);
    return target instanceof Element ? target : null;
  }

  function clamp(value, min, max) {
    return Math.min(Math.max(value, min), Math.max(min, max));
  }

  function syncObservers() {
    if (typeof ResizeObserver === 'undefined') return;
    const targets = new Set();
    if (helpVisible) {
      const helpNode = resolveNode(config?.helpAnchor);
      if (helpNode) targets.add(helpNode);
    }
    if (activeTip) {
      const tipNode = resolveNode(lastTriggerAnchor || config?.tipAnchor);
      if (tipNode) targets.add(tipNode);
    }
    if (!anchorObserver && targets.size > 0) {
      anchorObserver = new ResizeObserver(() => {
        if (helpVisible) positionHelp();
        if (activeTip) reposition();
      });
    }
    if (!anchorObserver) return;
    for (const node of observedNodes) {
      if (!targets.has(node)) anchorObserver.unobserve(node);
    }
    for (const node of targets) {
      if (!observedNodes.has(node)) anchorObserver.observe(node);
    }
    observedNodes = targets;
  }

  function positionHelp() {
    if (!helpBtn) return;
    helpBtn.hidden = !helpVisible;
    if (!helpVisible) {
      syncObservers();
      window.StageHost?.refreshRegions?.();
      return;
    }
    syncObservers();
    const anchor = resolveNode(config?.helpAnchor);
    const rect = anchor && !anchor.closest('[hidden],[inert]') ? anchor.getBoundingClientRect() : null;
    const corner = config?.helpCorner || 'top-left';
    const [ox, oy] = config?.helpOffset || [10, 10];
    let x = ox, y = oy;
    if (rect && rect.width > 0 && rect.height > 0) {
      x = corner.includes('right') ? rect.right - 24 - ox : rect.left + ox;
      y = corner.includes('bottom') ? rect.bottom - 24 - oy : rect.top + oy;
    }
    helpBtn.style.left = clamp(Math.round(x), 6, innerWidth - 30) + 'px';
    helpBtn.style.top = clamp(Math.round(y), 6, innerHeight - 30) + 'px';
    window.StageHost?.refreshRegions?.();
  }

  function computeTipCoords(placement, anchorRect, cardRect) {
    const pad = 8;
    const width = cardRect.width || 220;
    const height = cardRect.height || 92;
    if (typeof placement === 'function') {
      const custom = placement(anchorRect, { width, height, innerWidth, innerHeight });
      if (custom) {
        return [
          clamp(Math.round(custom.left), pad, innerWidth - width - pad),
          clamp(Math.round(custom.top), pad, innerHeight - height - pad)
        ];
      }
    }
    const r = anchorRect && anchorRect.width > 0 && anchorRect.height > 0
      ? anchorRect
      : { left: 12, top: 12, right: innerWidth - 12, bottom: innerHeight - 12, width: innerWidth - 24, height: innerHeight - 24 };
    const mode = placement || 'bottom-center';
    let left = r.left + (r.width - width) / 2;
    let top = r.bottom + 10;
    if (mode === 'top-center') top = r.top - height - 10;
    else if (mode === 'bottom-inside') { left = r.left + 10; top = r.bottom - height - 12; }
    else if (mode === 'top-inside-left') { left = r.left + 12; top = r.top + 12; }
    else if (mode === 'top-inside-right') { left = r.right - width - 12; top = r.top + 12; }
    else if (mode === 'bottom-inside-right') { left = r.right - width - 12; top = r.bottom - height - 12; }
    else if (mode === 'right-top') { left = r.right + 10; top = r.top; }
    else if (mode === 'left-top') { left = r.left - width - 10; top = r.top; }
    return [
      clamp(Math.round(left), pad, innerWidth - width - pad),
      clamp(Math.round(top), pad, innerHeight - height - pad)
    ];
  }

  function reposition(flip = false) {
    if (!card || !activeTip) return;
    syncObservers();
    const anchorEl = resolveNode(lastTriggerAnchor || config?.tipAnchor);
    const anchorRect = anchorEl && !anchorEl.closest('[hidden],[inert]') ? anchorEl.getBoundingClientRect() : null;
    const basePlacement = lastTriggerPlacement || config?.tipPlacement || 'top-inside-left';
    const altPlacement = typeof basePlacement === 'string' && basePlacement.includes('bottom')
      ? 'top-inside-left'
      : 'bottom-inside';
    const [left, top] = computeTipCoords(flip ? altPlacement : basePlacement, anchorRect, card.getBoundingClientRect());
    card.style.left = left + 'px';
    card.style.top = top + 'px';
    window.StageHost?.refreshRegions?.();
  }

  function showCard(id, manual) {
    const entry = CATALOG[id];
    if (!entry) return;
    ensureDom();
    activeTip = id;
    activeManual = !!manual;
    const emblem = document.createElement('span');
    emblem.className = 'stage-tip-emblem';
    emblem.setAttribute('aria-hidden', 'true');
    emblem.textContent = '◇';
    titleEl.replaceChildren(emblem, document.createTextNode(entry.title.replace(/^◇\s*/, '')));
    voiceEl.textContent = entry.voice;
    cueEl.replaceChildren();
    const strong = document.createElement('strong');
    strong.textContent = entry.action;
    cueEl.append(strong);
    if (entry.kbd) {
      const kbd = document.createElement('kbd');
      kbd.className = 'stage-tip-kbd';
      kbd.textContent = entry.kbd;
      cueEl.append(kbd);
    }
    const list = config?.helpTips || [];
    const showNav = manual && list.length > 1;
    navEl.hidden = !showNav;
    if (showNav) {
      const idx = Math.max(0, list.indexOf(id));
      helpIndex = idx;
      nextBtn.textContent = `${idx + 1}/${list.length} ›`;
    }
    if (nativePopover) {
      if (!card.matches(':popover-open')) card.showPopover();
    } else {
      card.classList.add('is-open');
    }
    reposition(false);
    if (manual) {
      returnFocusTo = document.activeElement instanceof HTMLElement ? document.activeElement : helpBtn;
      closeBtn.focus({ preventScroll: true });
    }
  }

  function hideCard(restoreFocus = false) {
    if (!card) return;
    const wasOpen = !!activeTip;
    activeTip = null;
    activeManual = false;
    if (nativePopover) {
      if (card.matches(':popover-open')) card.hidePopover();
    } else {
      card.classList.remove('is-open');
    }
    if (wasOpen) {
      syncObservers();
      window.StageHost?.refreshRegions?.();
    }
    if (restoreFocus) {
      const target = helpBtn && !helpBtn.hidden ? helpBtn : returnFocusTo;
      if (target?.isConnected) target.focus({ preventScroll: true });
      returnFocusTo = null;
    }
  }

  async function trigger(id, opts = {}) {
    if (!CATALOG[id]) return false;
    ensureDom();
    const manual = !!opts.manual;
    if (!manual && seenSet.has(id)) return false;
    lastTriggerAnchor = opts.anchor ?? null;
    lastTriggerPlacement = opts.placement ?? null;
    if (!window.chrome?.webview || typeof StageHost === 'undefined') {
      showCard(id, manual);
      return true;
    }
    try {
      const result = await StageHost.call('tips.trigger', { id, manual });
      if (Array.isArray(result?.seenTips)) seenSet = new Set(result.seenTips);
      if (!result?.shown) return false;
      showCard(id, manual);
      return true;
    } catch {
      return false;
    }
  }

  async function dismiss(id, { markSeen = true, restoreFocus = false } = {}) {
    const target = id || activeTip;
    if (!target) return;
    if (activeTip === target) hideCard(restoreFocus);
    if (markSeen) seenSet.add(target);
    if (!window.chrome?.webview || typeof StageHost === 'undefined') return;
    try {
      const result = await StageHost.call('tips.dismiss', { id: target, markSeen });
      if (Array.isArray(result?.seenTips)) seenSet = new Set(result.seenTips);
    } catch { /* ignore */ }
  }

  async function complete(id) {
    if (!id || (!activeTip && seenSet.has(id))) return;
    if (activeTip === id || !seenSet.has(id)) {
      await dismiss(id, { markSeen: true, restoreFocus: false });
    }
  }

  function hideLocal() {
    if (!activeTip) return;
    const current = activeTip;
    hideCard(false);
    if (window.chrome?.webview && typeof StageHost !== 'undefined') {
      StageHost.call('tips.dismiss', { id: current, markSeen: false }).catch(() => {});
    }
  }

  function openHelp() {
    const list = config?.helpTips || [];
    if (!list.length) return Promise.resolve(false);
    const id = list[helpIndex % list.length];
    return trigger(id, { manual: true, anchor: config?.helpCardAnchor || config?.tipAnchor, placement: config?.helpCardPlacement || config?.tipPlacement });
  }

  function applyTheme(theme) {
    if (theme === 'dark' || theme === 'light') {
      document.documentElement.dataset.theme = theme;
    } else if (theme === 'system') {
      const dark = typeof matchMedia === 'function' && matchMedia('(prefers-color-scheme: dark)').matches;
      document.documentElement.dataset.theme = dark ? 'dark' : 'light';
    }
  }

  function syncSeen(list) {
    if (Array.isArray(list)) seenSet = new Set(list);
  }

  function init(options = {}) {
    config = options;
    ensureDom();
    helpVisible = !!options.initialHelpVisible;
    positionHelp();
    if (typeof StageHost !== 'undefined') {
      StageHost.on('tips.hide', event => {
        if (!event?.id || event.id === activeTip) hideCard(false);
      });
      StageHost.on('tips.state', event => syncSeen(event?.seenTips));
      StageHost.on('settings.changed', event => {
        if (event?.preferences?.theme) applyTheme(event.preferences.theme);
        if (Array.isArray(event?.preferences?.seenTips)) syncSeen(event.preferences.seenTips);
      });
    }
  }

  return {
    CATALOG,
    init,
    trigger,
    dismiss,
    complete,
    hideLocal,
    openHelp,
    applyTheme,
    syncSeen,
    setHelpVisible(visible) {
      helpVisible = !!visible;
      positionHelp();
    },
    setHelpAnchor(anchor, corner, offset) {
      if (!config) config = {};
      config.helpAnchor = anchor;
      if (corner) config.helpCorner = corner;
      if (offset) config.helpOffset = offset;
      positionHelp();
    },
    reposition
  };
})();
