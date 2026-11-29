'use strict';
const pages = new PaperPages();
const desk = $('#desk'), envelope = $('#envelope'), historyPane = $('#history');
const field = $('#draft'), historyQuery = $('#historyQuery');
let searchTimer, draftTimer, historyCloseTimer, historyPinned = false;
let peekTimer, peeking = null;

function label(control, name) {
  control.setAttribute('aria-label', name);
  control.title = name;
}

function draw(options = {}) {
  const book = shown();
  if (!book) return;
  pages.set(blocksFor(book), options);
  const active = current();
  if (field.value !== active.draft) field.value = active.draft;
  $('#sealedBar').hidden = !state.viewing;
  $('#composeBody').hidden = !!state.viewing;
  $('#continueLetterBtn').disabled = !state.caps.adapter?.capabilities?.letterHistory?.continue;
  const topicBar = $('#topicRefBar');
  topicBar.hidden = !!state.viewing || !state.topic;
  if (!topicBar.hidden) {
    const clear = action('×', 'clearTopic', 'paper-mark');
    label(clear, '清除话题引卡');
    topicBar.replaceChildren(el('span', '', state.topicTitle ? '引卡 · 《' + state.topicTitle + '》' : '引卡 · 话题'), clear);
  } else {
    topicBar.replaceChildren();
  }
  const banner = $('#tierBanner');
  banner.hidden = !!state.viewing || state.caps.canSendLetter;
  banner.textContent = isOffline() ? '离线只读镜像 · 草稿保留在本机' : '当前连接未开启信笺流';
  const sendButton = $('#send');
  const writing = working();
  sendButton.textContent = writing ? '■' : '✧';
  label(sendButton, writing ? '停笔' : '寄出');
  sendButton.classList.toggle('writing', writing);
  sendButton.disabled = !state.caps.canSendLetter || (writing ? !state.runId : !field.value.trim() || pending());
}

function previewSentences(turns, fallback = '') {
  const excerpts = turns?.map(turn => turn.text || turn.transcript || '').filter(Boolean) || [];
  const text = (excerpts.length ? excerpts.join('\n') : fallback).slice(0, 1200);
  return (text.match(/[^。！？!?.\n]+[。！？!?.]*/gu) || [])
    .map(part => part.trim()).filter(Boolean).slice(0, 3)
    .map(part => Array.from(part).slice(0, 72).join(''));
}

function renderHistory() {
  clearTimeout(peekTimer);
  const selected = peeking?.dataset.letter;
  peeking = null;
  const host = $('#threads');
  const records = state.roster.filter(record => record.letterId !== state.id);
  const start = state.historyPage * 4;
  const visible = records.slice(start, start + 4);
  host.replaceChildren();
  if (!visible.length) host.append(el('p', 'history-empty', '没有找到相关信笺'));

  for (const [index, record] of visible.entries()) {
    const row = el('article', 'thread');
    row.dataset.letter = record.letterId;
    row.style.setProperty('--step', visible.length - 1 - index);
    const leaf = el('div', 'history-leaf');
    const link = action('', 'openBook', 'book-select', record.letterId);
    const date = new Date(record.updatedAtUtc || NaN);
    const dateLabel = Number.isFinite(+date)
      ? date.toLocaleDateString('zh-CN', { month: 'numeric', day: 'numeric' }) : '';
    const preview = el('span', 'thread-preview');
    const excerpts = previewSentences(state.books.get(record.letterId)?.turns, record.preview);
    preview.textContent = excerpts.join('\n') || '暂无正文';
    link.append(el('small', 'thread-date', dateLabel), el('strong', 'thread-title', record.title), preview);
    link.setAttribute('aria-label', record.title);
    if (state.viewing === record.letterId) link.setAttribute('aria-current', 'true');
    leaf.append(link);
    if (state.caps.adapter?.capabilities?.letterHistory?.search) {
      const tools = el('div', 'thread-tools');
      tools.hidden = true;
      if (state.deleteId === record.letterId) {
        const confirm = action('✓', 'deleteYes', 'paper-mark danger', record.letterId);
        const cancel = action('↶', 'deleteNo', 'paper-mark');
        label(confirm, '确认删除这封信');
        label(cancel, '保留这封信');
        tools.append(confirm, cancel);
      } else {
        const remove = action('×', 'delete', 'paper-mark danger', record.letterId);
        label(remove, '删除这封信');
        tools.append(remove);
      }
      leaf.append(tools);
    }
    row.append(leaf);
    row.addEventListener('pointerenter', () => peekHistory(row, record, preview));
    row.addEventListener('focusin', () => peekHistory(row, record, preview));
    row.addEventListener('pointerleave', () => {
      if (!row.contains(document.activeElement) && state.deleteId !== record.letterId) {
        closePeek(row);
        if (peeking === row) peeking = null;
      }
    });
    row.addEventListener('focusout', event => {
      if (!row.contains(event.relatedTarget) && !row.matches(':hover') && state.deleteId !== record.letterId) {
        closePeek(row);
        if (peeking === row) peeking = null;
      }
    });
    host.append(row);
    if (selected === record.letterId) peekHistory(row, record, preview);
  }
  const load = $('#load');
  load.hidden = records.length <= 4 && !state.historyCursor && !state.historyPage;
  const hasMore = start + 4 < records.length || state.historyCursor;
  load.textContent = hasMore ? '⌄' : '⌃';
  label(load, hasMore ? '翻出下一叠信笺' : '回到叠顶');
}

