'use strict';

function mountTodoSlips({stage, root, dates, el, isIme, shakeInput, onChange}) {
  const {pad2,todayLocal,toIso,parseIso,formatShortDate,dateForOffsetDays,dateForWeekend,parseNaturalDate} = dates;
  let currentTask = null, openSlipKind = null, calContext = null, feedbackTimer;
  stage.insertAdjacentHTML('afterbegin', `
      <!-- Z-1: Three Fixed-Size One-Piece Pull-Out Slips (behind x<=572 rim) -->
      <div class="slips-layer" id="slipsLayer" hidden>
        <!-- 1. DDL Slip -->
        <div class="pull-slip" data-kind="ddl"
             style="--closed-left:324px;--top:248px;--w:308px;--h:102px;--travel:230px;--body-w:230px;--body-h:90px;--ear-top:12px;--ear-h:78px;">
          <img class="pull-slip-art" src="layers/slips/slip-ddl.png" alt="">
          <div class="slip-body ddl-body" inert>
            <div class="ddl-row-top">
              <button type="button" class="mini-date-sticker" data-due="0" style="--r:-1.4deg">
                <img src="layers/stickers/sticker-date-a.png" alt=""><span>今日</span>
              </button>
              <button type="button" class="mini-date-sticker" data-due="1" style="--r:0.9deg">
                <img src="layers/stickers/sticker-date-a.png" alt=""><span>明日</span>
              </button>
              <button type="button" class="mini-date-sticker" data-due="week" style="--r:-0.8deg">
                <img src="layers/stickers/sticker-date-a.png" alt=""><span>周末</span>
              </button>
            </div>
            <div class="ddl-row-bot">
              <button type="button" class="cal-stamp-btn" id="btnDdlCal" title="打开纸质月历" aria-label="打开纸质月历">
                <img src="layers/stickers/icon-cal-stamp.png" alt="">
              </button>
              <input type="text" class="ddl-custom-input" id="ddlCustomInput" placeholder="__/__  如 12/20" aria-label="手写截止日期">
              <button type="button" class="slip-clear-ink" id="btnDdlClear" title="揭下日期贴" aria-label="揭下日期贴" hidden>×</button>
            </div>
          </div>
          <button type="button" class="slip-ear-hit" data-ear="ddl" aria-expanded="false" aria-label="拉出或收起期限纸签"></button>
        </div>

        <!-- 2. Importance Mark Slip (zero text, 3 physical symbols) -->
        <div class="pull-slip" data-kind="mark"
             style="--closed-left:382px;--top:344px;--w:250px;--h:88px;--travel:172px;--body-w:172px;--body-h:76px;--ear-top:8px;--ear-h:72px;">
          <img class="pull-slip-art" src="layers/slips/slip-mark.png" alt="">
          <div class="slip-body mark-body" inert>
            <button type="button" class="mark-icon-btn" data-mark="important" aria-label="重要标记" aria-pressed="false" title="重要">
              <img class="glyph" src="layers/stickers/stamp-star.png" alt="">
              <svg class="mark-active-ring" viewBox="0 0 46 46" aria-hidden="true">
                <path d="M 23,5 C 34,4 41,12 40,23 C 39,35 31,41 21,40 C 10,39 5,31 6,21 C 7,11 14,6 22,5.5" fill="none" stroke="#9A6E38" stroke-width="2" stroke-linecap="round"/>
              </svg>
            </button>
            <button type="button" class="mark-icon-btn" data-mark="urgent" aria-label="紧急标记" aria-pressed="false" title="紧急">
              <img class="glyph" src="layers/stickers/stamp-urgent.png" alt="">
              <svg class="mark-active-ring" viewBox="0 0 46 46" aria-hidden="true">
                <path d="M 23,5 C 34,4 41,12 40,23 C 39,35 31,41 21,40 C 10,39 5,31 6,21 C 7,11 14,6 22,5.5" fill="none" stroke="#A65542" stroke-width="2" stroke-linecap="round"/>
              </svg>
            </button>
            <button type="button" class="mark-icon-btn" data-mark="" aria-label="擦除标记" aria-pressed="false" title="擦除标记">
              <img class="glyph" src="layers/stickers/eraser-block.png" alt="">
              <svg class="mark-active-ring" viewBox="0 0 46 46" aria-hidden="true">
                <path d="M 23,5 C 34,4 41,12 40,23 C 39,35 31,41 21,40 C 10,39 5,31 6,21 C 7,11 14,6 22,5.5" fill="none" stroke="#8E7454" stroke-width="1.8" stroke-dasharray="4 3" stroke-linecap="round"/>
              </svg>
            </button>
          </div>
          <button type="button" class="slip-ear-hit" data-ear="mark" aria-expanded="false" aria-label="拉出或收起重要程度纸签"></button>
        </div>

        <!-- 3. Refined Green Reminder Slip (paper chips + direct writing line) -->
        <div class="pull-slip" data-kind="reminder"
             style="--closed-left:314px;--top:428px;--w:314px;--h:136px;--travel:240px;--body-w:236px;--body-h:124px;--ear-top:6px;--ear-h:76px;">
          <img class="pull-slip-art" src="layers/slips/slip-reminder.png" alt="">
          <div class="slip-body rem-body" inert>
            <div class="rem-presets-row" id="remPresetsRow"></div>
            <div class="rem-write-line">
              <button type="button" class="rem-cal-btn" id="btnRemCal" title="打开纸质月历挑日期" aria-label="打开纸质月历挑日期">
                <img src="layers/stickers/icon-cal-stamp.png" alt="">
              </button>
              <input type="text" class="rem-input-date" id="remDateInput" placeholder="__/__" aria-label="提醒日期">
              <input type="text" class="rem-input-time" id="remTimeInput" placeholder="20:00" title="直接输入时间或滚轮每15分钟微调" aria-label="提醒时间">
              <button type="button" class="rem-commit-btn" id="btnRemCommit" title="贴上提醒" aria-label="贴上提醒">
                <svg viewBox="0 0 28 28" width="21" height="21" fill="none" stroke="#4E7258" stroke-width="3" stroke-linecap="round" stroke-linejoin="round">
                  <path d="M 5.5,14.5 C 8.5,18 10.5,20 11.8,20.8 C 15.2,15.2 19.4,9.8 23.2,6.4"/>
                </svg>
              </button>
            </div>
            <div class="rem-foot-row">
              <span class="rem-feedback-ink" id="remFeedback" role="status"></span>
              <button type="button" class="rem-peel-btn" id="btnRemPeel" hidden>揭下提醒</button>
            </div>
          </div>
          <button type="button" class="slip-ear-hit" data-ear="reminder" aria-expanded="false" aria-label="拉出或收起提醒纸签"></button>
        </div>
      </div>

      <!-- Z1: Contact shadow seam along x=572 clipboard edge -->
      <div class="rim-shadow-seam" id="rimShadowSeam" aria-hidden="true"></div>
      <!-- Z48: Independent 6-Week Mini Paper Calendar -->
      <div class="mini-cal-card" id="miniCal" role="dialog" aria-label="纸质迷你月历" hidden>
        <img class="mini-cal-bg" src="layers/stickers/mini-calendar-card.png" alt="">
        <div class="mini-cal-inner" id="miniCalInner"></div>
      </div>
  `);
  const RED_CIRCLE_SVG = `
    <svg class="red-circle-svg" viewBox="0 0 30 28" aria-hidden="true">
      <path d="M 15.5,3.2 C 23.2,2.8 27.6,7.8 26.8,14.2 C 26.0,21.4 20.2,24.8 13.8,24.4 C 6.6,24.0 3.0,19.2 3.4,13.0 C 3.8,7.2 8.8,3.8 14.2,3.6"
            fill="none" stroke="#A65542" stroke-width="2.1" stroke-linecap="round"/>
    </svg>
  `;

  function addMinutesLocal(baseDate, minutes) {
    const d = new Date(baseDate.getTime() + minutes * 60_000);
    return { date: toIso(d), time: `${pad2(d.getHours())}:${pad2(d.getMinutes())}` };
  }

  function isFutureReminder(dateIso, timeStr) {
    const d = parseIso(dateIso);
    const tm = /^([01]\d|2[0-3]):([0-5]\d)$/.exec(timeStr || '');
    if (!d || !tm) return false;
    const target = new Date(d.getFullYear(), d.getMonth(), d.getDate(), Number(tm[1]), Number(tm[2]), 0, 0);
    const limit = new Date();
    limit.setUTCFullYear(limit.getUTCFullYear()+2);
    return toIso(target)===dateIso && target.getHours()===Number(tm[1]) &&
      target.getMinutes()===Number(tm[2]) && target.getTime()>Date.now() && target<=limit;
  }
  function parseNaturalTime(raw) {
    const s = (raw || '').trim();
    const m = /^(\d{1,2}):(\d{2})$/.exec(s) || /^(\d{2})(\d{2})$/.exec(s);
    if (!m) return null;
    const hh = Number(m[1]), mm = Number(m[2]);
    if (hh < 0 || hh > 23 || mm < 0 || mm > 59) return null;
    return `${pad2(hh)}:${pad2(mm)}`;
  }
  const slipsLayer = root.getElementById('slipsLayer');
  const rimShadowSeam = root.getElementById('rimShadowSeam');
  const slipEls = {
    ddl: slipsLayer.querySelector('[data-kind="ddl"]'),
    mark: slipsLayer.querySelector('[data-kind="mark"]'),
    reminder: slipsLayer.querySelector('[data-kind="reminder"]')
  };

  const ddlCustomInput = root.getElementById('ddlCustomInput');
  const btnDdlClear = root.getElementById('btnDdlClear');
  const remPresetsRow = root.getElementById('remPresetsRow');
  const remDateInput = root.getElementById('remDateInput');
  const remTimeInput = root.getElementById('remTimeInput');
  const btnRemPeel = root.getElementById('btnRemPeel');
  const remFeedback = root.getElementById('remFeedback');
  const miniCal = root.getElementById('miniCal');
  const miniCalInner = root.getElementById('miniCalInner');
  function showRemFeedback(msg, subtle = false) {
    clearTimeout(feedbackTimer);
    remFeedback.textContent = msg;
    remFeedback.classList.toggle('subtle', subtle);
    remFeedback.classList.add('show');
    feedbackTimer = setTimeout(() => {
      remFeedback.classList.remove('show');
    }, 2400);
  }

  function setSlipOpen(kind) {
    openSlipKind = kind || null;
    StageHost.refreshRegions();
    if (openSlipKind !== 'ddl' && calContext?.target === 'ddl') closeMiniCal();
    if (openSlipKind !== 'reminder' && calContext?.target === 'reminder') closeMiniCal();

    for (const [k, slip] of Object.entries(slipEls)) {
      slip.classList.remove('dragging');
      slip.style.transform = '';
      const active = k === openSlipKind;
      slip.classList.toggle('open', active);
      slip.querySelector('.slip-ear-hit').setAttribute('aria-expanded', String(active));
      slip.querySelector('.slip-body').inert = !active;
    }

    if (openSlipKind && slipEls[openSlipKind]) {
      const slipTop = parseFloat(slipEls[openSlipKind].style.getPropertyValue('--top'));
      const bodyH = parseFloat(slipEls[openSlipKind].style.getPropertyValue('--body-h'));
      rimShadowSeam.style.top = (slipTop + 6) + 'px';
      rimShadowSeam.style.height = bodyH + 'px';
      rimShadowSeam.style.opacity = '1';
    } else {
      rimShadowSeam.style.opacity = '0';
    }

    if (openSlipKind) syncSlipContents();
  }

  function syncSlipContents() {
    if (!currentTask) return;

    // 1. DDL Slip
    const mapDue = { '0': dateForOffsetDays(0), '1': dateForOffsetDays(1), 'week': dateForWeekend() };
    slipEls.ddl.querySelectorAll('.mini-date-sticker').forEach((btn) => {
      const targetIso = mapDue[btn.dataset.due];
      const applied = currentTask.date === targetIso;
      btn.classList.toggle('is-applied', applied);
      btn.title = applied ? '点击揭下此日期' : `贴上 ${formatShortDate(targetIso)}`;
    });
    ddlCustomInput.dataset.iso = currentTask.date;
    ddlCustomInput.value = currentTask.date ? formatShortDate(currentTask.date) : '';
    btnDdlClear.hidden = !currentTask.date;

    // 2. Mark Slip
    slipEls.mark.querySelectorAll('.mark-icon-btn').forEach((btn) => {
      const pressed = btn.dataset.mark !== '' && btn.dataset.mark === (currentTask.mark || '');
      btn.setAttribute('aria-pressed', String(pressed));
    });

    // 3. Reminder Slip: Honest real-time absolute presets (zero fake "提前1h")
    remPresetsRow.replaceChildren();
    const now = new Date();
    const todayIso = toIso(now);
    const chipCandidates = [];
    const seenKeys = new Set();
    const pushChip = (label, dateIso, timeStr) => {
      const key = `${dateIso} ${timeStr}`;
      if (seenKeys.has(key) || !isFutureReminder(dateIso, timeStr)) return;
      seenKeys.add(key);
      chipCandidates.push({ label, date: dateIso, time: timeStr });
    };

    if (currentTask.date && currentTask.date >= todayIso) {
      const dObj = parseIso(currentTask.date);
      const prevDay = new Date(dObj);
      prevDay.setDate(prevDay.getDate() - 1);
      pushChip('当天09', currentTask.date, '09:00');
      pushChip('当天18', currentTask.date, '18:00');
      pushChip('前晚20', toIso(prevDay), '20:00');
    }

    const plus1h = addMinutesLocal(now, 60);
    pushChip('1小时后', plus1h.date, plus1h.time);
    if (isFutureReminder(todayIso, '20:00')) pushChip('今晚20', todayIso, '20:00');
    else pushChip('明晚20', dateForOffsetDays(1), '20:00');
    pushChip('明早09', dateForOffsetDays(1), '09:00');

    chipCandidates.slice(0, 3).forEach((p, idx) => {
      const btn = el('button', 'rem-chip-btn');
      btn.type = 'button';
      btn.style.setProperty('--r', [-1.0, 0.4, 0.9][idx] + 'deg');
      btn.title = `${formatShortDate(p.date)} ${p.time}`;
      const cBg = document.createElement('img');
      cBg.src = 'layers/stickers/sticker-rem-chip.png';
      cBg.alt = '';
      btn.append(cBg, el('span', '', p.label));
      btn.onclick = () => {
        if (!isFutureReminder(p.date,p.time)) {syncSlipContents();return;}
        currentTask.reminder = { date: p.date, time: p.time };
        setSlipOpen(null);
        onChange();
      };
      remPresetsRow.append(btn);
    });

    // Store full YYYY-MM-DD in dataset so cross-year dates never lose year!
    const initDate = currentTask.reminder?.date ||
      (currentTask.date && currentTask.date > todayIso ? currentTask.date : plus1h.date);
    remDateInput.dataset.iso = initDate;
    remDateInput.value = formatShortDate(initDate);
    remTimeInput.value = currentTask.reminder?.time || (isFutureReminder(initDate, '20:00') ? '20:00' : plus1h.time);
    btnRemPeel.hidden = !currentTask.reminder;
    remFeedback.textContent = '';
    remFeedback.classList.remove('show');
  }

  /* 6.3 True Pointer Capture Following & Snap */
  slipsLayer.querySelectorAll('.slip-ear-hit').forEach((ear) => {
    const slip = ear.closest('.pull-slip');
    const kind = slip.dataset.kind;
    const travel = parseFloat(slip.style.getPropertyValue('--travel'));
    const slipTop = parseFloat(slip.style.getPropertyValue('--top'));
    const bodyH = parseFloat(slip.style.getPropertyValue('--body-h'));

    let captureId = null;
    let startX = 0;
    let baseX = 0;
    let curX = 0;
    let moved = false;
    let suppressNextClick = false;

    ear.addEventListener('pointerdown', (e) => {
      if (e.button !== 0 && e.pointerType === 'mouse') return;
      captureId = e.pointerId;
      if (e.isTrusted) ear.setPointerCapture(captureId);
      startX = e.clientX;
      baseX = openSlipKind === kind ? travel : 0;
      curX = baseX;
      moved = false;

      // Close any other open slip immediately when dragging a different ear
      if (openSlipKind && openSlipKind !== kind) {
        setSlipOpen(null);
      }
      slip.classList.add('dragging');
      slip.style.transform = `translateX(${curX}px)`;
      rimShadowSeam.style.top = (slipTop + 6) + 'px';
      rimShadowSeam.style.height = bodyH + 'px';
    });

    ear.addEventListener('pointermove', (e) => {
      if (captureId !== e.pointerId) return;
      const dxScreen = e.clientX - startX;
      if (Math.abs(dxScreen) > 4) moved = true;
      const dxLogical = dxScreen / (stage.getBoundingClientRect().width / 904);
      StageHost.refreshRegions();
      curX = Math.max(0, Math.min(travel, baseX + dxLogical));
      slip.style.transform = `translateX(${curX}px)`;
      rimShadowSeam.style.opacity = String((curX / travel).toFixed(2));
    });

    function finishPointer(e, commit) {
      if (captureId !== e.pointerId) return;
      const wasMoved = moved;
      const finalX = curX;
      captureId = null;
      slip.classList.remove('dragging');
      slip.style.transform = '';
      if (ear.hasPointerCapture(e.pointerId)) {
        try { ear.releasePointerCapture(e.pointerId); } catch {}
      }
      if (!commit) {
        setSlipOpen(openSlipKind);
        return;
      }
      if (e.isTrusted) {
        suppressNextClick = true;
        setTimeout(() => { suppressNextClick = false; }, 0);
      }
      if (!wasMoved) {
        setSlipOpen(openSlipKind === kind ? null : kind);
      } else {
        const shouldOpen = finalX >= travel * 0.42;
        setSlipOpen(shouldOpen ? kind : null);
      }
    }

    ear.addEventListener('pointerup', (e) => finishPointer(e, true));
    ear.addEventListener('pointercancel', (e) => finishPointer(e, false));
    ear.addEventListener('lostpointercapture', (e) => {
      if (captureId === e.pointerId) finishPointer(e, true);
    });
    ear.addEventListener('click', (e) => {
      if (e.isTrusted && suppressNextClick) {
        suppressNextClick = false;
        return;
      }
      setSlipOpen(openSlipKind === kind ? null : kind);
    });
  });

  // DDL Controls
  slipEls.ddl.querySelectorAll('.mini-date-sticker').forEach((btn) => {
    btn.onclick = () => {
      if (!currentTask) return;
      const targetIso = btn.dataset.due === '0'
        ? dateForOffsetDays(0)
        : (btn.dataset.due === '1' ? dateForOffsetDays(1) : dateForWeekend());
      currentTask.date = currentTask.date === targetIso ? '' : targetIso;
      setSlipOpen(null);
      onChange();
    };
  });

  ddlCustomInput.oninput = () => { delete ddlCustomInput.dataset.iso; };
  ddlCustomInput.onkeydown = (e) => {
    if (e.key !== 'Enter' || isIme(e)) return;
    e.preventDefault();
    const val = ddlCustomInput.value.trim();
    if (!val) {
      currentTask.date = '';
      setSlipOpen(null);
      onChange();
      return;
    }
    const parsed = ddlCustomInput.dataset.iso || parseNaturalDate(val);
    if (parsed) {
      currentTask.date = parsed;
      setSlipOpen(null);
      onChange();
    } else {
      shakeInput(ddlCustomInput);
    }
  };
  btnDdlClear.onclick = () => {
    if (!currentTask) return;
    currentTask.date = '';
    setSlipOpen(null);
    onChange();
  };
  root.getElementById('btnDdlCal').onclick = () => openMiniCal('ddl');

  // Mark Controls
  slipEls.mark.querySelectorAll('.mark-icon-btn').forEach((btn) => {
    btn.onclick = () => {
      if (!currentTask) return;
      const chosen = btn.dataset.mark;
      currentTask.mark = (chosen === '' || currentTask.mark === chosen) ? '' : chosen;
      setSlipOpen(null);
      onChange();
    };
  });

  // Reminder Controls
  root.getElementById('btnRemCal').onclick = () => openMiniCal('reminder');
  remDateInput.oninput = () => { delete remDateInput.dataset.iso; };
  remTimeInput.addEventListener('wheel', (e) => {
    e.preventDefault();
    const cur = parseNaturalTime(remTimeInput.value) || '20:00';
    const [hh, mm] = cur.split(':').map(Number);
    let mins = hh * 60 + mm + (e.deltaY < 0 ? 15 : -15);
    mins = (mins + 1440) % 1440;
    remTimeInput.value = `${pad2(Math.floor(mins / 60))}:${pad2(mins % 60)}`;
    showRemFeedback('滚轮 15 分刻度微调', true);
  }, { passive: false });

  function commitReminder() {
    if (!currentTask) return;
    const dIso = remDateInput.dataset.iso || parseNaturalDate(remDateInput.value);
    const tStr = parseNaturalTime(remTimeInput.value);
    if (!dIso) {
      shakeInput(remDateInput);
      showRemFeedback('请写有效日期（如 12/20）');
      return;
    }
    if (!tStr) {
      shakeInput(remTimeInput);
      showRemFeedback('请写 24 小时时间（如 20:00）');
      return;
    }
    if (!isFutureReminder(dIso, tStr)) {
      shakeInput(remTimeInput);
      showRemFeedback('请选择两年内的未来时间');
      return;
    }
    currentTask.reminder = { date: dIso, time: tStr };
    setSlipOpen(null);
    onChange();
  }
  root.getElementById('btnRemCommit').onclick = commitReminder;
  [remDateInput, remTimeInput].forEach((inp) => {
    inp.onkeydown = (e) => { if (e.key === 'Enter' && !isIme(e)) { e.preventDefault(); commitReminder(); } };
  });
  btnRemPeel.onclick = () => {
    if (!currentTask) return;
    currentTask.reminder = null;
    setSlipOpen(null);
    onChange();
  };

  /* =========================================================
     INDEPENDENT 6-WEEK MINI CALENDAR (Edge-Aware Positioning)
     ========================================================= */
  function positionMiniCal(target) {
    // Primary anchor: directly below the active open slip, clear of the brass pen (x=574..630)
    const primary = target === 'reminder' ? { x: 636, y: 562 } : { x: 636, y: 354 };
    const fallback = { x: 266, y: 382 }; // Inside lower clipboard when viewport lacks space on right

    const stageRect = stage.getBoundingClientRect();
    const currentScale = stageRect.width / 904;
    const calW = 260 * currentScale;
    const calH = 268 * currentScale;
    const screenX = stageRect.left + primary.x * currentScale;
    const screenY = stageRect.top + primary.y * currentScale;
    const fitsViewport = (screenX + calW <= window.innerWidth - 6) && (screenY + calH <= window.innerHeight - 6);

    const pos = fitsViewport ? primary : fallback;
    miniCal.style.left = pos.x + 'px';
    miniCal.style.top = pos.y + 'px';
    miniCal.dataset.placement = fitsViewport ? 'below-slip' : 'fallback-inside';
  }

  function openMiniCal(target) {
    if (!currentTask) return;
    if (openSlipKind !== target) setSlipOpen(target);
    const baseIso = target === 'reminder'
      ? (remDateInput.dataset.iso || parseNaturalDate(remDateInput.value) || currentTask.reminder?.date || currentTask.date || toIso(todayLocal()))
      : (currentTask.date || toIso(todayLocal()));
    const baseDate = parseIso(baseIso) || todayLocal();
    calContext = { target, monthDate: new Date(baseDate.getFullYear(), baseDate.getMonth(), 1) };
    positionMiniCal(target);
    miniCal.hidden = false;
    StageHost.refreshRegions();
    renderMiniCal();
  }

  function closeMiniCal() {
    calContext = null;
    miniCal.hidden = true;
    StageHost.refreshRegions();
  }

  function renderMiniCal() {
    if (!calContext || !currentTask) return;
    const { target, monthDate } = calContext;
    const year = monthDate.getFullYear();
    const month = monthDate.getMonth();
    const chosenIso = target === 'reminder'
      ? (remDateInput.dataset.iso || parseNaturalDate(remDateInput.value) || currentTask.reminder?.date || '')
      : (currentTask.date || '');
    const todayIso = toIso(todayLocal());

    miniCalInner.replaceChildren();
    const head = el('div', 'cal-head');
    const prev = el('button', 'cal-nav-btn', '‹');
    prev.type = 'button';
    prev.setAttribute('aria-label', '上个月');
    prev.onclick = () => { monthDate.setMonth(month - 1); renderMiniCal(); };

    const title = el('span', 'cal-head-title', `${year} 年 ${month + 1} 月`);
    const next = el('button', 'cal-nav-btn', '›');
    next.type = 'button';
    next.setAttribute('aria-label', '下个月');
    next.onclick = () => { monthDate.setMonth(month + 1); renderMiniCal(); };
    head.append(prev, title, next);
    miniCalInner.append(head);

    const wds = el('div', 'cal-weekdays');
    ['日', '一', '二', '三', '四', '五', '六'].forEach((d) => wds.append(el('span', '', d)));
    miniCalInner.append(wds);

    const grid = el('div', 'cal-grid');
    const firstDay = new Date(year, month, 1).getDay();
    for (let i = 0; i < firstDay; i++) grid.append(el('span'));

    const daysInMonth = new Date(year, month + 1, 0).getDate();
    for (let day = 1; day <= daysInMonth; day++) {
      const isoVal = toIso(new Date(year, month, day));
      const b = el('button', 'cal-day');
      b.type = 'button';
      b.dataset.iso = isoVal;
      if (isoVal === todayIso) b.classList.add('is-today');
      if (isoVal === chosenIso) b.classList.add('is-chosen');
      b.innerHTML = `${RED_CIRCLE_SVG}<span>${day}</span>`;
      b.onclick = () => {
        if (target === 'ddl') {
          currentTask.date = isoVal;
          closeMiniCal();
          setSlipOpen(null);
          onChange();
        } else {
          remDateInput.dataset.iso = isoVal;
          remDateInput.value = formatShortDate(isoVal);
          closeMiniCal();
          remTimeInput.focus();
        }
      };
      grid.append(b);
    }
    miniCalInner.append(grid);

    const foot = el('div', 'cal-foot');
    const clearBtn = el('button', 'cal-ink-act', '揭下日期');
    clearBtn.type = 'button';
    if (target !== 'ddl' || !currentTask.date) clearBtn.hidden = true;
    clearBtn.onclick = () => {
      currentTask.date = '';
      closeMiniCal();
      setSlipOpen(null);
      onChange();
    };
    const closeBtn = el('button', 'cal-ink-act', '收起');
    closeBtn.type = 'button';
    closeBtn.onclick = closeMiniCal;
    foot.append(clearBtn, closeBtn);
    miniCalInner.append(foot);
  }

  stage.addEventListener('pointerdown', (e) => {
    if (!currentTask) return;
    if (!miniCal.hidden && !e.target.closest('#miniCal, #btnDdlCal, #btnRemCal')) closeMiniCal();
    if (openSlipKind && !e.target.closest('.pull-slip, #miniCal, .detail-date-sticker, .detail-reminder-strip, .mark-slot-btn')) {
      setSlipOpen(null);
    }
  });

  // Keep native hit regions aligned with the transformed paper, including hover and snap.
  const moving = new Set();
  let frame = 0;
  function track() {
    StageHost.refreshRegions();
    frame = moving.size && currentTask ? requestAnimationFrame(track) : 0;
  }
  for (const slip of Object.values(slipEls)) {
    const transition = event => {
      if (event.target !== slip || event.propertyName !== 'transform') return;
      if (event.type === 'transitionrun') moving.add(slip);
      else moving.delete(slip);
      if (!frame) track();
    };
    for (const type of ['transitionrun','transitionend','transitioncancel']) slip.addEventListener(type,transition);
  }
  window.addEventListener('resize',()=>{
    if (calContext) positionMiniCal(calContext.target);
    StageHost.refreshRegions();
  });

  function attach(task) {
    currentTask = task;
    slipsLayer.hidden = !task;
    setSlipOpen(null);
    closeMiniCal();
    moving.clear();
    clearTimeout(feedbackTimer);
  }
  function back() {
    if (calContext) closeMiniCal();
    else if (openSlipKind) setSlipOpen(null);
    else return false;
    return true;
  }
  function regions() {
    if (!currentTask) return [];
    const rim = stage.getBoundingClientRect();
    const edge = rim.left + rim.width*572/904;
    const result = [];
    for (const slip of Object.values(slipEls)) {
      for (const node of slip.querySelectorAll('.slip-body,.slip-ear-hit')) {
        const r = node.getBoundingClientRect();
        const x = Math.max(edge,r.x);
        if (r.right>x) result.push([x,r.y,r.right-x,r.height]);
      }
    }
    if (!miniCal.hidden) {
      const r=miniCal.getBoundingClientRect();
      result.push([r.x,r.y,r.width,r.height]);
    }
    return result;
  }
  return {attach,back,regions, toggle:kind=>setSlipOpen(openSlipKind===kind?null:kind),
    close:()=>setSlipOpen(null), editing:()=>!!openSlipKind,
    lock:value=>{slipsLayer.inert=value;miniCal.inert=value;}};
}
