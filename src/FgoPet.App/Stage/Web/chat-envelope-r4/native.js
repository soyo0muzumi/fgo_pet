'use strict';
let historyGeneration = 0, stateGeneration = 0, bookSelection = 0;
const bookLoads = new Map();
let selectedImage = null, changingImage = false;
let selectedContexts = [], attachmentRefresh = 0;
const messageOf = error => ({
  STAGE_OFFLINE: '连接已断开，旧信保留为只读',
  LETTER_UNAVAILABLE: '当前连接无法寄信',
  LETTER_REVISION_CONFLICT: '信笺已变化，请重新核对',
  CAPABILITY_NOT_SUPPORTED: '当前连接未提供此操作',
  STALE_REQUEST: '请求已变化或不再有效',
  LETTER_IMAGE_UNAVAILABLE: '当前连接无法添加图片',
  LETTER_IMAGE_INVALID: '请选择可读取的 PNG 或 JPEG 图片（发送上限 4 MiB）',
  LETTER_IMAGE_STALE: '图片已失效，请重新选择',
  LETTER_ATTACHMENT_LIMIT: '当前连接不能再添加文件，请先撤下一份',
  LETTER_ATTACHMENT_STAGING_FAILED: '附件暂时无法寄出，仍保留在草稿中',
  LETTER_WINDOW_NO_TEXT: '选定窗口没有可读取的文字',
  LETTER_DOCUMENT_NO_TEXT: '文档没有可提取文字，扫描页暂不支持',
  LETTER_DOCUMENT_INVALID: '暂时无法读取这份文档，请检查格式和大小'
})[error.message] || '操作暂未完成';

function renderImageTray() {
  const tray = $('#imageTray'), preview = $('#letterImagePreview'), thumb = $('#letterImageThumb');
  tray.hidden = envelope.dataset.state !== 'open' || !state.caps.canAttachLetterImage || !!state.viewing;
  const image = selectedImage;
  preview.hidden = !image;
  if (image && thumb.getAttribute('src') !== image.preview) {
    thumb.src = image.preview;
    $('#letterImageSize').textContent = image.width + ' × ' + image.height;
  } else if (!image && thumb.hasAttribute('src')) {
    thumb.removeAttribute('src');
    $('#letterImageSize').textContent = '';
  }
  $('#chooseLetterImage').textContent = image ? '更换照片' : '照片';
  $('#chooseLetterImage').disabled = changingImage || working() || pending();
  $('#removeLetterImage').disabled = changingImage || working();
  for (const [kind, suffix] of [['window', 'Window'], ['file', 'File']]) {
    const context = selectedContexts.find(item => item.kind === kind);
    const box = $('#letter' + suffix + 'Preview');
    box.hidden = !context;
    const title = context ? context.title + (context.truncated ? ' · 摘录' : '') : '';
    if ($('strong', box).textContent !== title) $('strong', box).textContent = title;
    const excerpt = $('.context-excerpt', box);
    excerpt.hidden = !context?.text;
    if (excerpt.textContent !== (context?.text || '')) excerpt.textContent = context?.text || '';
    $('#chooseLetter' + suffix).disabled = changingImage || working() || pending();
    $('#removeLetter' + suffix).disabled = changingImage || working();
  }
  const extra = $('#additionalLetterFiles');
  extra.replaceChildren();
  for (const item of selectedContexts.filter(x => x.kind === 'file').slice(1)) {
    const remove = el('button', 'carrier-remove', '撕下');
    remove.type = 'button';
    remove.disabled = changingImage || working();
    remove.onclick = () => changeContext('file', true, item.id);
    const row = el('div', 'pinned-head');
    row.append(el('strong', '', item.title), remove);
    extra.append(row);
  }
  const cover = $('#documentTypePreview'), stamp = $('#documentTypeStamp');
  const type = selectedContexts.find(item => item.kind === 'file')?.fileType;
  const code = { pdf: 'PDF', docx: 'DOCX', md: 'MD', txt: 'TXT', csv: 'CSV' }[type];
  cover.hidden = !code;
  if (stamp.textContent !== (code || '')) stamp.textContent = code || '';
  if (code) cover.setAttribute('aria-label', code + ' 类型预览');
  else cover.removeAttribute('aria-label');
}

