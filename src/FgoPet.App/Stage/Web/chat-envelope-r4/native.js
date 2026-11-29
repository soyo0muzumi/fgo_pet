'use strict';
let historyGeneration = 0, stateGeneration = 0, bookSelection = 0;
const bookLoads = new Map();
const messageOf = error => ({
  STAGE_OFFLINE: '连接已断开，旧信保留为只读',
  LETTER_UNAVAILABLE: '当前连接无法寄信',
  LETTER_REVISION_CONFLICT: '信笺已变化，请重新核对',
  CAPABILITY_NOT_SUPPORTED: '当前连接未提供此操作',
  STALE_REQUEST: '请求已变化或不再有效'
})[error.message] || '操作暂未完成';
async function refreshState(options = {}) {
  const generation = ++stateGeneration;
  try {
    const data = await StageHost.call('stage.state');
    if (generation !== stateGeneration) return;
    const roleChanged = state.roleId !== data.roleId, letterChanged = state.id !== data.activeLetterId;
    if (roleChanged) {
      ++historyGeneration;
      ++bookSelection;
      state.books.clear();
      state.stickers.clear();
      state.roster = [];
      state.historyPage = 0;
      state.historyCursor = null;
      state.revision = null;
      state.historyQuery = historyQuery.value = '';
      bookLoads.clear();
      selectCarrier(null);
      if (!historyPane.hidden) renderHistory();
    }
    if (roleChanged || letterChanged) {
      state.viewing = null;
      state.runId = null;
      state.sending = false;
    }
    state.roleId = data.roleId;
    state.roleName = data.roleName;
    state.address = data.profile.identityOverlay.userNickname || '你';
    state.caps = data;
    state.id = data.activeLetterId;
    state.topic = data.topicRefId;
    state.topicTitle = data.topicTitle || '';
    document.documentElement.dataset.theme = data.preferences.theme === 'dark' ? 'dark' : 'light';
    if (!current()) {
      const book = makeBook(state.id);
      book.draft = data.draft || '';
      state.books.set(state.id, book);
      const initial = await StageHost.call('letter.history.get', { id: state.id }).catch(() => null);
      if (generation !== stateGeneration) return;
      if (initial) updateBook(book, initial);
    }
    if (data.proactiveLetter && current().lastProactive !== data.proactiveLetter) {
      current().lastProactive = data.proactiveLetter;
      current().turns.push({ id: 'cue-' + crypto.randomUUID(), role: 'assistant', text: data.proactiveLetter });
    }
    const owner = state.roleId;
    for (const sticker of data.stickers || []) {
      if (state.stickers.has(sticker.id)) continue;
      state.stickers.set(sticker.id, { label: sticker.label });
      StageHost.call('sticker.read', { id: sticker.id }).then(src => {
        if (state.roleId !== owner) return;
        state.stickers.set(sticker.id, { label: sticker.label, src });
        draw();
      }).catch(() => {});
    }
    draw(options);
    if (!historyPane.hidden) await refreshHistory();
  } catch (error) { notify(messageOf(error)); }
}
async function refreshHistory({ append = false, showErrors = true } = {}) {
  const id = ++historyGeneration;
  try {
    const data = await StageHost.call('letter.history.list', {
      query: state.historyQuery.trim(), cursor: append ? state.historyCursor : null
    });
    if (id !== historyGeneration) return false;
    state.revision = data.indexRevision;
    state.historyCursor = data.nextCursor || null;
    const items = data.items || [];
    if (append) {
      const seen = new Set(state.roster.map(item => item.letterId));
      state.roster.push(...items.filter(item => !seen.has(item.letterId)));
    } else {
      state.roster = items;
      state.historyPage = Math.min(state.historyPage,
        Math.max(0, Math.ceil(items.filter(item => item.letterId !== state.id).length / 4) - 1));
    }
    if (!historyPane.hidden) renderHistory();
    return true;
  } catch (error) {
    if (showErrors && id === historyGeneration) notify(messageOf(error));
    return false;
  }
}

let pagingHistory = false;
async function nextHistoryPage() {
  if (pagingHistory) return;
  const count = () => state.roster.filter(item => item.letterId !== state.id).length;
  if ((state.historyPage + 1) * 4 >= count() && state.historyCursor) {
    pagingHistory = true;
    try {
      if (!await refreshHistory({ append: true })) return;
    } finally { pagingHistory = false; }
  }
  state.historyPage = (state.historyPage + 1) * 4 < count() ? state.historyPage + 1 : 0;
  renderHistory();
}
function updateBook(book, data) {
  const record = data.letter || data;
  book.title = record.title || book.title;
  book.updatedAtUtc = record.updatedAtUtc;
  book.resumedFromTitle = record.resumedFromTitle;
  if (!Array.isArray(data.turns)) return;
  book.turns = data.turns.map((turn, i) => ({ ...turn, id: turn.turnId || 'turn-' + i }));
}
async function loadBook(id) {
  if (state.books.has(id)) return state.books.get(id);
  if (bookLoads.has(id)) return bookLoads.get(id);
  const owner = state.roleId;
  const request = StageHost.call('letter.history.get', { id }).then(data => {
    if (state.roleId !== owner || bookLoads.get(id) !== request) return null;
    const book = makeBook(id, state.roster.find(record => record.letterId === id)?.title);
    updateBook(book, data);
    state.books.set(id, book);
    return book;
  }).finally(() => {
    if (bookLoads.get(id) === request) bookLoads.delete(id);
  });
  bookLoads.set(id, request);
  return request;
}

