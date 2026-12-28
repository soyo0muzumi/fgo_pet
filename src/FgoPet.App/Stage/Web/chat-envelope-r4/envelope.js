'use strict';
const desk = $('#desk'), envelope = $('#envelope'), pageEl = $('#page');
const field = $('#draft');
let draftTimer, approvalCountdownTimer = 0;

function label(control, name) {
  control.setAttribute('aria-label', name);
  control.title = name;
}

function updateScrollBookmark() {
  const dist = pageEl.scrollHeight - pageEl.scrollTop - pageEl.clientHeight;
  $('#bookmarkEndBtn')?.classList.toggle('is-visible', dist > Math.max(120, pageEl.clientHeight * 0.45));
}

function scrollToBottom(instant = false) {
  pageEl.scrollTo({ top: pageEl.scrollHeight, behavior: instant || StageHost.motion?.matches ? 'auto' : 'smooth' });
  updateScrollBookmark();
}

function syncApprovalTimer() {
  clearInterval(approvalCountdownTimer);
  approvalCountdownTimer = 0;
  const req = current()?.request;
  if (!pending() || req?.kind !== 'approval') return;
  const update = () => {
    const timerNode = $('#slipTimerText');
    if (!timerNode || !pending() || current()?.request !== req) {
      clearInterval(approvalCountdownTimer);
      approvalCountdownTimer = 0;
      return;
    }
    const sec = Math.max(0, Math.ceil((Date.parse(req.expiresAtUtc || '') - Date.now()) / 1000));
    timerNode.textContent = `剩余 ${sec}s（超时拒绝）`;
  };
  update();
  approvalCountdownTimer = setInterval(update, 1000);
}

function autoSizeDraft() {
  field.style.height = '30px';
  const h = Math.max(30, Math.ceil(field.scrollHeight / 30) * 30);
  field.style.height = h + 'px';
}

