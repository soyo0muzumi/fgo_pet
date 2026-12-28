"use strict";

(() => {
  const LAYOUT = window.JOURNAL_LAYOUT;

  const reader = window.JOURNAL_DESKTOP_READER;

  const $ = (sel, root = document) => root.querySelector(sel);
  const safe = (s) =>
    String(s ?? '').replace(/[&<>"']/g, (c) => ({
      '&': '&amp;',
      '<': '&lt;',
      '>': '&gt;',
      '"': '&quot;',
      "'": '&#39;',
    }[c]));

  const prefersReducedMotion = () => StageHost.motion.matches;

  if (!reader) return;
  const state = { isOpen:false, isAnimating:false, spreadIndex:1, data:{spreads:[]} };
  const preloadedFrames = new Map();
  preloadFrameList(LAYOUT.animations.openFrames);
  preloadFrameList(LAYOUT.animations.turnFrames);
  let processObserver;
  function preloadFrameList(list) {
    for (const src of list) {
      if (preloadedFrames.has(src)) continue;
      const im = new Image();
      im.src = src;
      preloadedFrames.set(src, im);
    }
  }

  function playSequence(frames, { reverse = false, durationMs = 520, onProgress, onFrame }) {
    const seq = reverse ? [...frames].reverse() : frames;
    if (prefersReducedMotion() || seq.length === 0) {
      onProgress?.(1);
      return Promise.resolve();
    }
    return new Promise((resolve) => {
      const start = performance.now();
      let lastIdx = -1;
      function step(now) {
        const p = Math.min(1, (now - start) / durationMs);
        const idx = Math.min(seq.length - 1, Math.floor(p * seq.length));
        if (idx !== lastIdx) {
          lastIdx = idx;
          onFrame?.(seq[idx], idx, p);
        }
        onProgress?.(p);
        if (p < 1) {
          requestAnimationFrame(step);
        } else {
          resolve();
        }
      }
      requestAnimationFrame(step);
    });
  }

  const MONTH_NAMES_EN = [
    'January', 'February', 'March', 'April', 'May', 'June',
    'July', 'August', 'September', 'October', 'November', 'December',
  ];
  const MONTH_NAMES_SHORT = ['JAN', 'FEB', 'MAR', 'APR', 'MAY', 'JUN', 'JUL', 'AUG', 'SEP', 'OCT', 'NOV', 'DEC'];
  const DOW_NAMES_SHORT = ['SUN', 'MON', 'TUE', 'WED', 'THU', 'FRI', 'SAT'];

  function isLeapYear(year) {
    return (year % 4 === 0 && year % 100 !== 0) || year % 400 === 0;
  }

  function getDaysInMonth(year, month) {
    if (typeof Temporal !== 'undefined') {
      try {
        return Temporal.PlainYearMonth.from({ year, month, calendar: 'iso8601' }).daysInMonth;
      } catch {
        // Fallback below
      }
    }
    if (month === 2) return isLeapYear(year) ? 29 : 28;
    return [4, 6, 9, 11].includes(month) ? 30 : 31;
  }

  // Tomohiko Sakamoto's algorithm (returns 0=SUN..6=SAT for Gregorian dates)
  function sakamotoDow(year, month, day) {
    const t = [0, 3, 2, 5, 0, 3, 5, 1, 4, 6, 2, 4];
    const y = month < 3 ? year - 1 : year;
    return (y + Math.floor(y / 4) - Math.floor(y / 100) + Math.floor(y / 400) + t[month - 1] + day) % 7;
  }

  function parsePlainDate(dateStr) {
    if (typeof dateStr !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(dateStr)) return null;
    if (typeof Temporal !== 'undefined') {
      try {
        const pd = Temporal.PlainDate.from(dateStr);
        const dayOfWeekSun0 = pd.dayOfWeek % 7;
        return {
          year: pd.year,
          month: pd.month,
          day: pd.day,
          dayOfWeekSun0,
          monthTag: `${MONTH_NAMES_SHORT[pd.month - 1]} / ${DOW_NAMES_SHORT[dayOfWeekSun0]}`,
        };
      } catch {
        return null;
      }
    }
    const year = Number(dateStr.slice(0, 4));
    const month = Number(dateStr.slice(5, 7));
    const day = Number(dateStr.slice(8, 10));
    if (month < 1 || month > 12) return null;
    const maxDay = getDaysInMonth(year, month);
    if (day < 1 || day > maxDay) return null;
    const dayOfWeekSun0 = sakamotoDow(year, month, day);
    return {
      year,
      month,
      day,
      dayOfWeekSun0,
      monthTag: `${MONTH_NAMES_SHORT[month - 1]} / ${DOW_NAMES_SHORT[dayOfWeekSun0]}`,
    };
  }

  function parseYearMonth(ym) {
    if (typeof ym === 'string' && /^\d{4}-\d{2}$/.test(ym)) {
      const year = Number(ym.slice(0, 4));
      const month = Number(ym.slice(5, 7));
      if (year >= 1 && year <= 9999 && month >= 1 && month <= 12) {
        return { year, month };
      }
    }
    return { year: 2026, month: 12 };
  }

  function formatYearMonth(year, month) {
    return `${String(year).padStart(4, '0')}-${String(month).padStart(2, '0')}`;
  }

  function shiftYearMonth(ym, deltaMonths) {
    const { year, month } = parseYearMonth(ym);
    if (typeof Temporal !== 'undefined') {
      try {
        const pym = Temporal.PlainYearMonth.from({ year, month, calendar: 'iso8601' });
        const shifted = deltaMonths >= 0
          ? pym.add({ months: deltaMonths })
          : pym.subtract({ months: -deltaMonths });
        return formatYearMonth(shifted.year, shifted.month);
      } catch {
        // Fallback below
      }
    }
    const total = year * 12 + (month - 1) + deltaMonths;
    const nextYear = Math.max(1, Math.min(9999, Math.floor(total / 12)));
    const nextMonth = ((total % 12) + 12) % 12 + 1;
    return formatYearMonth(nextYear, nextMonth);
  }

  function getMonthMeta(ym) {
    const { year, month } = parseYearMonth(ym);
    const normYm = formatYearMonth(year, month);
    const first = parsePlainDate(`${normYm}-01`);
    const firstCol = first ? (first.dayOfWeekSun0 + 6) % 7 : 0;
    return {
      ym: normYm,
      year,
      month,
      label: MONTH_NAMES_EN[month - 1],
      prev: shiftYearMonth(normYm, -1),
      next: shiftYearMonth(normYm, 1),
      prevYear: shiftYearMonth(normYm, -12),
      nextYear: shiftYearMonth(normYm, 12),
      firstCol,
      days: getDaysInMonth(year, month),
      markers: getMonthMarkers(normYm),
    };
  }

  // --- Unified Physical Geometry & Scale ---
  const CROP_W = 1540;
  const CROP_H = 1040;
  const CROP_X = -96;
  const CROP_Y = -118;

  function setBox(el, box) {
    el.style.left = `${box.x}px`;
    el.style.top = `${box.y}px`;
    el.style.width = `${box.w}px`;
    el.style.height = `${box.h}px`;
  }

  function applyGeometry() {
    const c = LAYOUT.closed;
    const o = LAYOUT.open;
    const wrap = $('#stage-wrap');
    const canvas = $('#stage-canvas');

    wrap.style.setProperty('--wrap-w', `${CROP_W}px`);
    wrap.style.setProperty('--wrap-h', `${CROP_H}px`);
    canvas.style.setProperty('--crop-x', `${CROP_X}px`);
    canvas.style.setProperty('--crop-y', `${CROP_Y}px`);
    canvas.style.setProperty('--base-w', `${LAYOUT.canvas.w}px`);
    canvas.style.setProperty('--base-h', `${LAYOUT.canvas.h}px`);

    // Closed hotspots (in unified 1760x1260 canvas coords)
    setBox($('#cover-open-hit'), {
      x: c.bookBox.x,
      y: c.bookBox.y,
      w: c.bookBox.w - 92,
      h: c.bookBox.h,
    });
    setBox($('#clasp-open-hit'), {
      x: c.claspHit.x - 10,
      y: c.claspHit.y - 12,
      w: c.claspHit.w + 20,
      h: c.claspHit.h + 24,
    });

    const closedBottom = c.bookBox.y + c.bookBox.h;
    setBox($('#closed-rib-index-hit'), {
      x: c.indexRibbonHit.x - 6,
      y: closedBottom - 4,
      w: 72,
      h: c.indexRibbonHit.y + c.indexRibbonHit.h - closedBottom + 18,
    });
    setBox($('#closed-rib-reading-hit'), {
      x: c.indexRibbonHit.x + 68,
      y: closedBottom - 4,
      w: c.readingRibbonHit.x + c.readingRibbonHit.w - (c.indexRibbonHit.x + 68) + 16,
      h: c.readingRibbonHit.y + c.readingRibbonHit.h - closedBottom + 18,
    });

    // Open hotspots & DOM page planes (in unified 1760x1260 canvas coords)
    setBox($('#page-left'), o.leftPage);
    setBox($('#page-right'), o.rightPage);

    setBox($('#prev-page-hit'), {
      x: o.leftPage.x - 14,
      y: o.leftPage.y + 160,
      w: 54,
      h: o.leftPage.h - 320,
    });
    // The paper ends where the exposed clasp begins. Never stack the two targets.
    const paperEdge = o.rightPage.x + o.rightPage.w;
    setBox($('#next-page-hit'), {
      x: paperEdge - 40,
      y: o.rightPage.y + 160,
      w: 40,
      h: o.rightPage.h - 320,
    });
    setBox($('#clasp-close-hit'), {
      x: paperEdge + 1,
      y: o.claspHit.y - 16,
      w: o.claspHit.x + o.claspHit.w - paperEdge - 1,
      h: o.claspHit.h + 32,
    });

    const openBottom = o.bookBox.y + o.bookBox.h;
    setBox($('#open-rib-index-hit'), {
      x: o.indexRibbonHit.x - 4,
      y: openBottom - 4,
      w: 68,
      h: o.indexRibbonHit.y + o.indexRibbonHit.h - openBottom + 18,
    });
    setBox($('#open-rib-reading-hit'), {
      x: o.indexRibbonHit.x + 66,
      y: openBottom - 4,
      w: o.readingRibbonHit.x + o.readingRibbonHit.w - (o.indexRibbonHit.x + 66) + 18,
      h: o.readingRibbonHit.y + o.readingRibbonHit.h - openBottom + 18,
    });
  }

  function applyScale() {
    const availW = Math.max(1, innerWidth - 22);
    // Exact 1:1 physical desktop scale: open spread = 1024px wide, closed = same physical height (~636px)
    const desktopScale = LAYOUT.open.desktopWindow.targetSpreadWidth / LAYOUT.open.bookBox.w;
    const scale = Math.min(desktopScale, availW / CROP_W, Math.max(1, innerHeight - 20) / (CROP_H + 36));

    $('#stage-wrap').style.setProperty('--stage-scale', scale.toFixed(4));
    scheduleReaderRegions();

  }

  function setCanvasShiftX(px) {
    $('#stage-canvas').style.setProperty('--book-shift-x', `${px.toFixed(1)}px`);
  }

  function syncStageVisibility({ mode, animSrc = null }) {
    const stage = $('#book-stage');
    stage.dataset.mode = mode;

    const animPlayer = $('#anim-player');
    const isAnim = !!animSrc;
    animPlayer.hidden = !isAnim;
    if (isAnim) {
      animPlayer.src = animSrc;
    }

    const showClosedStatic = !isAnim && mode === 'closed';
    const showOpenStatic = !isAnim && mode === 'open';
    const showTurnBase = isAnim && mode === 'turning';

    // Static book & ribbon images
    $('#closed-cover-img').hidden = !showClosedStatic;
    $('#closed-rib-index-img').hidden = !showClosedStatic;
    $('#closed-rib-reading-img').hidden = !showClosedStatic;

    $('#open-spread-img').hidden = !(showOpenStatic || showTurnBase);
    $('#open-rib-index-img').hidden = !showOpenStatic;
    $('#open-rib-reading-img').hidden = !showOpenStatic;

    // Interactive DOM pages & hotspots
    const pagesVisible = showOpenStatic || showTurnBase;
    $('#page-left').hidden = !pagesVisible;
    $('#page-right').hidden = !pagesVisible;

    $('#cover-open-hit').hidden = !showClosedStatic;
    $('#clasp-open-hit').hidden = !showClosedStatic;
    $('#closed-rib-index-hit').hidden = !showClosedStatic;
    $('#closed-rib-reading-hit').hidden = !showClosedStatic;

    $('#prev-page-hit').hidden = !showOpenStatic;
    $('#next-page-hit').hidden = !showOpenStatic;
    $('#clasp-close-hit').hidden = !showOpenStatic;
    $('#open-rib-index-hit').hidden = !showOpenStatic;
    $('#open-rib-reading-hit').hidden = !showOpenStatic;
    scheduleReaderRegions();
  }

  function diaryAttachmentHTML(entry) {
    return (entry.attachments || []).map(a =>
      '<figure class="journal-process-figure" data-process-entry="' + safe(entry.id) +
      '" data-process-asset="' + safe(a.id) + '"><button type="button" class="journal-process-open" disabled aria-label="放大：' +
      safe(a.title) + '"><span class="journal-process-placeholder">正在读取图片…</span></button><figcaption>' +
      safe(a.title) + '</figcaption></figure>').join('');
  }

  function wireDiaryAttachments() {
    if (!reader) return;
    processObserver?.disconnect();
    processObserver = new IntersectionObserver((items, observer) => {
      for (const item of items) {
        if (!item.isIntersecting) continue;
        const figure = item.target;
        observer.unobserve(figure);
        const button = figure.querySelector('button');
        reader.image(figure.dataset.processEntry, figure.dataset.processAsset).then(data => {
          if (!figure.isConnected) return;
          if (!/^data:image\/(?:png|jpeg);base64,[A-Za-z0-9+/]+={0,2}$/.test(data?.src || ''))
            throw new Error('JOURNAL_IMAGE_UNAVAILABLE');
          const caption = figure.querySelector('figcaption').textContent;
          const image = document.createElement('img');
          image.alt = caption; image.decoding = 'async';
          image.addEventListener('load', () => { button.classList.add('is-mounted'); button.disabled = false; }, { once:true });
          image.addEventListener('error', () => {
            button.classList.remove('is-mounted');
            button.disabled = true; button.textContent = '图片暂不可用';
          }, { once:true });
          image.src = data.src;
          button.replaceChildren(image);
          button.onclick = () => {
            const lightbox = $('#card-lightbox'), body = $('#lightbox-body');
            const full = document.createElement('img');
            full.className = 'journal-process-full'; full.src = data.src; full.alt = caption;
            body.replaceChildren(full);
            $('#lightbox-title').textContent = '过程图';
            $('#card-lightbox .lightbox-caption').textContent = caption;
            lightbox.showModal(); scheduleReaderRegions();
          };
        }).catch(() => {
          if (figure.isConnected) button.textContent = '图片暂不可用';
        });
      }
    }, { rootMargin: '0px' });
    document.querySelectorAll('#stage-canvas .journal-process-figure').forEach(e => processObserver.observe(e));
  }

  function renderCalendarSpread(spread) {
    const m = getMonthMeta(state.calendarMonth);
    const prevMeta = parseYearMonth(m.prev);
    const nextMeta = parseYearMonth(m.next);
    const dowsLeft = ['MON', 'TUE', 'WED', 'THU'];
    const dowsRight = ['FRI', 'SAT', 'SUN'];
    const rows = 6;

    const cellsLeft = [];
    const cellsRight = [];
    for (let row = 0; row < rows; row++) {
      for (let col = 0; col < 7; col++) {
        const idx = row * 7 + col;
        const day = idx - m.firstCol + 1;
        const valid = day >= 1 && day <= m.days;
        const marker = valid ? m.markers[day] : null;
        const isSun = col === 6;

        let inner = '';
        if (valid) {
          const markerLabel = marker ? `<span class="cal-marker">${safe(marker.label)}</span>` : '';
          inner = `
            <span class="cal-day-num ${marker ? 'marked' : ''}">${day}</span>
            ${markerLabel}`;
        }

        const dateISO = valid
          ? `${m.year}-${String(m.month).padStart(2, '0')}-${String(day).padStart(2, '0')}`
          : '';
        const cls = ['cal-cell', isSun ? 'is-sun' : '', valid ? 'is-interactive' : 'is-empty'].filter(Boolean).join(' ');

        const cellHtml = valid
          ? `<button type="button" class="${cls}" data-cal-day="${day}" data-cal-date="${dateISO}" data-cal-has-marker="${marker ? '1' : '0'}" data-cal-entry-id="${safe(marker?.entryId || '')}" aria-label="${m.year}年${m.month}月${day}日${marker ? '，' + safe(marker.label) : '，无日记'}">${inner}</button>`
          : `<div class="${cls}" aria-hidden="true"></div>`;

        if (col < 4) cellsLeft.push(cellHtml);
        else cellsRight.push(cellHtml);
      }
    }

    const leftHtml = `
      <div class="page-body">
        <div class="cal-head">
          <div>
            <div class="cal-year-row">
              <button type="button" class="cal-year-btn" data-cal-month="${safe(m.prevYear)}" aria-label="上一年">‹</button>
              <span class="cal-year">${m.year}</span>
              <button type="button" class="cal-year-btn" data-cal-month="${safe(m.nextYear)}" aria-label="下一年">›</button>
            </div>
            <div class="cal-month-row">
              <span class="cal-month-num">${m.month}</span>
              <span class="cal-month-en">${m.label}</span>
            </div>
          </div>
        </div>
        <div class="cal-grid cal-grid-left" style="--cal-rows:${rows}">
          ${dowsLeft.map((d) => `<div class="cal-dow">${d}</div>`).join('')}
          ${cellsLeft.join('')}
        </div>
      </div>
      ${renderFooterHTML(spread.leftNum, false, spread.id)}`;

    const prevName = prevMeta.year !== m.year ? `${prevMeta.year}年${prevMeta.month}月` : `${prevMeta.month}月`;
    const nextName = nextMeta.year !== m.year ? `${nextMeta.year}年${nextMeta.month}月` : `${nextMeta.month}月`;
    const rightHtml = `
      <div class="page-body">
        <div class="cal-head" style="justify-content:flex-end;">
          <div class="cal-nav">
            <button type="button" data-cal-month="${safe(m.prev)}">〈 ${prevName}</button>
            <button type="button" data-cal-month="${safe(m.next)}">${nextName} 〉</button>
          </div>
        </div>
        <div class="cal-grid cal-grid-right" style="--cal-rows:${rows}">
          ${dowsRight.map((d) => `<div class="cal-dow ${d === 'SUN' ? 'is-sun' : ''}">${d}</div>`).join('')}
          ${cellsRight.join('')}
        </div>
      </div>
      ${renderFooterHTML(spread.rightNum, true, spread.id)}`;

    return [leftHtml, rightHtml];
  }

  // --- Real Blender Open/Close & Page Turn Playback ---
  function easeInOutCubic(t) {
    return t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
  }

  async function setBookOpen(open) {
    if (state.isAnimating) return;
    if (state.isOpen === open) {
      if (open) renderOpenSpread();

      return;
    }

    state.isAnimating = true;


    const frames = LAYOUT.animations.openFrames;
    const shiftClosed = LAYOUT.closed.centerShiftX;
    let sounded = false;

    if (open) {
      await playSequence(frames, {
        reverse: false,
        durationMs: 620,
        onFrame: (src) => {
          syncStageVisibility({ mode: 'opening', animSrc: src });
          if (!sounded && !prefersReducedMotion()) {
            sounded = true;
            window.StageHost?.propSound?.('cover');
          }
        },
        onProgress: (p) => {
          setCanvasShiftX(shiftClosed * (1 - easeInOutCubic(p)));
        },
      });
      state.isOpen = true;
      setCanvasShiftX(0);
      syncStageVisibility({ mode: 'open' });
      renderOpenSpread();
    } else {
      $('#page-left').classList.add('is-fading-out');
      $('#page-right').classList.add('is-fading-out');
      await playSequence(frames, {
        reverse: true,
        durationMs: 580,
        onFrame: (src) => {
          syncStageVisibility({ mode: 'closing', animSrc: src });
        },
        onProgress: (p) => {
          setCanvasShiftX(shiftClosed * easeInOutCubic(p));
        },
      });
      $('#page-left').classList.remove('is-fading-out');
      $('#page-right').classList.remove('is-fading-out');
      state.isOpen = false;
      setCanvasShiftX(shiftClosed);
      syncStageVisibility({ mode: 'closed' });
      if (!prefersReducedMotion()) window.StageHost?.propSound?.('cover');

    }
    state.isAnimating = false;
  }

  async function performGoToSpread(nextIndex, animateTurn = true) {
    if (state.isAnimating) return;
    if (nextIndex < 0 || nextIndex >= state.data.spreads.length) return;
    if (nextIndex === state.spreadIndex && state.isOpen) return;
    const dir = nextIndex - state.spreadIndex;

    if (!state.isOpen) {
      state.spreadIndex = nextIndex;
      await setBookOpen(true);
      return;
    }

    if (!animateTurn || dir === 0 || prefersReducedMotion()) {
      state.spreadIndex = nextIndex;

      renderOpenSpread();
      return;
    }

    state.isAnimating = true;

    const frames = LAYOUT.animations.turnFrames;
    const reverse = dir < 0;
    let swapped = false;

    await playSequence(frames, {
      reverse,
      durationMs: 440,
      onFrame: (src) => {
        syncStageVisibility({ mode: 'turning', animSrc: src });
      },
      onProgress: (p) => {
        if (p >= 0.16 && !swapped) {
          $('#page-left').classList.add('is-fading-out');
          $('#page-right').classList.add('is-fading-out');
        }
        if (p >= 0.50 && !swapped) {
          swapped = true;
          window.StageHost?.propSound?.('page');
          state.spreadIndex = nextIndex;
          renderOpenSpread();
          $('#page-left').classList.add('is-fading-out');
          $('#page-right').classList.add('is-fading-out');
        }
        if (p >= 0.80) {
          $('#page-left').classList.remove('is-fading-out');
          $('#page-right').classList.remove('is-fading-out');
        }
      },
    });

    $('#page-left').classList.remove('is-fading-out');
    $('#page-right').classList.remove('is-fading-out');
    syncStageVisibility({ mode: 'open' });
    state.isAnimating = false;
  }

  function scheduleReaderRegions() {
    const b = $('#book-stage').dataset.mode === 'closed' ? LAYOUT.closed.bookBox : LAYOUT.open.bookBox;
    setBox($('#reader-book-region'), b);
    setBox($('#reader-status'), {x:b.x+16,y:b.y+18,w:Math.min(450,b.w-30),h:52});
    StageHost.refreshRegions();
  }

  function readerRegions() {
    const nodes = document.querySelectorAll('#reader-book-region, #stage-canvas button.hit:not([hidden]), #card-lightbox[open]');
    return [...nodes].flatMap(node => {
      const r = node.getBoundingClientRect();
      const x = Math.max(0,r.left), y = Math.max(0,r.top);
      const w = Math.min(innerWidth,r.right)-x, h = Math.min(innerHeight,r.bottom)-y;
      return w>0 && h>0 ? [[x,y,w,h]] : [];
    });
  }

  function projectDesktopEntries(records) {
    const groups = new Map(), ids = new Set();
    for (const r of Array.isArray(records) ? records : []) {
      if (r?.chapter !== 'diary' || typeof r.id !== 'string' || !r.id || ids.has(r.id) ||
          typeof r.bodyMarkdown !== 'string') continue;
      const local = new Date(r.createdAtUtc || r.updatedAtUtc);
      const stamp = Number.isFinite(local.getTime())
        ? [String(local.getFullYear()).padStart(4,'0'),String(local.getMonth()+1).padStart(2,'0'),String(local.getDate()).padStart(2,'0')].join('-') : '';
      const date = (/^diary_(\d{4}-\d{2}-\d{2})$/.exec(r.id)?.[1]) || stamp;
      const d = parsePlainDate(date);
      if (!d) continue;
      ids.add(r.id);
      const item = {
        id: r.id, title: typeof r.title === 'string' && r.title.trim() ? r.title : '手记',
        date, day: String(d.day),
        monthTag: date.replaceAll('-', ' / '),
        version: r.updatedAtUtc,
        created: typeof r.createdAtUtc === "string" ? r.createdAtUtc : "", body: r.bodyMarkdown,
        attachments: (Array.isArray(r.attachments) ? r.attachments.slice(0,4) : [])
          .filter(a => a?.kind === 'image' && typeof a.id === 'string' && /^[A-Za-z0-9_.-]{1,128}$/.test(a.id))
          .map(a => ({ id:a.id, title:typeof a.title === 'string' && a.title.trim() ? a.title.slice(0,160) : '过程图' })),
      };
      if (!groups.has(date)) groups.set(date, []);
      groups.get(date).push(item);
    }

    return [...groups].sort(([a],[b]) => b.localeCompare(a)).flatMap(([,items]) =>
      items.sort((a,b) => a.created.localeCompare(b.created) || a.id.localeCompare(b.id)));
  }

  function renderFooterHTML(n) {
    return '<footer class="page-foot"><span>' + String(n).padStart(3,'0') + '</span></footer>';
  }

  function fragment({e,offset,end,photo}) {
    const tag = '<article class="entry-block" data-entry-id="' + safe(e.id) + '" data-offset="' + offset + '">';
    if (photo) return tag + diaryAttachmentHTML({id:e.id, attachments:[photo]}) + '</article>';
    const titleClass = e.title.length > 180 ? 'entry-title dense' : 'entry-title';
    const heading = offset ? '' : '<div class="entry-date-row"><span class="entry-day">' + e.day +
      '</span><span class="entry-meta-tag">' + e.monthTag + '</span></div><h2 class="' + titleClass + '">' +
      safe(e.title) + '</h2>';
    return tag + heading + '<p class="entry-prose">' + safe(e.body.slice(offset,end)) + '</p></article>';
  }

  const paginator = new DiaryPaginator(LAYOUT.open.leftPage, renderFooterHTML(4), fragment);
  const lightbox = $('#card-lightbox');
  const calendar = {id:'calendar',leftNum:2,rightNum:3};
  let anchor, snapshot, loading = false, closing = false, fontVersion = 0, renderedFont = -1;
  let dates = new Map();
  const parts = () => state.data.spreads[state.spreadIndex]?.flat() || [];
  const position = part => part && ({entryId:part.e.id, date:part.e.date, offset:part.offset,
    assetId:part.photo?.id || null, calendarMonth:state.calendarMonth});

  function locate(mark) {
    if (!mark) return 1;
    const spreads = state.data.spreads;
    let fallback = 0, nearest = 1, distance = Infinity;
    for (let i=1; i<spreads.length; i++) {
      for (const part of spreads[i].flat()) {
        const diff = Math.abs(Date.parse(part.e.date) - Date.parse(mark.date));
        if (diff < distance) { nearest = i; distance = diff; }
        if (part.e.id !== mark.entryId) continue;
        if (!fallback || part.offset <= mark.offset) fallback = i;
        if (mark.assetId ? part.photo?.id === mark.assetId :
            !part.photo && part.offset <= mark.offset && part.end > mark.offset) return i;
      }
    }
    return fallback || nearest;
  }

  function getMonthMarkers(month) {
    const markers = {};
    for (const [date,part] of dates) {
      if (date.startsWith(month + '-')) markers[Number(date.slice(-2))] =
        {entryId:part.e.id, label:Array.from(part.e.title).slice(0,6).join('')};
    }
    return markers;
  }

  const acknowledged = new Map();
  function acknowledgeSpread() {
    if (!StageHost.visible || document.hidden || closing || !state.isOpen || !state.spreadIndex ||
        state.isAnimating || lightbox.open) return;
    for (const {e} of parts()) {
      if (!e.version || acknowledged.get(e.id) === e.version) continue;
      acknowledged.set(e.id, e.version);
      StageHost.call('journal.seen', {id:e.id, version:e.version}).catch(() => acknowledged.delete(e.id));
    }
  }

  function renderOpenSpread() {
    const i = state.spreadIndex;
    $('#prev-page-hit').disabled = i === 0;
    $('#next-page-hit').disabled = i === state.data.spreads.length - 1;
    const html = i ? [0,1].map(side => '<div class="page-body flow">' +
      (state.data.spreads[i][side] || []).map(fragment).join('') + '</div>' +
      renderFooterHTML(2 + 2*i + side)) : renderCalendarSpread(calendar);
    $('#page-left').innerHTML = html[0];
    $('#page-right').innerHTML = html[1];
    wireDiaryAttachments();
    requestAnimationFrame(acknowledgeSpread);
    scheduleReaderRegions();
  }

  function persist() {
    if (!anchor) return Promise.resolve();
    anchor.calendarMonth = state.calendarMonth;
    return reader.save(anchor).catch(() => {});
  }

  StageTips.init({
    helpTips: ['journal.reader'],
    helpAnchor: '#reader-book-region', helpCorner: 'top-right', helpOffset: [-28, 4],
    tipAnchor: '#reader-book-region', tipPlacement: 'top-inside-right'
  });
  function readerHelp(open) {
    StageTips.setHelpVisible(open);
    if (open) void StageTips.trigger('journal.reader');
    else StageTips.hideLocal();
  }

  async function navigate(index, target) {
    if (closing || state.isAnimating || lightbox.open) return;
    const opening = !state.isOpen;
    if (!state.data.spreads[index]) {
      if (snapshot === undefined) wantsOpen = true;
      return;
    }
    wantsOpen = true;
    if (!opening) void StageTips.complete('journal.reader');
    if (index && target == null && state.data.spreads[index][0].length)
      state.calendarMonth = state.data.spreads[index][0][0].e.date.slice(0,7);
    if (index) anchor = target || position(state.data.spreads[index].flat()[0]) || anchor;
    void persist();
    if (index === state.spreadIndex && state.isOpen) renderOpenSpread();
    else await performGoToSpread(index);
    if (state.isOpen) {
      await StageHost.call('prop.state',{state:'open'}).catch(() => {});
      if (opening && state.isOpen && !closing && StageHost.visible) readerHelp(true);
      requestAnimationFrame(acknowledgeSpread);
    }
  }

  async function closeBook() {
    if (closing || state.isAnimating || lightbox.open) return;
    closing = true;
    readerHelp(false);
    try {
      await Promise.all([persist(),setBookOpen(false)]);
      await reader.close();
    } catch {
      closing = false;
      if (state.data.spreads.length) await setBookOpen(true);
    }
  }

  async function refresh() {
    if (!StageHost.visible || !fontsReady || document.hidden || loading || closing || lightbox.open || state.isAnimating) return;
    loading = true;
    try {
      const {entries,position:saved} = await reader.read();
      if (!Array.isArray(entries)) throw new Error('JOURNAL_UNAVAILABLE');
      const signature = JSON.stringify(entries);
      if (snapshot === signature && fontVersion === renderedFont) return;
      const first = snapshot === undefined;
      const version = fontVersion;
      const projected = projectDesktopEntries(entries);
      const pages = await paginator.layout(projected, version !== renderedFont);
      if (closing || document.hidden || state.isAnimating || lightbox.open) return;
      const spreads = [calendar];
      dates = new Map();
      for (let i=0; i<pages.length; i++) {
        if (!(i%2)) spreads.push([]);
        spreads.at(-1).push(pages[i]);
        for (const part of pages[i]) if (!dates.has(part.e.date)) dates.set(part.e.date,part);
      }
      // A blank spread belongs to the book, never to the diary or the saved reading position.
      const atEnd = !first && state.data.spreads.length > 2 && state.spreadIndex === state.data.spreads.length - 1;
      if (pages[0].length) spreads.push([[], []]);
      state.data.spreads = spreads;
      if (first) {
        state.calendarMonth = saved?.calendarMonth || projected[0]?.date.slice(0,7) || new Date().toISOString().slice(0,7);
        anchor = saved || position(pages[0][0]);
        displayBook(wantsOpen);
      }
      if (!anchor && pages[0].length) anchor = position(pages[0][0]);
      if (state.spreadIndex) state.spreadIndex = atEnd ? spreads.length - 1 : locate(anchor);
      renderOpenSpread();
      $('#stage-canvas').dataset.entryCount = projected.length;
      snapshot = signature;
      renderedFont = version;
      document.documentElement.dataset.readerStatus = entries.length ? 'loaded' : 'empty';
      $('#reader-status').textContent = '';
    } catch {
      if (snapshot === undefined) {
        document.documentElement.dataset.readerStatus = 'error';
        $('#reader-status').textContent = '暂时无法读取日记，稍后重试。';
      }
    } finally { loading = false; }
  }

  const resume = () => navigate(locate(anchor),anchor);
  for (const mode of ['open','closed']) {
    $('#' + mode + '-rib-index-hit').onclick = resume;
    $('#' + mode + '-rib-reading-hit').onclick = () => navigate(0);
  }
  let coverTimer, doubleClickMs = 500;
  $('#clasp-open-hit').onclick = resume;
  $('#cover-open-hit').onclick = event => {
    clearTimeout(coverTimer);
    if (!event.detail) return resume();
    if (event.detail === 2) return void StageHost.call('prop.stow').catch(() => {});
    coverTimer = setTimeout(() => {
      if (StageHost.visible && !state.isOpen && !closing) resume();
    }, doubleClickMs);
  };
  $('#clasp-close-hit').onclick = closeBook;
  $('#prev-page-hit').onclick = () => navigate(state.spreadIndex-1);
  $('#next-page-hit').onclick = () => navigate(state.spreadIndex+1);
  $('#stage-canvas').addEventListener('click', event => {
    if (state.isAnimating || closing) return;
    const button = event.target.closest('button');
    if (!button) return;
    const {calMonth,calDate} = button.dataset;
    if (calMonth) {
      state.calendarMonth = calMonth;
      renderOpenSpread();
      void persist();
    } else if (dates.has(calDate)) {
      const mark = position(dates.get(calDate));
      void navigate(locate(mark), mark);
    }
    const figure = button.closest('[data-process-asset]');
    if (figure) {
      anchor = position(parts().find(p => p.e.id === figure.dataset.processEntry &&
        p.photo?.id === figure.dataset.processAsset));
      void persist();
    }
  });
  lightbox.onclick = () => lightbox.close();
  lightbox.onclose = () => { $('#lightbox-body').replaceChildren(); scheduleReaderRegions(); };
  document.addEventListener('keydown', e => {
    if (lightbox.open || e.repeat) return;
    if (e.key === 'Escape') void closeBook();
    if (e.key === 'ArrowRight') void navigate(state.spreadIndex+1);
    if (e.key === 'ArrowLeft') void navigate(state.spreadIndex-1);
  });
  applyGeometry();
  applyScale();
  setCanvasShiftX(LAYOUT.closed.centerShiftX);
  syncStageVisibility({mode:'closed'});
  let fontsReady = false, wantsOpen = false;
  function displayBook(open) {
    state.isOpen = open;
    setCanvasShiftX(open ? 0 : LAYOUT.closed.centerShiftX);
    syncStageVisibility({mode:open ? 'open' : 'closed'});
    readerHelp(open);
    if (open) requestAnimationFrame(acknowledgeSpread);
  }
  StageHost.on('prop.open', event => {
    StageTips.syncSeen(event.preferences?.seenTips || []);
    clearTimeout(coverTimer);
    doubleClickMs = event.doubleClickMs || 500;
    closing = false;
    wantsOpen = event.initialState !== 'folded';
    if (snapshot !== undefined) displayBook(wantsOpen);
    void refresh();
  });
  StageHost.on('prop.fold', async () => {
    if (!state.isOpen || closing || state.isAnimating || lightbox.open) return;
    wantsOpen = false;
    readerHelp(false);
    void persist();
    await setBookOpen(false);
    await StageHost.call('prop.state',{state:'folded'}).catch(() => {});
  });
  StageHost.on('prop.visibility', event => {
    if (!event.visible) {
      clearTimeout(coverTimer);
      StageTips.hideLocal();
      if (lightbox.open) lightbox.close();
      if (!closing) void persist();
    } else void refresh();
  });
  StageHost.on('stage.changed',refresh);
  StageHost.ready(readerRegions);
  addEventListener('resize',applyScale);
  document.fonts.addEventListener('loadingdone', () => fontVersion++);
  Promise.allSettled([document.fonts.load('21px Excalifont','Diary'),
    document.fonts.load('21px "Xiaolai SC"','春天的日记')]).then(() => document.fonts.ready).then(() => {
    fontsReady = true;
    void refresh();
    setInterval(refresh,4000);
    document.addEventListener('visibilitychange',refresh);
  });
})();