async function readBook(id) {
  const selection = ++bookSelection;
  try {
    if (!await loadBook(id) || selection !== bookSelection) return false;
    state.viewing = id === state.id ? null : id;
    draw({ reset: true });
    return true;
  } catch (error) {
    if (selection === bookSelection) notify(messageOf(error));
    return false;
  }
}

let changing = false;
async function changeLetter(action, id) {
  if (changing || !id) return false;
  changing = true;
  const owner = state.roleId;
  try {
    if ((state.revision == null || action === 'letter.tear') && !await refreshHistory({ showErrors: false })) {
      if (state.roleId === owner) notify('暂时无法核对信笺版本');
      return false;
    }
    if (state.roleId !== owner || (action === 'letter.tear' && id !== state.id)) return false;
    const receipt = await StageHost.call(action, { id, expectedRevision: state.revision });
    if (state.roleId !== owner) return false;
    if (receipt?.indexRevision != null) state.revision = receipt.indexRevision;
    ++bookSelection;
    if (action === 'letter.history.delete') {
      state.books.delete(id);
      bookLoads.delete(id);
      state.roster = state.roster.filter(item => item.letterId !== id);
    }
    state.viewing = null;
    state.deleteId = null;
    await refreshState({ reset: true });
    return state.roleId === owner;
  } catch (error) {
    if (state.roleId === owner) {
      notify(messageOf(error));
      if (error.message === 'LETTER_REVISION_CONFLICT' || !historyPane.hidden) refreshHistory();
    }
    return false;
  } finally { changing = false; }
}

async function tear() {
  if (isOffline()) { notify('离线只读 · 连接后可撕开新信笺'); return; }
  if (state.viewing) { notify('请先回到当前信笺'); return; }
  if (working() || pending()) { notify('本轮信笺尚未结束'); return; }
  if (!state.caps.canEditHistory) {
    notify('当前连接未提供撕页开新信笺');
    return;
  }
  if (!await changeLetter('letter.tear', state.id)) return;
  state.historyPage = 0;
  if (!historyPane.hidden) renderHistory();
  selectCarrier(null);
  animateTopSheet('tear');
}
let sendWatchdog;
async function send() {
  if (!state.caps.canSendLetter || state.viewing || pending() || working()) return;
  const book = current(), text = book?.draft.trim();
  if (!text) return;
  const turn = { id: 'local-' + crypto.randomUUID(), role: 'user', text };
  state.sending = true;
  clearTimeout(draftTimer);
  book.turns.push(turn);
  draw({ stream: true });
  try {
    await StageHost.call('letter.send', { letterId: book.id, text });
    book.draft = '';
    state.topic = null;
    state.topicTitle = '';
    if (state.sending) {
      clearTimeout(sendWatchdog);
      sendWatchdog = setTimeout(() => { state.sending = false; draw(); }, 30000);
    }
  } catch (error) {
    state.sending = false;
    book.turns = book.turns.filter(candidate => candidate !== turn);
    notify(messageOf(error));
  }
  draw({ stream: true });
}
async function stop() {
  try { await StageHost.call('letter.stop'); }
  catch (error) { notify(messageOf(error)); }
}
async function replyToInteraction(native) {
  const request = current()?.request;
  if (!request || !pending()) return;
  try {
    await StageHost.call(native ? 'letter.approval' : 'letter.answer', {
      id: request.requestId, revision: request.revision, answers: [...request.answers.values()]
    });
    if (current()?.request === request) current().request = null;
    draw();
  } catch (error) { notify(messageOf(error)); }
}
function renderEvent(type, event) {
  const data = event.data;
  if (!data || data.roleId !== state.roleId || data.letterId !== state.id) return;
  const book = current();
  if (!book) return;
  if (type === 'turn.started') {
    clearTimeout(sendWatchdog);
    state.sending = false;
    state.runId = data.runId;
  }
  if (type === 'turn.delta') {
    const name = data.messageId || data.runId;
    let turn = book.turns.find(item => item.id === name);
    if (!turn) { turn = { id: name, role: 'assistant', text: '' }; book.turns.push(turn); }
    turn.text += data.delta || '';
  }
  if (type === 'turn.tool') {
    book.toolRows = book.toolRows.filter(row => row.toolCallId !== data.toolCallId);
    book.toolRows.push(data);
  }
  if (type === 'turn.approval' || type === 'turn.ask') {
    if (book.request?.requestId !== data.requestId || book.request.revision !== data.revision)
      book.request = { ...data, kind: type === 'turn.ask' ? 'ask' : 'approval', status: 'pending', answers: new Map() };
  }
  if (type === 'turn.completed' || type === 'turn.failed') {
    clearTimeout(sendWatchdog);
    state.runId = null;
    state.sending = false;
    book.request = null;
    if (type === 'turn.failed') notify('本轮信笺未完成');
  }
  if (!state.viewing) draw({ stream: true });
}
for (const type of ['turn.started', 'turn.delta', 'turn.tool', 'turn.ask', 'turn.approval', 'turn.completed', 'turn.failed'])
  StageHost.on(type, event => renderEvent(type, event));
StageHost.on('interaction.expired', () => { if (current()) current().request = null; draw(); });
StageHost.on('letter.open', () => refreshState());
StageHost.on('stage.changed', () => refreshState());
StageHost.ready(footprintRegions);
refreshState();