function attachmentPositions() {
  const book = current();
  if (!book) return [];
  const points = book.attachmentPoints;
  const ids = new Set([...selectedContexts, selectedImage].filter(Boolean).map(x => x.id));
  for (const id of ids) if (!points.has(id)) points.set(id, Math.min(field.selectionStart, book.draft.length));
  return [...points].filter(([id]) => ids.has(id)).map(([id, offset]) => ({ id, offset }));
}
function applyAttachments(data) {
  selectedImage = data?.image || null;
  selectedContexts = data?.contexts || [];
  attachmentPositions();
}

async function refreshAttachments() {
  if (!state.caps.canAttachLetterImage) return;
  const letterId = state.id, roleId = state.roleId, revision = ++attachmentRefresh;
  try {
    const data = await StageHost.call('letter.attachment.state', { letterId });
    if (revision !== attachmentRefresh || roleId !== state.roleId || letterId !== state.id || !state.caps.canAttachLetterImage) return;
    applyAttachments(data);
    draw();
  } catch { /* A renegotiated letter is refreshed by stage.state. */ }
}

async function changeContext(kind, remove = false, contextId = selectedContexts.find(x => x.kind === kind)?.id) {
  if (changingImage || working() || state.viewing || !state.caps.canAttachLetterImage || (!remove && pending())) return;
  const roleId = state.roleId, letterId = state.id;
  ++attachmentRefresh;
  changingImage = true;
  draw();
  try {
    const data = await StageHost.call(remove ? 'letter.context.remove' : 'letter.context.choose', { letterId, kind, contextId },
      remove ? undefined : null);
    if (roleId === state.roleId && letterId === state.id && state.caps.canAttachLetterImage) {
      ++attachmentRefresh;
      applyAttachments(data);
    }
  } catch (error) { notify(messageOf(error)); }
  finally { changingImage = false; draw(); }
}
$('#chooseLetterWindow').onclick = () => changeContext('window');
$('#removeLetterWindow').onclick = () => changeContext('window', true);
$('#chooseLetterFile').onclick = () => changeContext('file');
$('#removeLetterFile').onclick = () => changeContext('file', true);

async function changeImage(remove = false) {
  if (changingImage || working() || state.viewing || !state.caps.canAttachLetterImage || (!remove && pending())) return;
  const roleId = state.roleId, letterId = state.id;
  ++attachmentRefresh;
  changingImage = true;
  draw();
  try {
    const image = remove
      ? await StageHost.call('letter.image.remove', { letterId })
      : await StageHost.call('letter.image.choose', { letterId }, null);
    if (roleId === state.roleId && letterId === state.id && state.caps.canAttachLetterImage) {
      ++attachmentRefresh;
      if (remove) selectedImage = null;
      else if (image?.id && image.preview?.startsWith('data:image/png;base64,')) selectedImage = image;
      attachmentPositions();
    }
  } catch (error) { notify(messageOf(error)); }
  finally { changingImage = false; draw(); }
}
$('#chooseLetterImage').onclick = () => changeImage();
$('#removeLetterImage').onclick = () => changeImage(true);

async function checkAutoSeal() {
  if (isOffline() || working() || pending() || state.viewing) return;
  try {
    const result = await StageHost.call('letter.auto_seal', {});
    if (result?.autoSealed) await refreshState({ reset: true });
  } catch { /* Offline or busy adapter skips auto-seal safely. */ }
}