function draw(options = {}) {
  const book = shown();
  selectPreviewSession(book);
  if (!book) return;

  $('#letterTitle').textContent = book.title || '私人信笺';
  const badge = $('#resumedBadge');
  if (book.resumedFromTitle) {
    badge.textContent = '承接：《' + book.resumedFromTitle + '》';
    badge.hidden = false;
  } else {
    badge.textContent = '';
    badge.hidden = true;
  }
  const stamp = new Date(book.updatedAtUtc || Date.now());
  $('#letterDate').textContent = (Number.isFinite(+stamp)
    ? stamp.toLocaleDateString('zh-CN', { year: 'numeric', month: '2-digit', day: '2-digit' }).replace(/\//g, '.')
    : '') + (isOffline() ? ' · 离线' : '');

  const nearBottom = pageEl.scrollHeight - pageEl.scrollTop - pageEl.clientHeight < 64;
  const viewed = $('#zoomModalBody').dataset.attachment;
  if (viewed && (viewed !== book.id || !state.caps.adapter?.capabilities?.managedAttachments)) closeZoom();
  $('#letterBody').replaceChildren(...buildLetterNodes(book, options));

  const active = current();
  if (field.value !== active.draft) field.value = active.draft;
  autoSizeDraft();
  const isViewing = !!state.viewing;
  $('#sealedBar').hidden = !isViewing;
  $('#sealedBarText').textContent = '此信已封存 · 只读';
  $('#composeBody').hidden = isViewing;
  $('#newCorner').hidden = isViewing;
  $('#continueLetterBtn').disabled = !state.caps.adapter?.capabilities?.letterHistory?.continue;
  const topicBar = $('#topicRefBar');
  topicBar.hidden = isViewing || !state.topic;
  if (!topicBar.hidden) {
    const clear = action('×', 'clearTopic', 'paper-mark');
    label(clear, '清除话题引卡');
    topicBar.replaceChildren(el('span', '', state.topicTitle ? '引卡 · 《' + state.topicTitle + '》' : '引卡 · 话题'), clear);
  } else {
    topicBar.replaceChildren();
  }
  const banner = $('#tierBanner');
  banner.hidden = isViewing || state.caps.canSendLetter;
  const offline = state.caps.personalDesktopEnabled
    ? '尚未连接到 Hermes，请检查网关。草稿会保留在本机。'
    : '草稿会留在本机，连接后可寄信。';
  banner.replaceChildren(
    document.createTextNode(isOffline() ? offline : '当前服务暂时无法寄信。'),
    action('去书房连接 ↗', 'connect', 'btn-outline')
  );
  const sendButton = $('#send');
  const writing = working();
  field.readOnly = writing && !!active.fileDelivery;
  sendButton.textContent = writing ? '■' : '印';
  label(sendButton, writing ? '停笔' : '落款发送');
  sendButton.classList.toggle('writing', writing);
  updateComposerState();

  renderImageTray();
  renderAttachmentProgress(active);
  if (options.reset) pageEl.scrollTop = 0;
  else if (options.stream || nearBottom) pageEl.scrollTop = pageEl.scrollHeight;
  updateScrollBookmark();
  renderPager(book);
  syncApprovalTimer();
  StageHost.refreshRegions?.();
}

function updateComposerState() {
  const active = current();
  const sendButton = $('#send');
  if (!active || !sendButton) return;
  const writing = working();
  sendButton.disabled = !state.caps.canSendLetter || (writing ? !state.runId : (!field.value.trim() && !(state.caps.adapter?.capabilities?.orderedAttachments &&
    (selectedImage || selectedContexts.some(x => x.kind === 'file')))) || pending() || changingImage);
}

function letterStack() {
  const stack = [];
  const seen = new Set();
  const activeBook = current();
  if (state.id) {
    seen.add(state.id);
    stack.push({
      letterId: state.id,
      title: activeBook?.title || '当前信笺',
      updatedAtUtc: activeBook?.updatedAtUtc || new Date().toISOString(),
      isActive: true
    });
  }
  for (const record of state.roster) {
    if (!record?.letterId || seen.has(record.letterId)) continue;
    seen.add(record.letterId);
    stack.push({ ...record, isActive: false });
  }
  return stack;
}

function renderPager(book) {
  const stack = letterStack();
  const shownId = state.viewing || state.id;
  const idx = Math.max(0, stack.findIndex(item => item.letterId === shownId));
  const total = Math.max(1, stack.length);
  const stamp = new Date(book?.updatedAtUtc || Date.now());
  const md = Number.isFinite(+stamp)
    ? `${String(stamp.getMonth() + 1).padStart(2, '0')}/${String(stamp.getDate()).padStart(2, '0')}`
    : '';
  const tag = state.viewing ? '封存' : '当前';
  $('#letterPagerPos').textContent = total === 1 && !state.historyCursor
    ? `${md ? md + ' · ' : ''}${tag} · 仅此一封`
    : `${md ? md + ' · ' : ''}${tag} · 第 ${idx + 1} / ${total}${state.historyCursor ? '+' : ''} 封`;
  $('#prevLetterBtn').disabled = idx >= stack.length - 1 && !state.historyCursor;
  $('#nextLetterBtn').disabled = idx <= 0;
  $('#paperUnder').hidden = stack.length <= 1;
  $('#paperUnder2').hidden = stack.length <= 2;
}

let steppingLetter = false;
async function stepLetter(delta) {
  if (steppingLetter) return;
  steppingLetter = true;
  try {
    let stack = letterStack();
    const shownId = state.viewing || state.id;
    const idx = Math.max(0, stack.findIndex(item => item.letterId === shownId));
    let nextIdx = idx + delta;
    if (nextIdx >= stack.length && delta > 0 && state.historyCursor) {
      await refreshHistory({ append: true, showErrors: false });
      stack = letterStack();
      nextIdx = idx + delta;
    }
    const target = stack[nextIdx];
    if (!target) return;
    await animateLetterTurn(delta > 0 ? 'prev' : 'next', () => readBook(target.letterId));
  } finally {
    steppingLetter = false;
  }
}

function openZoom(att) {
  if (!att) return;
  const body = $('#zoomModalBody');
  const cap = el('div', '', '随信附物');
  cap.style.cssText = 'font-size:12px;color:var(--pencil);margin-bottom:6px;';
  const title = el('h3', '', att.title || '随信附物');
  title.style.cssText = 'margin:0 0 10px;font-size:17px;';
  const detail = el('p', '', att.detail || '');
  detail.style.cssText = 'margin:0;line-height:26px;font-size:14px;white-space:pre-wrap;overflow-wrap:anywhere;';
  const footer = el('div');
  footer.style.cssText = 'margin-top:16px;text-align:right;';
  const closeBtn = el('button', 'slip-btn', '放回插袋 (Esc)');
  closeBtn.type = 'button';
  closeBtn.id = 'zoomCloseBtn';
  closeBtn.addEventListener('click', closeZoom);
  footer.append(closeBtn);
  body.replaceChildren(cap, title, detail, footer);
  $('#zoomOverlay').classList.add('is-open');
  closeBtn.focus();
  StageHost.refreshRegions?.();
}

function closeZoom() {
  $('#zoomOverlay').classList.remove('is-open');
  delete $('#zoomModalBody').dataset.attachment;
  $('#zoomModalBody').replaceChildren();
  StageHost.refreshRegions?.();
}

document.addEventListener('click', async event => {
  const button = event.target.closest('[data-act]');
  if (!button || button.disabled) return;
  const key = button.dataset.value;
  switch (button.dataset.act) {
    case 'scrollEnd': scrollToBottom(); break;
    case 'connect': await StageHost.call('drawer.open', { kind: 'settings' }).catch(() => notify('暂时无法打开连接设置')); break;
    case 'send': if (working()) await stop(); else await send(); break;
    case 'prevLetter': await stepLetter(1); break;
    case 'nextLetter': await stepLetter(-1); break;
    case 'backToActive':
      await animateLetterTurn('next', () => { state.viewing = null; draw({ reset: true }); });
      field.focus();
      break;
    case 'shareLetter':
      try {
        const result = await StageHost.call('share.page', { entries: shown()?.turns?.length || 0 }, null);
        if (result?.saved) notify('已保存匿名分享图');
      } catch { notify('分享图未能保存'); }
      break;
    case 'continueLetter': await changeLetter('letter.history.continue', state.viewing); break;
    case 'clearTopic':
      state.topic = null;
      state.topicTitle = '';
      draw();
      await StageHost.call('letter.topic.clear').catch(() => {});
      break;
    case 'review': await replyToInteraction(true); break;
    case 'approveSlip': await replyToInteraction(true, 'allow_once'); break;
    case 'denyApproval': await replyToInteraction(true, 'deny'); break;
    case 'submitAsk': await replyToInteraction(false); break;
    case 'notes':
      if (shown().openNotes.has(key)) shown().openNotes.delete(key); else shown().openNotes.add(key);
      draw();
      break;
    case 'copy': {
      const text = shown().turns.find(turn => turn.id === key)?.text;
      if (text) await copyReply(text);
      break;
    }
  }
});

async function copyReply(text) {
  try {
    await navigator.clipboard.writeText(text);
    notify('已复制');
  } catch { notify('可划选正文复制'); }
}

$('#zoomOverlay').addEventListener('click', event => {
  if (event.target === $('#zoomOverlay')) closeZoom();
});

field.oninput = () => {
  const book = current();
  if (!book) return;
  const before = book.draft, after = field.value;
  let start = 0, tail = 0;
  while (start < Math.min(before.length, after.length) && before[start] === after[start]) start++;
  while (tail < Math.min(before.length, after.length) - start && before.at(-1-tail) === after.at(-1-tail)) tail++;
  for (const [id, point] of book.attachmentPoints) {
    let next = point;
    if (point > start) next = point >= before.length - tail ? point + after.length - before.length : start;
    if (/[\uDC00-\uDFFF]/.test(after[next] || '')) next--;
    book.attachmentPoints.set(id, next);
  }
  book.draft = field.value;
  autoSizeDraft();
  updateComposerState();
  clearTimeout(draftTimer);
  draftTimer = setTimeout(() => StageHost.call('letter.draft', { letterId: book.id, text: book.draft }).catch(() => {}), 180);
};
pageEl.addEventListener('click', event => {
  if (state.viewing || window.getSelection()?.toString()) return;
  if (!event.target.closest('button,a,input,textarea,select,.turn-body')) field.focus();
});
field.onkeydown = event => {
  if (event.key === 'Enter' && !event.shiftKey && !event.isComposing && event.keyCode !== 229) {
    event.preventDefault();
    if (!working()) send();
  }
};
document.addEventListener('input', event => {
  const input = event.target, questionId = input.dataset.question, req = current()?.request;
  if (!questionId || req?.kind !== 'ask') return;
  const value = req.answers.get(questionId) || { questionId, selectedOptionIndices: [], text: null };
  if (input.type === 'text') value.text = input.value || null;
  else if (input.type === 'radio') value.selectedOptionIndices = [Number(input.value)];
  else {
    const next = new Set(value.selectedOptionIndices), number = Number(input.value);
    if (input.checked) next.add(number); else next.delete(number);
    value.selectedOptionIndices = [...next];
  }
  req.answers.set(questionId, value);
});
document.addEventListener('keydown', event => {
  if (event.isComposing || event.keyCode === 229) return;
  if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'n' && envelope.dataset.state === 'open') {
    event.preventDefault();
    tear();
    return;
  }
  if (event.key === 'Escape') {
    if ($('#zoomOverlay').classList.contains('is-open')) { closeZoom(); return; }
    if (document.activeElement === field) { field.blur(); return; }
    if (envelope.dataset.state !== 'folded') showProp('folded');
    return;
  }
  if (envelope.dataset.state === 'open' && !$('#zoomOverlay').classList.contains('is-open')) {
    const inEditable = event.target.closest('input, textarea, select');
    if ((event.altKey || !inEditable) && event.key === 'ArrowLeft') {
      event.preventDefault();
      void stepLetter(1);
    } else if ((event.altKey || !inEditable) && event.key === 'ArrowRight') {
      event.preventDefault();
      void stepLetter(-1);
    }
  }
});
pageEl.addEventListener('scroll', updateScrollBookmark);
pageEl.onpointerover = event => {
  const turn = event.target.closest('[data-turn-wrap]')?.dataset.turnWrap || event.target.closest('[data-turn]')?.dataset.turn;
  for (const node of $$('.turn-end', pageEl)) node.classList.toggle('show-tools', node.dataset.turn === turn);
};
pageEl.onpointerleave = () => $$('.show-tools', pageEl).forEach(node => node.classList.remove('show-tools'));