function closePeek(row) {
  if (!row) return;
  row.classList.remove('is-peeking');
  const tools = $('.thread-tools', row);
  if (tools) tools.hidden = true;
  trackRegions(240);
}

function peekHistory(row, record, preview) {
  if (peeking === row) return;
  closePeek(peeking);
  peeking = row;
  row.classList.add('is-peeking');
  const tools = $('.thread-tools', row);
  if (tools) tools.hidden = false;
  trackRegions(240);
  clearTimeout(peekTimer);
  peekTimer = setTimeout(async () => {
    const book = await loadBook(record.letterId).catch(() => null);
    if (book && peeking === row && row.isConnected) {
      preview.textContent = previewSentences(book.turns, record.preview).join('\n') || '暂无正文';
    }
  }, 135);
}

function setHistory(open, { pin = false } = {}) {
  if (open) {
    if (envelope.dataset.state === 'folded' || envelope.dataset.motion) return;
    clearTimeout(historyCloseTimer);
    historyPinned ||= pin;
    if (historyPane.hidden) {
      historyPane.hidden = false;
      historyPane.dataset.entering = '';
      renderHistory();
      refreshHistory();
      trackRegions(270);
    }
  } else {
    if (!historyPane.hidden) ++bookSelection;
    historyPane.hidden = true;
    delete historyPane.dataset.entering;
    historyPinned = false;
    state.deleteId = null;
    closePeek(peeking);
    peeking = null;
    clearTimeout(peekTimer);
    setHistorySearch(false);
  }
  $('#latch').setAttribute('aria-expanded', String(open));
}

function setHistorySearch(open) {
  historyQuery.hidden = !open;
  $('#searchTab').setAttribute('aria-expanded', String(open));
  if (open) {
    historyPinned = true;
    historyQuery.focus();
  }
}

function historyPart(node) {
  return node instanceof Element && !!node.closest('#historyTrigger,#history,#latch');
}
document.addEventListener('pointerover', event => {
  if (event.pointerType === 'mouse' && event.target.closest('#historyTrigger')) setHistory(true);
  if (historyPart(event.target)) clearTimeout(historyCloseTimer);
});
document.addEventListener('pointerout', event => {
  if (historyPart(event.target) && !historyPart(event.relatedTarget) && !historyPinned) {
    clearTimeout(historyCloseTimer);
    historyCloseTimer = setTimeout(() => setHistory(false), 300);
  }
});

document.addEventListener('click', async event => {
  const button = event.target.closest('[data-act]');
  if (!button || button.disabled) return;
  const key = button.dataset.value;
  switch (button.dataset.act) {
    case 'search': setHistorySearch(historyQuery.hidden); break;
    case 'send': if (working()) await stop(); else await send(); break;
    case 'openBook':
      if (await readBook(key)) {
        setHistory(false);
        await showProp('open');
        animateTopSheet('history');
        $('#folio').focus({ preventScroll: true });
      }
      break;
    case 'backToActive': state.viewing = null; draw({ reset: true }); field.focus(); break;
    case 'continueLetter': await changeLetter('letter.history.continue', state.viewing); break;
    case 'clearTopic':
      state.topic = null;
      state.topicTitle = '';
      draw();
      await StageHost.call('letter.topic.clear').catch(() => {});
      break;
    case 'load': await nextHistoryPage(); break;
    case 'delete':
    case 'deleteNo':
      state.deleteId = button.dataset.act === 'delete' ? key : null;
      renderHistory();
      $('.thread.is-peeking .thread-tools button')?.focus();
      break;
    case 'deleteYes': await changeLetter('letter.history.delete', key); break;
    case 'review': await replyToInteraction(true); break;
    case 'submitAsk': await replyToInteraction(false); break;
    case 'notes':
      if (shown().openNotes.has(key)) shown().openNotes.delete(key); else shown().openNotes.add(key);
      draw({ anchor: key + '-end' });
      break;
    case 'copy': {
      const text = shown().turns.find(turn => turn.id === key)?.text;
      if (text) navigator.clipboard?.writeText(text).then(() => notify('已复制'), () => notify('可划选正文复制'));
      break;
    }
  }
});

historyQuery.addEventListener('input', () => {
  state.historyQuery = historyQuery.value;
  state.historyPage = 0;
  clearTimeout(searchTimer);
  searchTimer = setTimeout(refreshHistory, 190);
});
field.oninput = () => {
  const book = current();
  if (!book) return;
  book.draft = field.value;
  clearTimeout(draftTimer);
  draftTimer = setTimeout(() => StageHost.call('letter.draft', { letterId: book.id, text: book.draft }).catch(() => {}), 180);
  draw();
};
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
  if (event.isComposing || event.key !== 'Escape') return;
  if (!historyQuery.hidden) { setHistorySearch(false); $('#searchTab').focus(); }
  else if (!historyPane.hidden) { setHistory(false); $('#latch').focus(); }
  else if (!$('#carrierPreview').hidden) selectCarrier(null);
  else if (document.activeElement !== field && envelope.dataset.state !== 'folded') showProp('folded');
});
$('#page').onpointerover = event => {
  const turn = event.target.closest('[data-turn]')?.dataset.turn;
  for (const node of $$('.turn-end', $('#page'))) node.classList.toggle('show-tools', node.dataset.turn === turn);
};
$('#page').onpointerleave = () => $$('.show-tools', $('#page')).forEach(node => node.classList.remove('show-tools'));
document.fonts.ready.then(() => pages.layout());