async function refreshState(options = {}) {
  const generation = ++stateGeneration;
  try {
    const data = await StageHost.call('stage.state');
    if (generation !== stateGeneration) return;
    const roleChanged = state.roleId !== data.roleId || state.caps.adapter?.harnessKind !== data.adapter?.harnessKind;
    const letterChanged = state.id !== data.activeLetterId;
    if (roleChanged) {
      ++historyGeneration;
      ++bookSelection;
      state.books.clear();
      state.stickers.clear();
      state.roster = [];
      state.historyCursor = null;
      state.revision = null;
      bookLoads.clear();
    }
    if (roleChanged || letterChanged) {
      clearReplyWait();
      ++attachmentRefresh;
      applyAttachments(null);
      state.viewing = null;
      state.runId = data.activeRunId || null;
      state.sending = false;
    }
    state.roleId = data.roleId;
    state.roleName = data.roleName;
    state.address = data.profile.identityOverlay.userNickname || '你';
    state.caps = data;
    if (!data.canAttachLetterImage) { ++attachmentRefresh; applyAttachments(null); }
    if (!data.adapter) {
      clearReplyWait();
      clearTimeout(sendWatchdog);
      state.sending = false;
      state.runId = null;
      const delivery = current()?.fileDelivery;
      if (delivery && ['sending', 'waiting', 'processing'].includes(delivery.phase)) {
        delivery.phase = 'offline';
      }
    }
    state.id = data.activeLetterId;
    state.topic = data.topicRefId;
    state.topicTitle = data.topicTitle || '';
    document.documentElement.dataset.theme = (data.preferences.theme === 'dark' || (data.preferences.theme === 'system' && matchMedia('(prefers-color-scheme: dark)').matches)) ? 'dark' : 'light';
    StageHost.applyTheme(data.preferences?.theme || 'system');
    if (Array.isArray(data.preferences?.seenTips)) StageTips?.syncSeen?.(data.preferences.seenTips);
    if (!current()) {
      const book = makeBook(state.id);
      book.draft = data.draft || '';
      state.books.set(state.id, book);
      const initial = await StageHost.call('letter.history.get', { id: state.id }).catch(() => null);
      if (generation !== stateGeneration) return;
      if (initial) updateBook(book, initial);
    }
    if ((roleChanged || letterChanged) && state.runId) watchReply(current());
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
    if (data.canAttachLetterImage) void refreshAttachments();
    if (envelope.dataset.state === 'open') await refreshHistory({ showErrors: false });
  } catch (error) { notify(messageOf(error)); }
}

