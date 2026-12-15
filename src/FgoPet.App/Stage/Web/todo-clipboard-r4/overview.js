// V4.3 overview. Task writes and completion checks stay in the Stage controller.
function mountTodoOverview(controller) {
  const host = document.createElement('section');
  host.id = 'todo-overview';
  host.hidden = true;
  document.body.append(host);
  const root = host.attachShadow({mode:'open'});
  root.innerHTML = `<link rel="stylesheet" href="overview.css"><link rel="stylesheet" href="detail.css"><link rel="stylesheet" href="slips.css">
  <div class="stage-wrap" id="wrap">
    <div class="stage" id="stage">
      <!-- Z0: Clipboard Shell (cleaned around brass pen) -->
      <img class="shell" src="layers/shell/shell-overview.png" alt="">
      <img class="shell detail-shell" src="layers/shell/shell-detail.png" alt="">
      <section class="detail-area" id="detail" aria-label="单张任务纸" hidden></section>
      <!-- Z2: Cream Backing Pad -->
      <img class="backpaper-img" src="layers/paper/pad-backing.png" alt="">

      <!-- Z10: Active Overview Stack -->
      <div class="stack" id="stack" tabindex="0" aria-label="待办便签纸堆，滚轮或上下方向键拨阅"></div>

      <img class="pocket-back" src="vectors/pocket-cavity-back.svg" alt="">
      <div class="archive" id="archive" aria-label="已完成任务"></div>
      <div class="flight-layer" id="flightLayer" aria-hidden="true"></div>
      <img class="pocket-mouth-shadow" src="vectors/pocket-lip-shadow.svg" alt="">
      <div class="pocket-front" id="pocketFront">
        <img src="layers/shell/pocket-front.png" width="680" height="327" alt="">
        <img src="vectors/pocket-front-overlay.svg" style="position:absolute;inset:0;width:680px;height:327px" alt="">
      </div>
      <button class="grip" data-gesture="move" aria-label="收起夹板，拖动移动，右键查看分类和历史" title="单击收起 · 拖动移动 · 右键查看分类和历史"></button>
      <!-- Z81: Status & Pagination -->
      <div class="status" id="statusBar">
        <button class="pager-btn" id="pageUp" type="button" aria-label="向上拨阅待办纸张" hidden>↑</button>
        <span class="count-label" id="count"></span>
        <button class="pager-btn" id="pageDown" type="button" aria-label="向下拨阅待办纸张" hidden>↓</button>
      </div>

      <!-- Z88-90: Brass Clip & Cast Shadow -->
      <div class="clip-cast" aria-hidden="true"></div>
      <img class="clip" src="layers/shell/clip-front.png" alt="">

      <!-- Z95: Brass pen hit zone -->
      <button class="pen-hit" id="pen" type="button" aria-label="用黄铜笔新增空白任务纸" title="点击黄铜笔 · 抽出空白便签"></button>

      <div class="sr" aria-live="polite" id="live"></div>
    </div>
  </div>
`;
  // Reserve the full artboard, including the extended slips and calendar.
  function fitOverview() {
    const scale = Math.min(0.6, Math.max(1, innerWidth - 12) / 904, Math.max(1, innerHeight - 12) / 945);
    host.style.setProperty('--stage-scale', String(scale));
  }
  fitOverview();
  window.addEventListener('resize', fitOverview);
  let tasks = [], history = [], offset = 0, selectedId = null, drafting = false;
  let returnToGroup;
  function openDetail(task, onBack) {
    if (hasDraft() || controller.busy()) return;
    const current = controller.lookup(task.id);
    if (!current || current.version !== task.version) { refresh();return; }
    if (current.status !== 'Planned') {controller.edit(task.id);return;}
    returnToGroup = onBack;
    selectedId = task.id;
    stack.inert = archive.inert = true;
    paper.open(project(current));
  }
  const completeTask = task => { if (!hasDraft()) controller.complete(task.id, task.version); };
  const restoreTask = index => completeTask(history[index].task);
  const prefersReducedMotion = () => StageHost.motion.matches;
  const paperIndex = id => Array.from(id).reduce((n,c) => (n*31 + c.codePointAt(0)) >>> 0, 0);
  const OVERVIEW_SHEETS = [
    'layers/paper/note-overview-a.png',
    'layers/paper/note-overview-b.png',
    'layers/paper/note-overview-c.png'
  ];
  const HAND_CHECK_SVG = `
    <svg class="box-svg" viewBox="0 0 24 24" aria-hidden="true">
      <path class="box-path" d="M 3.6,4.2 C 9.2,3.4 15.1,3.7 20.3,4.0 C 20.8,9.4 20.5,15.3 20.1,20.2 C 14.5,20.7 8.8,20.4 3.8,20.0 C 3.3,14.6 3.5,9.0 3.6,4.2 Z"/>
    </svg>
    <svg class="tick-svg" viewBox="0 0 34 34" aria-hidden="true">
      <path class="tick-path" d="M 7.5,17.2 C 10.6,21.2 12.8,23.6 14.2,24.4 C 17.8,18.2 22.8,11.6 28.4,6.4"/>
    </svg>
  `;

  const pad2 = (n) => String(n).padStart(2, '0');
  const todayLocal = () => {
    const n = new Date();
    return new Date(n.getFullYear(), n.getMonth(), n.getDate());
  };
  const toIso = (d) => `${d.getFullYear()}-${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`;

  function parseIso(v) {
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(v || '');
    if (!m) return null;
    const d = new Date(+m[1], +m[2] - 1, +m[3]);
    return toIso(d) === v ? d : null;
  }

  function formatShortDate(iso) {
    const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso || '');
    if (!m) return iso || '';
    const nowYear = new Date().getFullYear();
    return Number(m[1]) === nowYear ? `${m[2]}/${m[3]}` : `${m[1].slice(2)}/${m[2]}/${m[3]}`;
  }

  function dateForOffsetDays(days) {
    const d = todayLocal();
    d.setDate(d.getDate() + days);
    return toIso(d);
  }

  function dateForWeekend() {
    const d = todayLocal();
    const dow = d.getDay(); // 0=Sun..6=Sat
    // Upcoming Saturday (if today is Saturday, stay today; if Sunday, stay today)
    const add = dow === 6 || dow === 0 ? 0 : (6 - dow);
    d.setDate(d.getDate() + add);
    return toIso(d);
  }

  function parseNaturalDate(raw) {
    const s = (raw || '').trim();
    if (!s) return null;
    const base = todayLocal();
    if (s === '今日' || s === '今天') return toIso(base);
    if (s === '明日' || s === '明天') return dateForOffsetDays(1);
    if (s === '后天') return dateForOffsetDays(2);
    if (s === '周末' || s === '周六') return dateForWeekend();

    const plus = /^\+(\d{1,3})$/.exec(s);
    if (plus) return dateForOffsetDays(Number(plus[1]));

    // Weekday parsing (Monday-first week semantics for "下周X")
    const wk = /^(下)?周([一二三四五六日天])$/.exec(s);
    if (wk) {
      const map = { '一': 1, '二': 2, '三': 3, '四': 4, '五': 5, '六': 6, '日': 7, '天': 7 };
      const targetIsoDow = map[wk[2]];
      const curIsoDow = base.getDay() === 0 ? 7 : base.getDay();
      if (wk[1]) {
        // Explicit next week (starting next Monday)
        const daysToNextMon = 8 - curIsoDow;
        return dateForOffsetDays(daysToNextMon + (targetIsoDow - 1));
      }
      // This week if upcoming/today, else next occurrence
      let diff = targetIsoDow - curIsoDow;
      if (diff < 0) diff += 7;
      return dateForOffsetDays(diff);
    }

    const full = /^(\d{4})[-./](\d{1,2})[-./](\d{1,2})$/.exec(s);
    if (full) {
      const cand = `${full[1]}-${pad2(full[2])}-${pad2(full[3])}`;
      return parseIso(cand) ? cand : null;
    }

    const yy = /^(\d{2})[-./](\d{1,2})[-./](\d{1,2})$/.exec(s);
    if (yy) {
      const cand = `20${yy[1]}-${pad2(yy[2])}-${pad2(yy[3])}`;
      return parseIso(cand) ? cand : null;
    }

    const md = /^(\d{1,2})[-./](\d{1,2})$/.exec(s);
    if (md) {
      const m = Number(md[1]), day = Number(md[2]);
      let cand = `${base.getFullYear()}-${pad2(m)}-${pad2(day)}`;
      const parsed = parseIso(cand);
      if (!parsed) return null;
      // Cross-year convenience: if >180 days in the past (e.g. typing 01/05 in late Dec), advance 1 year
      if ((base - parsed) / 86_400_000 > 180) {
        cand = `${base.getFullYear() + 1}-${pad2(m)}-${pad2(day)}`;
        return parseIso(cand) ? cand : null;
      }
      return cand;
    }

    const compact4 = /^(\d{2})(\d{2})$/.exec(s);
    if (compact4) {
      return parseNaturalDate(`${compact4[1]}/${compact4[2]}`);
    }
    return null;
  }

  const MAX_VISIBLE = 5;
  const SLOT_Y = [4, 52, 100, 148, 196];
  const SLOT_YDRAFT = [4, 43, 82, 121, 160];
  const SLOT_X = [11, 14, 9, 15, 11];
  const SLOT_ROT = [-0.55, 0.35, -0.25, 0.45, -0.35];

  const stage = root.getElementById('stage');
  const stack = root.getElementById('stack');
  const archive = root.getElementById('archive');
  const flightLayer = root.getElementById('flightLayer');
  const pocketFront = root.getElementById('pocketFront');
  const countEl = root.getElementById('count');
  const pageUp = root.getElementById('pageUp');
  const pageDown = root.getElementById('pageDown');
  const live = root.getElementById('live');
  const isIme = (e) => e.isComposing || e.keyCode === 229;

  function el(tag, cls, txt) {
    const node = document.createElement(tag);
    if (cls) node.className = cls;
    if (txt != null) node.textContent = txt;
    return node;
  }

  function shakeInput(inp) {
    inp.classList.remove('gentle-shake');
    void inp.offsetWidth;
    inp.classList.add('gentle-shake');
  }

  function createPaperSheet(task, slotIndex, opts = {}) {
    const sheet = document.createElement('article');
    sheet.className = 'paper' + (selectedId === task.id && !opts.isDraft ? ' selected' : '');
    if (!opts.isDraft) sheet.dataset.id = String(task.id);
    sheet.tabIndex = opts.isDraft ? -1 : 0;

    const yVal = opts.customY ?? SLOT_Y[slotIndex];
    const yDraftVal = opts.customY ?? SLOT_YDRAFT[slotIndex];
    const rotVal = opts.customRot ?? SLOT_ROT[slotIndex];
    sheet.style.setProperty('--x', SLOT_X[Math.min(slotIndex, 4)] + 'px');
    sheet.style.setProperty('--y', yVal + 'px');
    sheet.style.setProperty('--ydraft', yDraftVal + 'px');
    sheet.style.setProperty('--rot', rotVal + 'deg');
    sheet.style.setProperty('--z', String(10 + slotIndex));

    const bg = document.createElement('img');
    bg.className = 'sheet-bg';
    const sheetIdx = opts.isDraft ? tasks.length : paperIndex(task.id);
    bg.src = OVERVIEW_SHEETS[sheetIdx % OVERVIEW_SHEETS.length];
    bg.alt = '';
    sheet.append(bg);

    const head = el('div', 'head');
    const checkBtn = el('button', 'check');
    checkBtn.type = 'button';
    checkBtn.setAttribute('aria-label', '完成 ' + (task.title || '待办'));
    checkBtn.innerHTML = HAND_CHECK_SVG;
    if (!opts.isDraft) {
      checkBtn.onclick = (e) => { e.stopPropagation(); completeTask(task, sheet); };
    }
    head.append(checkBtn);

    if (!opts.isDraft && (task.mark === 'important' || task.mark === 'urgent')) {
      const m = document.createElement('img');
      m.className = 'ov-mark';
      m.src = task.mark === 'urgent' ? 'layers/stickers/stamp-urgent.png' : 'layers/stickers/stamp-star.png';
      m.alt = task.mark === 'urgent' ? '紧急' : '重要';
      head.append(m);
    }

    const nameSpan = el('span', 'name');
    if (!opts.isDraft) nameSpan.textContent = task.title;
    head.append(nameSpan);

    if (!opts.isDraft && task.date) {
      const tag = el('span', 'ov-date-sticker');
      const tBg = document.createElement('img');
      tBg.src = 'layers/stickers/sticker-date-a.png';
      tBg.alt = '';
      tag.append(tBg, el('span', '', formatShortDate(task.date)));
      head.append(tag);
    }

    sheet.append(head);

    if (!opts.isDraft) {
      const hintText = task.description || '';
      if (hintText) sheet.append(el('div', 'sheet-body-hint', hintText));
      sheet.onclick = () => { if (!controller.busy() && !drafting) openDetail(task); };
      sheet.onkeydown = (e) => {
        if (e.target === sheet && (e.key === 'Enter' || e.key === ' ') && !isIme(e)) {
          e.preventDefault();
          openDetail(task);
        }
      };
    }

    return sheet;
  }

  function buildEmptySheet(visibleCount) {
    const sheet = el('div', 'empty-sheet' + (visibleCount ? ' backing-note' : ''));
    const bg = document.createElement('img');
    bg.className = 'sheet-bg';
    bg.src = 'layers/paper/note-detail-p1.png';
    bg.alt = '';
    sheet.append(bg);

    const canWrite = visibleCount <= 3;
    const writeY = visibleCount ? (4 + (visibleCount - 1) * 48 + 194 + 10) : 0;
    sheet.style.setProperty('--write-y', writeY + 'px');

    if (canWrite) {
      const eHead = el('div', 'empty-head');
      eHead.append(el('span', 'empty-quill-dot'));
      const titleInput = el('input', 'empty-title-input');
      titleInput.maxLength = 500;
      titleInput.type = 'text';
      titleInput.placeholder = '写下一件事…';
      titleInput.setAttribute('aria-label', '在空白便签纸上直接写下新待办');

      const dateWrap = el('label', 'date-tag-input-wrap');
      const dBg = document.createElement('img');
      dBg.src = 'layers/stickers/sticker-date-a.png';
      dBg.alt = '';
      const dateInput = el('input', 'draft-date-input');
      dateInput.type = 'text';
      dateInput.placeholder = '日期';
      dateInput.setAttribute('aria-label', '新待办日期（可选）');
      dateWrap.append(dBg, dateInput);
      eHead.append(titleInput, dateWrap);
      sheet.append(eHead);

      const commitQuick = async () => {
        const val = titleInput.value.trim();
        if (!val || controller.busy()) {
          if (!val) shakeInput(titleInput);
          return;
        }
        const rawDate = dateInput.value.trim();
        let parsedDate = '';
        if (rawDate) {
          parsedDate = parseNaturalDate(rawDate) || '';
          if (!parsedDate) { shakeInput(dateInput); return; }
        }

        if (!await create(val, parsedDate)) return;
        renderOverview();
      };

      const onKey = (e) => {
        if (e.key === 'Enter' && !isIme(e)) {
          e.preventDefault();
          commitQuick();
        } else if (e.key === 'Escape' && !isIme(e)) {
          e.preventDefault();
          titleInput.value = '';
          dateInput.value = '';
          titleInput.blur();
        }
      };
      titleInput.onkeydown = onKey;
      dateInput.onkeydown = onKey;
      sheet.onclick = (e) => {
        if (e.target !== dateInput && e.target !== titleInput) titleInput.focus();
      };
    }

    sheet.append(el('div', 'empty-guide', '写完按回车贴上，或点击袋内已完成纸条取回'));
    return sheet;
  }

  function renderOverview() {
    const maxOffset = Math.max(0, tasks.length - MAX_VISIBLE);
    offset = Math.max(0, Math.min(offset, maxOffset));
    stack.replaceChildren();
    stack.classList.remove('drafting-condensed');

    const visible = tasks.slice(offset, offset + MAX_VISIBLE);
    stack.append(buildEmptySheet(visible.length));
    visible.forEach((t, i) => stack.append(createPaperSheet(t, i)));

    stage.classList.toggle('has-pages', tasks.length > MAX_VISIBLE);
    if (tasks.length > MAX_VISIBLE) {
      countEl.textContent = `${tasks.length} 张待办 · 第 ${offset + 1}–${Math.min(tasks.length, offset + MAX_VISIBLE)} 张`;
      pageUp.hidden = false;
      pageDown.hidden = false;
      pageUp.disabled = offset <= 0;
      pageDown.disabled = offset >= maxOffset;
    } else if (tasks.length > 0) {
      countEl.textContent = `${tasks.length} 张待办`;
      pageUp.hidden = true;
      pageDown.hidden = true;
    } else {
      countEl.textContent = history.length ? `已收齐 ${history.length} 张` : '0 张待办';
      pageUp.hidden = true;
      pageDown.hidden = true;
    }
    renderArchive();
  }

  function renderArchive() {
    archive.replaceChildren();
    const maxShown = 4;
    const startIdx = Math.max(0, history.length - maxShown);
    const shown = history.slice(startIdx);
    const tiltPattern = [-1.1, 1.0, -0.6, 0.45, 0];

    shown.forEach((entry, i) => {
      const fromFront = shown.length - 1 - i;
      const histIndex = startIdx + i;
      const isFrontmost = fromFront === 0;

      const btn = el('button', 'arch-slip');
      btn.type = 'button';
      btn.dataset.histIndex = String(histIndex);
      const ax = isFrontmost ? 0 : ((i % 2 === 0 ? -1 : 1) * (3 + fromFront * 2));
      const ay = 14 - fromFront * 4;
      const ar = isFrontmost ? 0 : tiltPattern[(tiltPattern.length - 1) - fromFront];
      btn.style.setProperty('--ax', ax + 'px');
      btn.style.setProperty('--ay', ay + 'px');
      btn.style.setProperty('--ar', ar + 'deg');
      btn.style.zIndex = String(i + 1);
      btn.title = '点击取回：' + entry.task.title;
      btn.setAttribute('aria-label', '从收纳袋取回 ' + entry.task.title);
      btn.onclick = () => restoreTask(histIndex, btn);

      const bg = document.createElement('img');
      bg.className = 'sheet-bg';
      bg.src = OVERVIEW_SHEETS[paperIndex(entry.task.id) % OVERVIEW_SHEETS.length];
      bg.alt = '';

      const tick = el('span', 'tick');
      tick.innerHTML = `<svg viewBox="0 0 34 34" aria-hidden="true"><path d="M7 17 L14 24 L29 7" fill="none" stroke="#4E7258" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
      const title = el('span', 'arch-title', entry.task.title);
      btn.append(bg, tick, title);

      if (entry.task.date) {
        const tag = el('span', 'ov-date-sticker');
        const tBg = document.createElement('img');
        tBg.src = 'layers/stickers/sticker-date-a.png';
        tBg.alt = '';
        tag.append(tBg, el('span', '', formatShortDate(entry.task.date)));
        btn.append(tag);
      }

      archive.append(btn);
    });
  }

  function movePage(dir) {
    if (controller.busy() || hasDraft()) return;
    const maxOffset = Math.max(0, tasks.length - MAX_VISIBLE);
    const nextOffset = Math.max(0, Math.min(offset + dir, maxOffset));
    if (nextOffset !== offset) {
      offset = nextOffset;
      renderOverview();
      live.textContent = `当前显示第 ${offset + 1} 到 ${Math.min(tasks.length, offset + MAX_VISIBLE)} 张待办`;
    }
  }

  /* 6.2 Brass Pen -> Genuine Blank Draft Sheet (no sample text/date) */
  function beginDraft() {

    if (paper.active()) {void paper.leave(beginDraft);return;}
    if (controller.busy() || drafting) return;

    if (hasDraft() || tasks.length === 0) {
      const emptyInp = stack.querySelector('.empty-title-input');
      if (emptyInp) { emptyInp.focus(); return; }
    }

    drafting = true;
    const visibleCount = Math.min(tasks.length, MAX_VISIBLE);
    const isFull = visibleCount >= MAX_VISIBLE;
    if (isFull) stack.classList.add('drafting-condensed');

    const draftY = isFull ? 196 : (4 + visibleCount * 48);
    const draftCard = createPaperSheet(
      { id: -1, title: '', date: '' },
      visibleCount,
      { isDraft: true, customY: draftY, customRot: 0.25 }
    );
    draftCard.classList.add('draft', 'entering');
    draftCard.querySelector('.check').style.visibility = 'hidden';

    const titleInput = el('input', 'draft-title-input');
    titleInput.maxLength = 500;
    titleInput.type = 'text';
    titleInput.placeholder = '写下一件新待办…';
    titleInput.setAttribute('aria-label', '新任务名称');
    draftCard.querySelector('.name').append(titleInput);

    const dateWrap = el('label', 'date-tag-input-wrap');
    dateWrap.title = '可选日期标签（如 12/20、明日）';
    const dBg = document.createElement('img');
    dBg.src = 'layers/stickers/sticker-date-a.png';
    dBg.alt = '';
    const dateInput = el('input', 'draft-date-input');
    dateInput.type = 'text';
    dateInput.maxLength = 10;
    dateInput.placeholder = '日期';
    dateInput.setAttribute('aria-label', '新任务日期（可选）');
    dateWrap.append(dBg, dateInput);
    draftCard.querySelector('.head').append(dateWrap);

    const actions = el('div', 'draft-actions');
    const saveBtn = el('button', 'mini-action-btn primary', '✓ 写好 · Enter');
    saveBtn.type = 'button';
    const cancelBtn = el('button', 'mini-action-btn', '收回 · Esc');
    cancelBtn.type = 'button';
    actions.append(saveBtn, cancelBtn);
    draftCard.append(actions);

    stack.append(draftCard);
    titleInput.focus();

    let closed = false;
    async function finishDraft(save) {
      if (closed || !drafting || controller.busy()) return;
      const text = titleInput.value.trim();
      const rawDate = dateInput.value.trim();

      if (save) {
        if (!text) {
          shakeInput(titleInput);
          titleInput.focus();
          return;
        }
        let parsedDate = '';
        if (rawDate) {
          parsedDate = parseNaturalDate(rawDate) || '';
          if (!parsedDate) {
            shakeInput(dateInput);
            dateInput.focus();
            return;
          }
        }

        if (!await create(text, parsedDate)) return;
        closed = true;
        drafting = false;
        live.textContent = '已贴上空白新便签 ' + text;
      } else {
        closed = true;
        drafting = false;
        live.textContent = '已收回空白便签纸';
      }
      renderOverview();
    }

    saveBtn.onclick = () => finishDraft(true);
    cancelBtn.onclick = () => finishDraft(false);
    const onKey = (e) => {
      if (e.key === 'Enter' && !isIme(e)) { e.preventDefault(); finishDraft(true); }
      else if (e.key === 'Escape' && !isIme(e)) { e.preventDefault(); finishDraft(false); }
    };
    titleInput.onkeydown = onKey;
    dateInput.onkeydown = onKey;
  }

  stack.addEventListener('wheel', (e) => {
    if (tasks.length > MAX_VISIBLE) {
      e.preventDefault();
      if (!stack._wheelLock) {
        movePage(Math.sign(e.deltaY));
        stack._wheelLock = true;
        setTimeout(() => { stack._wheelLock = false; }, 160);
      }
    }
  }, { passive: false });

  stack.addEventListener('keydown', (e) => {
    if (!drafting && !['INPUT', 'TEXTAREA'].includes(e.target.tagName) && (e.key === 'ArrowDown' || e.key === 'ArrowUp')) {
      e.preventDefault();
      movePage(e.key === 'ArrowDown' ? 1 : -1);
    }
  });

  pageUp.onclick = () => movePage(-1);
  pageDown.onclick = () => movePage(1);
  root.getElementById('pen').onclick = beginDraft;

  function project(item) {
    return {...item, date:item.due, mark: item.priority === '紧急' ? 'urgent' : item.priority === '重要' ? 'important' : ''};
  }
  function sync() {
    tasks = controller.items().filter(x => x.status !== 'Completed').map(project);
    history = controller.items().filter(x => x.status === 'Completed')
      .sort((a,b) => a.completedAt - b.completedAt).map(item => ({task:project(item)}));
  }
  async function create(title, date) {
    const fields = [...stack.querySelectorAll('input')];
    fields.forEach(input => input.readOnly = true);
    try {
      const saved = await controller.create(title, date);
      if (!saved) return false;
      sync();
      selectedId = saved.id;
      offset = Math.max(0, tasks.findIndex(item => item.id === selectedId) - MAX_VISIBLE + 1);
      live.textContent = '已写下新待办';
      return true;
    } finally { fields.forEach(input => input.readOnly = false); }
  }
  function hasDraft() {
    return drafting || [...stack.querySelectorAll('input')].some(input => input.value || root.activeElement === input);
  }
  let pendingRefresh = false;
  function refresh(revealId) {
    if (host.hidden) return;
    if (paper.active()) {paper.refresh();return;}
    if (hasDraft()) { pendingRefresh = true; return; }
    pendingRefresh = false;
    sync();
    if (revealId) {
      const index = tasks.findIndex(task => task.id === revealId);
      if (index >= 0) offset = Math.max(index - MAX_VISIBLE + 1, Math.min(index, offset));
    }
    renderOverview();
  }
  async function receive(id, completed, signal) {
    if (host.hidden || prefersReducedMotion() || signal.aborted) return;
    if (!completed) {
      sync();
      selectedId = id;
      offset = Math.max(0, tasks.findIndex(t => t.id === id) - MAX_VISIBLE + 1);
      renderOverview();
    }
    const sheet = stack.querySelector('[data-id="' + CSS.escape(id) + '"]');
    if (!sheet) return;
    if (completed) {
      sheet.classList.add('done');
      await new Promise(resolve => setTimeout(resolve, 170));
      if (signal.aborted || host.hidden || !sheet.isConnected) return;
    }
    const fly = sheet.cloneNode(true);
    fly.inert = true;
    fly.classList.add('fly');
    const x = 56 + parseFloat(sheet.style.getPropertyValue('--x'));
    const y = parseFloat(sheet.style.getPropertyValue('--y'));
    const dx = 71 - x;
    const origin = getComputedStyle(sheet).transform;
    const frames = completed ? [
      {transform:origin},
      {transform:`translate(${dx*.14}px,${y-9}px) rotate(1.1deg)`,offset:.18},
      {transform:`translate(${dx*.72}px,320px) rotate(-1.6deg)`,offset:.64},
      {transform:`translate(${dx}px,400px)`}
    ] : [
      {transform:`translate(${dx}px,398px)`},
      {transform:`translate(${dx*.45}px,243px) rotate(1deg)`,offset:.52},
      {transform:origin}
    ];
    Object.assign(fly.style,{left:x+'px',top:'234px'});
    flightLayer.replaceChildren(fly);
    sheet.style.visibility = 'hidden';
    const duration = completed ? 600 : 460;
    const animation = fly.animate(frames,{duration,easing:'cubic-bezier(.32,.08,.24,1)',fill:'forwards'});
    const cancel = () => animation.cancel();
    signal.addEventListener('abort', cancel, {once:true});
    // A hidden WebView can suspend its animation timeline. Never hold a committed write open.
    const timeout = setTimeout(cancel, duration + 100);
    try {
      await animation.finished;
      if (completed) {
        pocketFront.classList.remove('receive-pulse');
        void pocketFront.offsetWidth;
        pocketFront.classList.add('receive-pulse');
      }
    } catch (error) {
      if (error.name !== 'AbortError') throw error;
    } finally {
      clearTimeout(timeout);
      signal.removeEventListener('abort',cancel);
      sheet.style.visibility = '';
      fly.remove();
    }
  }
  const paper = mountTodoDetail({
    stage, root, isIme, shakeInput,
    dates:{pad2,todayLocal,toIso,parseIso,formatShortDate,dateForOffsetDays,dateForWeekend,parseNaturalDate},
    detail:root.getElementById('detail'), el, HAND_CHECK_SVG, formatShortDate, controller, project,
    dismiss(navigating){
      const back = returnToGroup;
      returnToGroup = null;
      stack.inert = archive.inert = false;
      refresh(selectedId);
      if (back && !navigating) {back();return;}
      stack.querySelector('.selected')?.focus({preventScroll:true});
    }
  });
  const notice = document.querySelector('#notice');
  const frame = document.querySelector('#frame');
  function show(visible) {
    if (visible === !host.hidden) return;
    host.hidden = !visible;
    frame.style.visibility = visible ? 'hidden' : '';
    frame.inert = visible;
    (visible ? document.body : frame).append(notice);
    refresh();
    StageHost.refreshRegions();
  }
  const grip = root.querySelector('.grip');
  controller.bindGrip(grip);
  grip.oncontextmenu = event => {
    event.preventDefault();
    if (paper.active()) {void paper.leave(controller.list);return;}
    if (!hasDraft() && !controller.busy()) controller.list();
  };
  root.addEventListener('keydown', event => {
    if (isIme(event) || event.defaultPrevented || drafting) event.stopPropagation();
    if (event.key === 'Escape' && !isIme(event) && !event.defaultPrevented) {
      event.stopPropagation();
      if (paper.active()) paper.back();
      else controller.fold();
    }
  });
  root.addEventListener('focusout', () => {
    if (!drafting && stack.querySelector("input")) setTimeout(() => { if (pendingRefresh) refresh(); }, 0);
  });
  function regions() {
    if (host.hidden) return [];
    const rect = stage.getBoundingClientRect();
    const scale = rect.width / 904;
    // Keep transparent space around the stepped silhouette out of WM_NCHITTEST.
    return [[235,18,116,105],[175,123,236,35],[125,158,340,28],
      [24,186,548,698],[44,884,508,14],[574,584,56,260]]
      .map(([x,y,w,h]) => [rect.x+x*scale,rect.y+y*scale,w*scale,h*scale]).concat(paper.regions());
  }
  return {show, openDetail, refresh, regions, hasDraft:()=>hasDraft()||paper.active(), paper, receive, anchor:stack, pocket:pocketFront, visible:() => !host.hidden};
}
