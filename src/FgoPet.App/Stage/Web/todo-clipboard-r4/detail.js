'use strict';

// Only the text and ordered steps cross the Stage boundary. Pages are a view.
function mountTodoDetail({stage, root, dates, isIme, shakeInput, detail, el, HAND_CHECK_SVG, formatShortDate, controller, project, dismiss}) {
  const DETAIL_SHEETS = ['layers/paper/note-detail-p1.png','layers/paper/note-detail-p2.png'];
  const blankPage = () => ({note:'', steps:[]});
  const createStep = () => ({id:'step-'+crypto.randomUUID(), text:'', done:false});
  let currentTask = null, detailPage = 0;

  const slips = mountTodoSlips({stage,root,dates,el,isIme,shakeInput,onChange(){
    if (!currentTask) return;
    renderDetail();
    changed();
  }});

  function reminderFromUtc(utc) {
    const [date,time] = formatReminderInput(utc).split('T');
    return date ? {date,time} : null;
  }

  function reminderDirty(t) {
    return t.reminder !== t.savedReminder;
  }

  function open(item) {
    if (currentTask) return;
    const first = {note:item.description, steps:item.steps.map(s=>({id:s.id,text:s.title,done:s.done}))};
    currentTask = {...item, pages:[first], saved:item, composing:false, pending:null, timer:null,
      reminder: reminderFromUtc(item.remindAtUtc)};
    currentTask.savedReminder = currentTask.reminder;
    slips.attach(currentTask);
    detailPage = 0;
    stage.classList.add('detail-mode');
    detail.hidden = false;
    renderDetail();
    detail.querySelector('.detail-title')?.focus({preventScroll:true});
  }

  function fields(t) {
    const steps = t.pages.flatMap(page=>page.steps);
    return {
      title:t.title.trim(),
      description:t.pages.map(page=>page.note).join(''),
      steps:steps.filter(s=>s.text.trim()).map((s,order)=>({
        id:s.id, title:s.text.trim(), order, isCompleted:s.done
      }))
    };
  }

  function changes(t) {
    const data = fields(t);
    const saved = t.saved;
    const patch = {};
    if (t.date !== saved.due) patch.dueAtUtc = t.date ? new Date(t.date+'T23:59:00').toISOString() : null;
    if (t.mark !== project(saved).mark) patch.priority = t.mark==='urgent' ? 'high' : t.mark==='important' ? 'normal' : 'low';
    if (data.title !== saved.title) patch.title = data.title;
    if (data.description.trim() !== saved.description) patch.description = data.description.trim() || null;
    // Clearing an existing row while typing must not act like pressing delete.
    if (!emptyExistingStep(t) && JSON.stringify(data.steps.map(s=>[s.id,s.title,s.isCompleted])) !==
        JSON.stringify(saved.steps.map(s=>[s.id,s.title,s.done]))) patch.steps = data.steps;
    return patch;
  }

  function emptyExistingStep(t) {
    return t.pages.some(p => p.steps.some(s => !s.text.trim() && t.saved.steps.some(old => old.id === s.id)));
  }

  function changed() {
    const t = currentTask;
    if (!t || t.composing || t.conflict || t.closing) return;
    clearTimeout(t.timer);
    t.timer = setTimeout(()=>void flush(t),450);
  }

  function flagConflict(t) {
    t.conflict = true;
    clearTimeout(t.timer);
    Desk.notice('任务已在其他位置更改，当前草稿已保留');
  }

  async function flush(t) {
    clearTimeout(t.timer);
    if (t.pending && !await t.pending) return false;
    if (t !== currentTask || t.composing || t.conflict) return false;
    if (t.pending) return flush(t);
    const patch = changes(t);
    const writeTask = Object.keys(patch).length > 0;
    const writeReminder = reminderDirty(t);
    if (!writeTask && !writeReminder) return true;
    if (!t.title.trim()) { Desk.notice('请填写任务标题'); return false; }
    if (controller.lookup(t.id)?.version !== t.saved.version) {
      flagConflict(t);
      return false;
    }
    const reminder = t.reminder;
    const expected = t.saved.remindAtUtc;
    // Advance the task version even if the separate reminder write needs a retry.
    async function commit() {
      if (writeTask) {
        t.saved = await controller.save({id:t.id, expectedEtag:t.saved.version, ...patch});
        if (!writeReminder && t.saved.remindAtUtc !== expected && !reminderDirty(t)) {
          t.savedReminder = t.reminder = reminderFromUtc(t.saved.remindAtUtc);
        }
      }
      if (writeReminder) {
        const when = reminder ? new Date(reminder.date+'T'+reminder.time+':00').toISOString() : null;
        const stored = await controller.setReminder(t.id,when,expected);
        t.saved = {...t.saved,remindAtUtc:stored};
        t.savedReminder = reminder;
      }
      return true;
    }
    t.pending = commit().catch(error=>{
      if (['TODO_CONFLICT','TODO_NOT_FOUND'].includes(error.message)) flagConflict(t);
      else Desk.notice('保存失败，草稿已保留。放回时将重试');
      return false;
    }).finally(()=>{ t.pending=null; });
    return t.pending;
  }

  function finish(t, next) {
    if (currentTask !== t) return;
    clearTimeout(t.timer);
    slips.attach(null);
    currentTask = null;
    detail.hidden = true;
    detail.replaceChildren();
    stage.classList.remove('detail-mode');
    dismiss(!!next);
    next?.();
  }

  async function leave(next) {
    const t = currentTask;
    if (!t || t.composing || t.closing) return;
    t.closing = true;
    slips.lock(true);
    detail.inert = true;
    const ok = await flush(t);
    detail.inert = false;
    slips.lock(false);
    t.closing = false;
    if (ok && emptyExistingStep(t)) {
      Desk.notice('请填写空白步骤，或用右侧的 × 删除它');
      return;
    }
    if (ok && !reminderDirty(t) && !Object.keys(changes(t)).length) { finish(t,next); return; }
    if (t.conflict || !t.title.trim()) {
      Desk.dialog(t.conflict?'任务已变化':'标题不能为空',
        '<p>本地草稿尚未保存。放弃后将重新读取任务。</p>',
        [['放弃草稿',()=>{finish(t);void controller.reload()},'danger'],['继续查看草稿']],1);
    }
  }
  const closeDetail = () => void leave();
  function more() {
    const id = currentTask.id;
    void leave(()=>controller.edit(id));
  }

  function refresh() {
    const t = currentTask;
    if (!t || t.pending || t.closing || t.conflict) return;
    const remote = controller.lookup(t.id);
    if (remote?.version === t.saved.version) {
      if (remote.remindAtUtc !== t.saved.remindAtUtc) {
        if (reminderDirty(t)) {flagConflict(t);return;}
        t.saved = remote;
        t.savedReminder = t.reminder = reminderFromUtc(remote.remindAtUtc);
        const strip = detail.querySelector('.detail-reminder-strip');
        if (!t.reminder) strip?.remove();
        else if (strip) strip.querySelector('span').textContent = formatShortDate(t.reminder.date)+' '+t.reminder.time;
        else if (!t.composing && !detail.contains(detail.getRootNode().activeElement)) renderDetail();
      }
      return;
    }
    if (t.composing || reminderDirty(t) || slips.editing() || Object.keys(changes(t)).length || t.pages.some(p=>p.steps.some(s=>!s.text.trim()))) {
      flagConflict(t);
      return;
    }
    if (remote?.status === 'Planned') {
      clearTimeout(t.timer);
      currentTask = null;
      open(project(remote));
    } else {
      finish(t);
      Desk.notice('任务状态已更新');
    }
  }
  detail.addEventListener('compositionstart',()=>{
    if(currentTask){currentTask.composing=true;clearTimeout(currentTask.timer)}
  });
  detail.addEventListener('compositionend',()=>{
    if(currentTask){currentTask.composing=false;changed()}
  });
  detail.addEventListener('input',changed);
  detail.addEventListener('contextmenu',event=>{
    if(!event.target.closest('textarea')) { event.preventDefault();more(); }
  });

  function autoResizeTextarea(ta, minHeight = 30) {
    if (!ta) return;
    ta.style.height = 'auto';
    ta.style.height = Math.max(minHeight, ta.scrollHeight) + 'px';
  }

  // Measure live font metrics. Split only on mount or page turn, never during IME input.
  function distribute(t, area, notes) {
    const current = t.pages[detailPage];
    const lines = Math.max(2, Math.floor((area.clientHeight-32)/30));
    const probe = notes.cloneNode();
    probe.classList.add('page-probe');
    probe.style.width = area.clientWidth+'px';
    probe.style.height = '0';
    area.append(probe);
    const measure = value => {
      probe.value=value;
      return Math.max(1,Math.round(probe.scrollHeight/30));
    };
    const pages = [];
    let remaining = current.note;
    let budget = lines;
    do {
      let end = remaining.length;
      // Bound each measurement even for thousands of explicit line breaks.
      const sample = remaining.slice(0, 512);
      if (sample.length < end || measure(sample)>budget) {
        let lo=1,hi=sample.length;
        while (lo<hi) {
          const mid=Math.ceil((lo+hi)/2);
          if (measure(remaining.slice(0,mid))<=budget) lo=mid;
          else hi=mid-1;
        }
        end=lo;
        if (/[\uD800-\uDBFF]/.test(remaining[end-1])) end++;
      }
      const note=remaining.slice(0,end);
      pages.push({note,steps:[]});
      remaining=remaining.slice(end);
      budget=8;
    } while (remaining);
    let last=pages.at(-1);
    let free=(pages.length===1?lines:8)-measure(last.note);
    probe.style.width=Math.max(1,area.clientWidth-65)+'px';
    for (const step of current.steps) {
      const height=measure(step.text);
      if (height>free && (last.steps.length || last.note)) {
        last=blankPage();
        pages.push(last);
        free=7;
      }
      last.steps.push(step);
      free-=height;
    }
    probe.remove();
    if (pages.length===1) return false;
    t.pages.splice(detailPage,1,...pages);
    return true;
  }
  function sticker(node, kind, label) {
    const corner = el('button','peel-corner-hit');
    corner.type = 'button';
    corner.setAttribute('aria-label',label);
    corner.title = label;
    const badge = el('img','peel-corner-badge');
    badge.src = 'layers/stickers/sticker-peel-corner.png';
    badge.alt = '';
    corner.append(badge);
    corner.onclick = event => {
      event.stopPropagation();
      const t = currentTask;
      slips.close();
      if (kind==='ddl') t.date = '';
      else t.reminder = null;
      node.classList.add('peeling');
      changed();
      setTimeout(()=>{if (currentTask===t && node.isConnected) renderDetail()},130);
    };
    node.onclick = () => slips.toggle(kind);
    node.onkeydown = e => {
      if (e.target===node && (e.key==='Enter' || e.key===' ')) { e.preventDefault();node.click(); }
    };
    node.append(corner);
  }

  function renderDetail() {
    if (!currentTask) return;
    const t = currentTask;
    const p = t.pages[detailPage];
    detail.replaceChildren();

    // Stacked paper peek under brass clip
    const peek = el('button', 'stack-peek-btn');
    peek.type = 'button';
    peek.title = '放回便签堆';
    peek.setAttribute('aria-label', '放回便签堆');
    peek.append(el('span', 'stack-peek-slice back'), el('span', 'stack-peek-slice mid'), el('span', 'stack-peek-hint', '↶ 放回纸堆'));
    peek.onclick = closeDetail;
    detail.append(peek);

    const sheet = el('article', 'detail-sheet has-dogear');
    const bg = document.createElement('img');
    bg.className = 'detail-sheet-bg';
    bg.src = DETAIL_SHEETS[detailPage % DETAIL_SHEETS.length];
    bg.alt = '';
    sheet.append(bg);

    const flow = el('div', 'detail-flow');

    if (detailPage === 0) {
      const head = el('div', 'detail-head' + (t.date ? ' has-date' : ''));

      // 3.2 Only render mark slot when mark actually exists (zero empty indent when unmarked)
      if (t.mark === 'important' || t.mark === 'urgent') {
        const markBtn = el('button', 'mark-slot-btn');
        markBtn.type = 'button';
        markBtn.title = '更换或擦除重要标记';
        markBtn.setAttribute('aria-label', '更换或擦除重要标记');
        const stampImg = document.createElement('img');
        stampImg.src = t.mark === 'urgent' ? 'layers/stickers/stamp-urgent.png' : 'layers/stickers/stamp-star.png';
        stampImg.alt = t.mark === 'urgent' ? '紧急' : '重要';
        markBtn.append(stampImg);

        markBtn.onclick = () => slips.toggle('mark');
        head.append(markBtn);
      }

      const titleInput = el('textarea', 'detail-title');
      titleInput.rows = 1;
      titleInput.value = t.title;
      titleInput.placeholder = '写下任务标题…';
      titleInput.setAttribute('aria-label', '任务标题');
      titleInput.oninput = () => {
        t.title = titleInput.value;
        autoResizeTextarea(titleInput, 32);
        updateOverflowCue();
      };

      titleInput.maxLength = 500;
      head.append(titleInput);
      flow.append(head);

      if (t.date) {
        const dateBtn = el('div', 'detail-date-sticker');
        dateBtn.setAttribute('role', 'button');
        dateBtn.tabIndex = 0;
        dateBtn.title = '点击修改期限';
        const dBg = document.createElement('img');
        dBg.className = 'sticker-bg';
        dBg.src = 'layers/stickers/sticker-date-a.png';
        dBg.alt = '';
        const dTxt = el('span', '', formatShortDate(t.date));

        sticker(dateBtn,'ddl','揭下期限贴');
        dateBtn.append(dBg,dTxt);
        sheet.append(dateBtn);
      }

      if (t.reminder) {
        const reminderEl = el('div', 'detail-reminder-strip');
        reminderEl.setAttribute('role', 'button');
        reminderEl.tabIndex = 0;
        reminderEl.title = '点击修改提醒';
        const rBg = document.createElement('img');
        rBg.className = 'sticker-bg';
        rBg.src = 'layers/stickers/sticker-reminder.png';
        rBg.alt = '';
        const rBell = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        rBell.setAttribute('class', 'rem-bell-svg');
        rBell.setAttribute('viewBox', '0 0 24 24');
        rBell.setAttribute('aria-hidden', 'true');
        rBell.innerHTML = `<path d="M12 3.5c-3.1 0-5.2 2.2-5.2 5.4 0 2.9-.8 4.8-2 6.2h14.4c-1.2-1.4-2-3.3-2-6.2 0-3.2-2.1-5.4-5.2-5.4Z" fill="none" stroke="#46684f" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/><path d="M9.8 15.6c.4 1.3 1.2 2 2.2 2s1.8-.7 2.2-2M12 2.2v1.2" fill="none" stroke="#46684f" stroke-width="1.8" stroke-linecap="round"/>`;
        const rTxt = el('span','',formatShortDate(t.reminder.date)+' '+t.reminder.time);
        sticker(reminderEl,'reminder','揭下提醒胶带');
        reminderEl.append(rBg,rBell,rTxt);
        flow.append(reminderEl);
      }
    } else {
      const cHead = el('div', 'cont-head');
      cHead.append(el('span', 'cont-title', `${t.title} · 续页 ${detailPage + 1}`));
      flow.append(cHead);
    }

    const writingArea = el('div', 'detail-writing-area');
    const notes = el('textarea', 'detail-notes');
    notes.rows = 1;
    notes.value = p.note || '';
    notes.placeholder = detailPage === 0 ? '在这里写备注…' : '继续写备注…';
    notes.setAttribute('aria-label', '任务备注');

    notes.maxLength = 4000 - t.pages.reduce((sum,page)=>sum+(page===p?0:page.note.length),0);
    notes.oninput = () => {
      p.note = notes.value;
      autoResizeTextarea(notes, 30);
      updateOverflowCue();
    };
    writingArea.append(notes);

    const stepsList = el('div', 'detail-steps-list');
    p.steps.forEach((st, i) => {
      stepsList.append(buildStepRow(p, st, i));
    });
    writingArea.append(stepsList);

    const addBtn = el('button', 'add-step-btn', '＋ 记下下一步…');
    addBtn.type = 'button';
    addBtn.onclick = () => {

      if (t.pages.reduce((n,page)=>n+page.steps.length,0)>=20) {
        Desk.notice('每项任务最多 20 个步骤');
        return;
      }
      // If current page is already full, seamlessly open/turn to continuation page
      const remaining = writingArea.clientHeight - addBtn.offsetTop;
      if (remaining < 28 && (p.note || p.steps.length > 0)) {
        if (detailPage >= t.pages.length - 1) t.pages.push(blankPage());
        detailPage++;
        t.pages[detailPage].steps.unshift(createStep());
        renderDetail();
        const inputs = detail.querySelectorAll('.detail-step textarea');
        inputs[0]?.focus();
        return;
      }
      const newStep = createStep();
      p.steps.push(newStep);
      const rowEl = buildStepRow(p, newStep, p.steps.length - 1);
      stepsList.append(rowEl);
      const ta = rowEl.querySelector('textarea');
      autoResizeTextarea(ta, 30);
      ta.focus();
      updateOverflowCue();
    };
    writingArea.append(addBtn);

    flow.append(writingArea);
    sheet.append(flow);

    const overflowCue = el('button', 'page-overflow-cue', '内容较多 · 点右下折角续页 →');
    overflowCue.type = 'button';
    overflowCue.hidden = true;
    overflowCue.onclick = () => turnOrAddPage();

    function updateOverflowCue() {
      const overflowing = writingArea.scrollHeight > writingArea.clientHeight + 4;
      overflowCue.hidden = !overflowing;
    }

    sheet.append(overflowCue);

    const foot = el('div', 'page-foot-overlay');
    const prevBtn = el('button', 'page-prev-ink', '‹');
    prevBtn.type = 'button';
    prevBtn.title = '上一页';
    prevBtn.setAttribute('aria-label', '上一页');
    prevBtn.hidden = detailPage === 0;
    prevBtn.onclick = () => { detailPage = Math.max(0, detailPage - 1); renderDetail(); };
    foot.append(prevBtn, el('span', '', `${detailPage + 1} / ${t.pages.length}`));
    sheet.append(foot);

    const isLast = detailPage >= t.pages.length - 1;

    function turnOrAddPage() {
      if (t.composing) return;
      distribute(t,writingArea,notes);
      if (detailPage === t.pages.length-1) t.pages.push(blankPage());
      detailPage++;
      renderDetail();
    }

    const dogear = el('button', 'dogear-btn');
    dogear.type = 'button';
    dogear.title = isLast ? '翻开新续页' : '下一页';
    dogear.setAttribute('aria-label', dogear.title);
    const dImg = document.createElement('img');
    dImg.src = 'layers/stickers/page-dogear.png';
    dImg.alt = '';
    dogear.append(dImg);
    if (isLast) dogear.append(el('span', 'dogear-plus', '+'));
    dogear.onclick = turnOrAddPage;
    sheet.append(dogear);

    detail.append(sheet);

    const ret = el('button', 'detail-return-ink', '↶ 放回纸堆');
    ret.type = 'button';
    ret.onclick = closeDetail;
    detail.append(ret);

    const titleEl = sheet.querySelector('.detail-title');
    if (titleEl) autoResizeTextarea(titleEl,32);
    if (distribute(t,writingArea,notes)) {renderDetail();return;}
    autoResizeTextarea(notes,30);
    sheet.querySelectorAll('.detail-step textarea').forEach(ta=>autoResizeTextarea(ta,30));
    updateOverflowCue();
  }
  function buildStepRow(pageObj, stepObj, idx) {
    const row = el('div', 'detail-step' + (stepObj.done ? ' checked' : ''));
    const checkBtn = el('button', 'check');
    checkBtn.type = 'button';
    checkBtn.innerHTML = HAND_CHECK_SVG;
    checkBtn.setAttribute('aria-label', '勾选步骤 ' + (stepObj.text || idx + 1));
    checkBtn.setAttribute('aria-pressed', String(stepObj.done));
    checkBtn.onclick = () => {
      stepObj.done = !stepObj.done;
      row.classList.toggle('checked', stepObj.done);
      checkBtn.setAttribute('aria-pressed', String(stepObj.done));

      changed();
    };

    const ta = el('textarea');
    ta.rows = 1;
    ta.value = stepObj.text || '';
    ta.placeholder = '写下一步…';
    ta.setAttribute('aria-label', '子步骤 ' + (idx + 1));

    ta.maxLength = 200;
    ta.oninput = () => {
      stepObj.text = ta.value;
      autoResizeTextarea(ta, 30);
    };

    const delBtn = el('button', 'step-delete', '×');
    delBtn.type = 'button';
    delBtn.title = '擦除步骤';
    delBtn.setAttribute('aria-label', '删除子步骤');
    delBtn.onclick = () => {
      const i = pageObj.steps.indexOf(stepObj);
      if (i !== -1) pageObj.steps.splice(i, 1);

      changed();
      renderDetail();
    };

    row.append(checkBtn, ta, delBtn);
    return row;
  }

  return {open,refresh,leave,regions:slips.regions,active:()=>!!currentTask,
    back(){if (!slips.back()) closeDetail();}};

}