async function refreshHistory({ append = false, showErrors = true } = {}) {
  const id = ++historyGeneration;
  try {
    const data = await StageHost.call('letter.history.list', {
      query: '', cursor: append ? state.historyCursor : null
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
    }
    if (envelope.dataset.state === 'open') {
      renderPager(shown());
    }
    StageHost.refreshRegions?.();
    return true;
  } catch (error) {
    if (showErrors && id === historyGeneration) notify(messageOf(error));
    return false;
  }
}

function updateBook(book, data) {
  const record = data.letter || data;
  book.title = record.title || book.title;
  book.updatedAtUtc = record.updatedAtUtc || book.updatedAtUtc;
  book.resumedFromTitle = record.resumedFromTitle;
  book.recap = record.recap || book.recap || '';
  if (record.status) book.status = record.status;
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
      if (error.message === 'LETTER_REVISION_CONFLICT') refreshHistory();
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
  void StageTips?.complete?.('letter.tear');
  StageHost.propSound('tear');
  animateTopSheet('tear');
}

// A started turn confirms that the adapter is working, not that a model is reachable.
// Keep these notices outside both the letter and its archived tool receipts.
let replyWait;
function clearReplyWait() {
  if (replyWait) clearTimeout(replyWait.timer);
  replyWait = null;
}
function watchReply(book, missingAtStart = false) {
  clearReplyWait();
  if (state.caps.adapter?.harnessKind !== 'hermes' || !state.runId || pending(book)) return;
  const turn = book.turns.find(item => item.runId === state.runId);
  if (turn?.text?.trim() || turn?.toolReceipts?.some(item => item.status === 'running')) return;
  const wait = replyWait = { book, runId: state.runId, label: '' };
  const prefix = book.fileDelivery?.runId === state.runId ? '附件处理中。' : '';
  if (missingAtStart) {
    wait.label = prefix + '寄信时本机模型服务尚未就绪。可启动服务后等候，或点 ■ 停笔。';
    return;
  }
  function show(longWait) {
    if (replyWait !== wait || current() !== book || state.runId !== wait.runId || pending(book)) return;
    wait.label = prefix + (longWait ? '还在等回复。可检查模型服务，或点 ■ 停笔。' : '正在等模型回复，可随时点 ■ 停笔。');
    if (!state.viewing) {
      const atEnd = pageEl.scrollHeight - pageEl.scrollTop - pageEl.clientHeight < 2;
      renderAttachmentProgress(book);
      if (atEnd) pageEl.scrollTop = pageEl.scrollHeight;
      updateScrollBookmark();
      StageHost.refreshRegions?.();
    }
    if (!longWait) wait.timer = setTimeout(() => show(true), 18000);
  }
  wait.timer = setTimeout(() => show(false), 12000);
}

function attachmentProgressLabel(delivery) {
  return ({
    sending: '正在把附件交给 Hermes…',
    processing: 'Hermes 正在处理附件，回信后会显示在这里。',
    waiting: '还没收到 Hermes 的处理确认，请稍候。',
    retry: 'Hermes 没有完成这封信。原附件和文字已放回草稿，可重新寄出。',
    failed: '这封信未完成。确认附件后再寄一次。',
    offline: '连接中断，尚无法确认这封信是否完成。请重连后先查看回信。',
    stopped: '已停止处理附件。',
    done: 'Hermes 已回信，请查看处理结果。'
  })[delivery?.phase] || '';
}
function renderAttachmentProgress(book) {
  const status = $('#fileDeliveryStatus');
  if (book.followup && !state.viewing) {
    const cancel = el('button', 'carrier-remove', '取消追问');
    cancel.onclick = () => { book.followup = null; renderAttachmentProgress(book); };
    status.hidden = false;
    status.replaceChildren(document.createTextNode('追问 · ' + book.followup.title), cancel);
    return;
  }
  const waiting = replyWait?.book === book && replyWait.runId === state.runId && !pending(book);
  const label = (waiting && replyWait.label) || attachmentProgressLabel(book.fileDelivery) ||
    (selectedImage || selectedContexts.some(x => x.kind === 'file') ? '已收下附件，寄信后交给 Hermes。' : '');
  status.hidden = !label || !!state.viewing;
  if (status.textContent !== label) status.textContent = label;
}
let sendWatchdog;
async function send() {
  if (!state.caps.canSendLetter || state.viewing || pending() || working() || changingImage) return;
  const book = current(), ordered = state.caps.adapter?.capabilities?.orderedAttachments;
  const positions = attachmentPositions();
  if (book.followup && positions.length) { notify('请先撤下新附件或取消追问'); return; }
  const text = ordered && positions.length ? book.draft : book.draft.trim();
  if (!text.trim() && !(ordered && (selectedImage || selectedContexts.some(x => x.kind === 'file')))) return;
  const turn = { id: 'local-' + crypto.randomUUID(), role: 'user', text };
  const files = selectedImage || selectedContexts.some(x => x.kind === 'file');
  const delivery = files || book.followup ? { phase: 'sending', turn, text, runId: null, followup: book.followup } : null;
  book.fileDelivery = delivery;
  state.sending = true;
  void StageTips?.complete?.('letter.compose');
  clearTimeout(draftTimer);
  book.turns.push(turn);
  draw({ stream: true });
  try {
    const result = await StageHost.call('letter.send', {
      followupId: book.followup?.id, followupTurn: book.followup?.turn,
      letterId: book.id, text, attachmentId: selectedImage?.id,
      contextIds: selectedContexts.map(item => item.id), positions: ordered ? positions : undefined
    });
    if (delivery && ['retry','failed','stopped','offline'].includes(delivery.phase)) return;
    if (current() === book) {
      StageHost.propSound('stamp');
      ++attachmentRefresh;
      selectedImage = null;
      selectedContexts = [];
    }
    book.followup = null;
    book.draft = '';
    state.topic = null;
    state.topicTitle = '';
    if (result?.autoSealed && result?.letterId && result.letterId !== book.id) {
      book.turns = book.turns.filter(candidate => candidate !== turn);
      const nextBook = makeBook(result.letterId);
      nextBook.turns.push(turn);
      state.books.set(result.letterId, nextBook);
      state.id = result.letterId;
      void refreshState({ stream: true });
    }
    if (state.sending) {
      clearTimeout(sendWatchdog);
      sendWatchdog = setTimeout(() => {
        if (current() !== book || !state.sending) return;
        if (delivery) delivery.phase = 'waiting';
        else state.sending = false;
        draw();
      }, 30000);
    }
  } catch (error) {
    if (delivery && error.message === 'STAGE_TIMEOUT') {
      if (delivery.phase === 'sending') delivery.phase = 'waiting';
      draw({ stream: true });
      return;
    }
    state.sending = false;
    if (current() === book && error.message === 'LETTER_IMAGE_STALE') void refreshAttachments();
    book.turns = book.turns.filter(candidate => candidate !== turn);
    if (delivery) delivery.phase = error.message === 'LETTER_IMAGE_STALE' ? 'failed' : 'retry';
    notify(messageOf(error));
  }
  draw({ stream: true });
}

async function stop() {
  try { await StageHost.call('letter.stop'); }
  catch (error) { notify(messageOf(error)); }
}

async function replyToInteraction(native, directDecision = null) {
  const request = current()?.request;
  if (!request || !pending()) return;
  try {
    const payload = {
      id: request.requestId, revision: request.revision, answers: [...request.answers.values()]
    };
    if (native && directDecision) payload.decision = directDecision;
    await StageHost.call(native ? 'letter.approval' : 'letter.answer', payload);
    if (current()?.request === request) {
      if (native && directDecision) {
        const turns = current().turns;
        const lastAssistant = [...turns].reverse().find(t => t.role !== 'user');
        if (lastAssistant) {
          lastAssistant.toolReceipts = lastAssistant.toolReceipts || [];
          lastAssistant.toolReceipts.push({
            toolCallId: 'approval-' + request.requestId,
            visibility: 'companion_receipt',
            status: directDecision === 'allow_once' ? 'succeeded' : 'failed',
            summary: directDecision === 'allow_once' ? '签批：已签字准许' : '签批：已划掉'
          });
        }
      }
      current().request = null;
      watchReply(current());
    }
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
    if (book.fileDelivery && ['sending','waiting'].includes(book.fileDelivery.phase)) {
      book.fileDelivery.runId = data.runId;
      book.fileDelivery.phase = 'processing';
    }
    watchReply(book, data.localModelMissingAtStart === true);
  } else if (data.runId !== state.runId && (state.runId || !['turn.ask', 'turn.approval'].includes(type))) {
    return;
  }
  if (['turn.delta', 'turn.tool', 'turn.completed'].includes(type)) {
    let turn = book.turns.find(item => item.runId === data.runId);
    if (!turn) {
      turn = { id: data.messageId || data.runId, runId: data.runId, role: 'assistant', text: '', toolReceipts: [] };
      book.turns.push(turn);
    }
    if (type === 'turn.delta') {
      turn.text += data.delta || '';
      if (turn.text.trim()) clearReplyWait();
    } else if (type === 'turn.tool') {
      const index = turn.toolReceipts.findIndex(row => row.toolCallId === data.toolCallId);
      if (index < 0) turn.toolReceipts.push(data);
      else turn.toolReceipts[index] = data;
      watchReply(book);
    } else {
      if (typeof data.finalText === 'string') turn.text = data.finalText;
      if (Array.isArray(data.blocks) && Array.isArray(data.attachments) && orderedFiles({ ...data, text: turn.text })) {
        Object.assign(turn, { turnId: data.messageId, attachments: data.attachments, blocks: data.blocks });
      }
      if (typeof data.stickerId === 'string') turn.stickerId = data.stickerId;
    }
  }
  if (type === 'turn.approval' || type === 'turn.ask') {
    clearReplyWait();
    if (book.request?.requestId !== data.requestId || book.request.revision !== data.revision)
      book.request = { ...data, kind: type === 'turn.ask' ? 'ask' : 'approval', status: 'pending', answers: new Map() };
  }
  if (type === 'turn.completed' || type === 'turn.failed') {
    clearReplyWait();
    const turn = book.turns.find(item => item.runId === data.runId);
    if (turn) {
      for (const receipt of turn.toolReceipts) {
        if (receipt.status === 'running') {
          receipt.status = 'interrupted';
          receipt.summary = receipt.summary.replace(/进行中$/, '') + '（未确认完成）';
        }
      }
      if (type === 'turn.failed') turn.stopped = data.errorCode === 'TURN_CANCELLED';
    }
    clearTimeout(sendWatchdog);
    state.runId = null;
    state.sending = false;
    book.request = null;
    const delivery = book.fileDelivery;
    if (delivery?.runId === data.runId) {
      delivery.phase = type === 'turn.completed' ? 'done'
        : data.retryReady ? 'retry' : data.errorCode === 'TURN_CANCELLED' ? 'stopped' : 'failed';
      if (type === 'turn.completed' && state.caps.adapter?.capabilities?.orderedAttachments) {
        book.attachmentPoints.clear();
        const owner = state.roleId;
        StageHost.call('letter.history.get', { id: book.id }).then(record => {
          if (owner !== state.roleId || state.books.get(book.id) !== book) return;
          const index = record.turns?.findIndex(t => t.turnId === data.messageId);
          if (!(index > 0)) return;
          const saved = record.turns[index - 1];
          if (saved.role === 'user') Object.assign(delivery.turn, saved, { id: saved.turnId });
          if (shown() === book) draw();
        }).catch(() => notify('附件将在重新打开信件时更新'));
      }
      if (type === 'turn.failed' && delivery.followup) {
        delivery.phase = 'retry';
        book.followup = delivery.followup;
        book.draft = delivery.text;
        book.turns = book.turns.filter(item => item !== delivery.turn && item.runId !== data.runId);
        notify('追问未完成，已保留原附件和问题');
      } else if (data.retryReady) {
        book.draft = delivery.text;
        book.turns = book.turns.filter(item => item !== delivery.turn && item.runId !== data.runId);
        changingImage = true;
        void refreshAttachments().finally(() => { changingImage = false; draw(); });
      }
    } else if (type === 'turn.failed') {
      const hint = {
        TURN_CANCELLED: '已停笔。',
        HERMES_GATEWAY_UNAVAILABLE: '暂时连不上 Hermes 网关，请检查服务是否已启动。',
        HERMES_GATEWAY_REJECTED: 'Hermes 网关未接受这封信，请检查连接设置。',
        HERMES_STREAM_ENDED: '回信连接中断，请先查看信笺再决定是否重寄。',
        HERMES_STREAM_UNAVAILABLE: '暂时收不到回信，请检查 Hermes 连接。',
        HERMES_RUN_FAILED: 'Hermes 未能完成回复，请检查模型服务。'
      };
      notify(typeof data.errorCode === 'string' && Object.hasOwn(hint, data.errorCode)
        ? hint[data.errorCode] : '本轮信笺未完成');
    }
  }
  if (!state.viewing) draw({ stream: true });
}
for (const type of ['turn.started', 'turn.delta', 'turn.tool', 'turn.ask', 'turn.approval', 'turn.completed', 'turn.failed'])
  StageHost.on(type, event => renderEvent(type, event));
StageHost.on('interaction.expired', () => {
  if (current()?.request) {
    current().request = null;
    watchReply(current());
  }
  draw();
});
StageHost.on('letter.open', async () => {
  await refreshState();
  void checkAutoSeal();
});
StageHost.on('letter.attachment.received', event => {
  if (event.roleId !== state.roleId || event.letterId !== state.id) return;
  ++bookSelection;
  const wasViewing = !!state.viewing;
  state.viewing = null;
  draw({ reset: wasViewing });
  void refreshAttachments();
});
StageHost.on('stage.changed', () => refreshState());
StageHost.ready(footprintRegions);
refreshState();
