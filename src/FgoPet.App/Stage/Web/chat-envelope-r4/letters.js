'use strict';

const CIRCLED = ['①', '②', '③', '④', '⑤', '⑥', '⑦', '⑧'];

function normalizeReceiptSummary(receipt) {
  if (!receipt || typeof receipt.summary !== 'string') return '';
  if (receipt.name === 'read_file' || /^read_file\s/.test(receipt.summary)) {
    return ({ succeeded: '她翻看了随信的文档', failed: '她没能打开随信的文档', running: '她正在翻看文档' })[receipt.status]
      || '她查阅了随信文档';
  }
  return receipt.summary;
}

function orderedFiles(turn) {
  if (!Array.isArray(turn.blocks) || !Array.isArray(turn.attachments) ||
      turn.blocks.length > 17 || turn.attachments.length > 8) return null;
  const files = new Map(turn.attachments.map(a => [a?.id, a]));
  const seen = new Set();
  let text = '';
  for (const b of turn.blocks) {
    if (b?.type === 'text' && typeof b.text === 'string') text += b.text;
    else if (b?.type === 'file' && typeof b.ref === 'string' && files.has(b.ref) && !seen.has(b.ref)) seen.add(b.ref);
    else return null;
  }
  return text === turn.text && seen.size === turn.attachments.length ? files : null;
}

// Keep the following prose on the stationery's ruled baseline, including after
// an image decodes. Margin is outside the observed border box and cannot resize it.
const attachmentLines = new ResizeObserver(entries => {
  for (const { target, borderBoxSize } of entries) {
    const height = borderBoxSize[0]?.blockSize;
    if (!height || !target.isConnected) continue;
    const line = parseFloat(getComputedStyle(target).getPropertyValue('--lh')) || 30;
    const gap = Math.ceil((height + 2) / line) * line - height;
    target.style.marginBottom = gap + 'px';
  }
});

// Keep one preview session per visible letter. A stream redraw reuses its existing
// nodes, but a navigation, reconnect or history reload must resolve references anew.
let previewSession;
function selectPreviewSession(book) {
  const adapter = state.caps.adapter;
  if (previewSession?.book === book && previewSession?.adapter === adapter &&
      previewSession?.role === state.roleId) return previewSession;
  if (previewSession) {
    if (previewSession.active) {
      StageHost.call('letter.attachment.cancel', { view: previewSession.id }).catch(() => {});
    }
    for (const job of previewSession.queue.splice(0)) job.resolve(null);
    if ($('#zoomModalBody')?.dataset.attachment) closeZoom();
  }
  previewSession = { id: crypto.randomUUID(), role: state.roleId, book, adapter,
    active: 0, queue: [], pending: new WeakMap(), nodes: new WeakMap() };
  return previewSession;
}
function pumpPreviews(session) {
  while (session === previewSession && session.active < 2 && session.queue.length) {
    const job = session.queue.shift();
    session.active++;
    job.access('preview').then(job.resolve, job.reject).finally(() => {
      session.active--;
      pumpPreviews(session);
    });
  }
}
function inlineAttachment(book, turn, item, stream = false) {
  const button = el('button', 'letter-file-link', item.title);
  button.type = 'button';
  button.title = item.title;
  button.setAttribute('aria-label', '打开 ' + item.title);
  const adapter = state.caps.adapter;
  if (!item.managed || !adapter?.capabilities?.managedAttachments || book.backend) {
    button.onclick = () => openZoom(item);
    return button;
  }
  const session = selectPreviewSession(book);
  const last = session.nodes.get(item);
  if (stream && last?.turn === turn && last.button.isConnected) return last.button;
  session.nodes.set(item, { turn, button });
  const access = operation => StageHost.call('letter.attachment.access', {
    letterId: book.id, turnId: turn.turnId, attachmentId: item.id, operation, view: session.id
  }, operation === 'save' ? null : 12000);
  const source = /\.(?:py|js|cs)$/i.test(item.title);
  const currentFile = () => session === previewSession && button.isConnected && shown() === book && state.caps.adapter === adapter;
  function failed(error) {
    if (!currentFile()) return;
    if (error.message === 'ATTACHMENT_EXPIRED') {
      const article = button.closest('article');
      button.replaceChildren(document.createTextNode(item.title + ' · 文件已失效'));
      attachmentLines.unobserve(button);
      button.style.removeProperty('margin-bottom');
      button.className = 'letter-file-link';
      button.disabled = true;
      arrangeSheets(article);
    } else notify('暂时无法读取附件');
  }
  function show(detail) {
    if (!currentFile()) return;
    openZoom({ title: item.title, detail: detail?.excerpt ? (source ? '源码摘录 · 仅以纯文本另存\n' : '摘录\n') + detail.excerpt : detail?.photo ? '随信图片' : detail?.image ? '第 1 页' : '' });
    const body = $('#zoomModalBody'), footer = body.lastElementChild;
    body.dataset.attachment = book.id;
    footer.className = 'attachment-actions';
    if (/^data:image\/(png|jpeg);base64,/.test(detail?.image || '')) {
      const img = el('img', 'letter-page-preview');
      img.alt = item.title;
      img.src = detail.image;
      const toggle = el('button', 'slip-btn', '放大');
      toggle.onclick = img.onclick = () => {
        const enlarged = img.classList.toggle('is-enlarged');
        toggle.textContent = enlarged ? (detail.photo ? '适应窗口' : '适合页宽') : '放大';
      };
      footer.prepend(toggle);
      const viewer = el('div', detail.photo ? 'attachment-viewer' : 'attachment-viewer pdf');
      viewer.append(img);
      body.insertBefore(viewer, footer);
      StageHost.refreshRegions?.();
    }
    if (book === current() && !working()) {
      const ask = el('button', 'slip-btn', '就此追问');
      ask.onclick = () => {
        book.followup = { turn: turn.turnId, id: item.id, title: item.title };
        closeZoom();
        renderAttachmentProgress(book);
        field.focus();
      };
      footer.prepend(ask);
    }
    for (const [op, label] of [['save', '另存为'], ['locate', '定位']]) {
      const control = el('button', 'slip-btn', label);
      control.onclick = () => {
        control.disabled = true;
        access(op).then(result => {
          if (currentFile() && result?.saved) notify('已另存文件');
        }).catch(error => {
          if (!currentFile()) return;
          if (error.message === 'ATTACHMENT_EXPIRED') { closeZoom(); failed(error); }
          else notify(op === 'save' ? '未能另存，请选择新的文件名或位置' : '暂时无法定位附件');
        }).finally(() => { control.disabled = false; });
      };
      footer.prepend(control);
    }
  }
  button.onclick = () => access('open').then(show).catch(error => {
    if (error.message === 'ATTACHMENT_EXPIRED') failed(error);
    else show(null);
  });
  button.oncontextmenu = event => { event.preventDefault(); show(null); };
  if (source || /\.csv$/i.test(item.title)) return button;
  if (!session.pending.has(item)) {
    const pending = new Promise((resolve, reject) => session.queue.push({ access, resolve, reject }));
    session.pending.set(item, pending.finally(() => session.pending.delete(item)));
    pumpPreviews(session);
  }
  session.pending.get(item).then(data => {
    if (!currentFile() || (!data?.image && !data?.excerpt)) return;
    if (data.photo && data.image?.startsWith('data:image/png;base64,')) {
      const photo = el('img', 'letter-page-preview');
      photo.alt = item.title;
      photo.src = data.image;
      button.className = 'letter-inline-photo';
      const frame = el('span', 'letter-plate-frame');
      frame.append(photo);
      const hint = (item.tag || '') + ' ' + item.title;
      const print = /chart|graph|diagram|screenshot|screen[-_ ]?shot|图表|统计|截图|截屏|示意图/i.test(hint);
      const keepsake = /(?:^|[\s._-])(?:photo|portrait|illustration|artwork|dsc)[\d\s._-]|照片|相片|肖像|插画|插图/i.test(hint);
      const multiple = turn.attachments?.filter(a => a.kind === 'polaroid').length > 1;
      if (!print && keepsake && !multiple) button.classList.add('keepsake');
      button.replaceChildren(frame, el('span', 'letter-sheet-title', item.title));
      attachmentLines.observe(button, { box: 'border-box' });
      StageHost.refreshRegions?.();
      return;
    }
    const page = el('span', 'letter-sheet-page');
    if (data.image?.startsWith('data:image/png;base64,')) {
      const img = el('img', 'letter-page-preview');
      img.src = data.image;
      img.alt = '第 1 页';
      page.append(img);
    } else page.append(el('span', 'letter-sheet-text', '摘录\n' + data.excerpt));
    page.append(el('span', 'letter-sheet-fold'));
    button.className = 'letter-sheet';
    button.replaceChildren(page, el('span', 'letter-sheet-title', item.title));
    const article = button.closest('article');
    arrangeSheets(article);
    attachmentLines.observe(button, { box: 'border-box' });
    StageHost.refreshRegions?.();
  }).catch(error => { if (error.message === 'ATTACHMENT_EXPIRED') failed(error); });
  return button;
}

function arrangeSheets(article) {
  if (!article) return;
  for (const [index, sheet] of $$('.letter-sheet', article).entries()) {
    const follow = index > 0;
    if (sheet.dataset.position === String(index)) continue;
    sheet.dataset.position = String(index);
    sheet.classList.toggle('follow', follow);
    for (const old of $$('.letter-sheet-card, .letter-sheet-gold', sheet)) old.remove();
    for (const theme of follow ? ['enclosed'] : ['day', 'night']) {
      const art = el('img', follow ? 'letter-sheet-gold' : 'letter-sheet-card ' + theme);
      art.alt = '';
      // Only the printed pass and seal should intercept input over the letter.
      if (!follow) art.classList.add('pass-hit');
      art.onerror = () => {
        art.remove();
        if (!$('.letter-sheet-card', sheet)) sheet.classList.add('follow');
      };
      art.src = 'attachments/' + (follow ? 'enclosed.svg' : 'pass-' + theme + '.png');
      sheet.append(art);
    }
  }
}

function collectPocketAttachments(book) {
  const items = [];
  if (!book) return items;
  for (const turn of book.turns || []) {
    const ordered = orderedFiles(turn);
    const turnAtts = Array.isArray(turn.attachments)
      ? turn.attachments.filter(a => !ordered || a.kind === 'polaroid' && !a.managed) : [];
    for (const [idx, att] of turnAtts.entries()) {
      if (!att || typeof att !== 'object') continue;
      items.push({
        id: att.id || (turn.id + '-att-' + idx),
        turnId: turn.id,
        type: att.kind === 'polaroid' ? 'polaroid' : 'file',
        tag: att.tag || '',
        title: att.title || '随信附物',
        detail: att.detail || '已随信附带。'
      });
    }
    const receipts = (turn.toolReceipts || []).filter(r =>
      typeof r?.summary === 'string' && ['companion_receipt', 'collapsed_summary'].includes(r.visibility));
    for (const [idx, receipt] of receipts.entries()) {
      if (receipt.visibility === 'collapsed_summary' && !book.openNotes.has(turn.id)) continue;
      const summary = normalizeReceiptSummary(receipt);
      items.push({
        id: receipt.toolCallId || (turn.id + '-receipt-' + idx),
        turnId: turn.id,
        type: 'receipt',
        tag: receipt.name || 'hermes_tool',
        title: summary || '查阅记录',
        detail: receipt.detail || summary || '已在书房处理。'
      });
    }
  }
  return items;
}

function wireHighlightRef(node, item) {
  node.addEventListener('click', () => {
    if (typeof openZoom === 'function') openZoom(item);
  });
}

function buildLetterNodes(book, options = {}) {
  const nodes = [];
  if (!book) return nodes;

  if (book.recap) {
    nodes.push(el('div', 'recap-line', book.recap));
  }

  const allItems = collectPocketAttachments(book);
  const itemsByTurn = new Map();
  allItems.forEach((item, globalIdx) => {
    const list = itemsByTurn.get(item.turnId) || [];
    list.push({ ...item, refIndex: globalIdx });
    itemsByTurn.set(item.turnId, list);
  });

  const turns = book.turns || [];
  let pendingPolaroidItem = null;
  for (const turn of turns) {
    const key = turn.id;
    const isUser = turn.role === 'user';
    const text = turn.text || turn.transcript || '';
    const turnItems = itemsByTurn.get(key) || [];

    if (isUser) {
      pendingPolaroidItem = turnItems.find(item => item.type === 'polaroid') || null;
    }

    const article = el('article', 'turn');
    article.dataset.role = isUser ? 'user' : 'assistant';
    article.dataset.turnWrap = key;

    const speaker = el('div', 'turn-speaker', isUser ? (state.address || '你') : (state.roleName || '玛修'));
    article.append(speaker);

    const receipts = (!isUser ? turn.toolReceipts || [] : []).filter(r =>
      typeof r?.summary === 'string' && ['companion_receipt', 'collapsed_summary'].includes(r.visibility));

    if (turnItems.length) {
      const pills = el('div', 'turn-tool-pills');
      const marginStack = !isUser ? el('div', 'margin-note-stack') : null;
      for (const entry of turnItems) {
        const badgeChar = CIRCLED[entry.refIndex] || `[${entry.refIndex + 1}]`;
        const isReceipt = entry.type === 'receipt';
        const ref = el('button', isReceipt ? 'note tool-receipt ref-num' : 'ref-num', entry.title);
        ref.type = 'button';
        ref.dataset.badge = badgeChar;
        if (isReceipt && !isUser) ref.dataset.turn = key;
        ref.setAttribute('aria-label', '查看对应随信附物：' + entry.title);
        wireHighlightRef(ref, entry);
        pills.append(ref);

        if (marginStack) {
          const mn = el('button', 'margin-note-right', badgeChar + ' ' + entry.title);
          mn.type = 'button';
          mn.setAttribute('aria-label', '高亮对应附物：' + entry.title);
          wireHighlightRef(mn, entry);
          marginStack.append(mn);
        }
      }
      article.append(pills);
      if (marginStack && marginStack.childNodes.length) article.append(marginStack);
    }

    const files = orderedFiles(turn);
    const proseNode = () => {
      const p = el('div', isUser ? 'turn-body user-line' : 'turn-body reply-p letter-md');
      p.dataset.prose = '1';
      p.dataset.turn = key;
      return p;
    };
    const addProse = (p, value) => {
      if (isUser) p.append(document.createTextNode(value));
      else appendLetterMarkdown(p, value);
    };
    if (files) {
      const p = proseNode();
      let prose = '';
      const flush = () => {
        if (prose) addProse(p, prose);
        prose = '';
      };
      for (const [i, block] of turn.blocks.entries()) {
        if (block.type === 'text') {
          let value = block.text;
          if (files.get(turn.blocks[i - 1]?.ref)?.managed) value = value.replace(/^([ \t]*\r?\n)+/, '');
          if (files.get(turn.blocks[i + 1]?.ref)?.managed) value = value.replace(/(\r?\n[ \t]*)+$/, '');
          prose += value;
        } else {
          flush();
          if (files.get(block.ref).kind !== 'polaroid' || files.get(block.ref).managed)
            p.append(inlineAttachment(book, turn, files.get(block.ref), options.stream));
        }
      }
      flush();
      article.append(p);
    } else if (text || !isUser) {
      const p = proseNode();
      addProse(p, text);
      article.append(p);
    }
    if (isUser) {
      const seal = el('span', 'turn-wax-seal', '封');
      seal.setAttribute('aria-hidden', 'true');
      article.append(seal);
    }

    if (!isUser && pendingPolaroidItem) {
      const photoItem = pendingPolaroidItem;
      pendingPolaroidItem = null;
      const photoBtn = el('button', 'margin-photo-wrap');
      photoBtn.type = 'button';
      photoBtn.setAttribute('aria-label', '查看页边贴图：' + photoItem.title);
      const tape = el('span', 'washi-tape');
      const art = el('div', 'margin-photo-art');
      photoBtn.append(tape, art);
      wireHighlightRef(photoBtn, photoItem);
      article.append(photoBtn);
    }

    if (!isUser) {
      const sticker = state.stickers.get(turn.stickerId);
      if (sticker) {
        const sign = el('div', 'signoff');
        sign.dataset.turn = key;
        if (sticker.src) {
          const img = el('img', 'sticker');
          img.src = sticker.src;
          img.alt = sticker.label;
          sign.append(img);
        } else {
          sign.append(el('span', '', '〔' + sticker.label + '〕'));
        }
        sign.append(document.createTextNode('　' + (state.roleName || '玛修')));
        article.append(sign);
      }

      const tail = el('div', 'turn-end');
      tail.tabIndex = 0;
      tail.dataset.turn = key;
      const marks = el('div', 'marks');
      const copy = action('▤', 'copy', 'paper-mark', key);
      label(copy, '复制正文');
      marks.append(copy);
      if (receipts.some(r => r.visibility === 'collapsed_summary')) {
        const notes = action('⁕', 'notes', 'paper-mark', key);
        label(notes, '展开或收起附注');
        marks.append(notes);
      }
      tail.append(marks);
      if (turn.stopped) tail.append(el('small', '', '已停笔'));
      article.append(tail);
    }

    nodes.push(article);
  }

  if (pending(book)) {
    const req = book.request;
    if (req.kind === 'approval') {
      const slip = el('section', 'approval-slip');
      slip.setAttribute('role', 'region');
      slip.setAttribute('aria-label', '高危操作签批单');

      const clip = el('div', 'slip-clip');
      clip.setAttribute('aria-hidden', 'true');

      const head = el('div', 'slip-head');
      head.append(el('span', '', '高危操作签批单'));
      const remainingSec = Math.max(0, Math.ceil((Date.parse(req.expiresAtUtc || '') - Date.now()) / 1000) || 60);
      const timerSpan = el('span', 'slip-timer', `剩余 ${remainingSec}s（超时拒绝）`);
      timerSpan.id = 'slipTimerText';
      head.append(timerSpan);

      const grid = el('div', 'slip-grid');
      grid.append(el('span', 'slip-label', '要做什么'), el('span', '', req.title || '需要本人确认的操作'));
      if (req.description) {
        grid.append(el('span', 'slip-label', '原因说明'), el('span', '', req.description));
      }
      if (req.frozenCommandOrArgs) {
        const detailText = String(req.frozenCommandOrArgs);
        grid.append(el('span', 'slip-label', '影响范围'), el('span', '', detailText.length > 260 ? detailText.slice(0, 260) + '…' : detailText));
      }

      const actions = el('div', 'slip-actions');
      const denyBtn = action('划掉', 'denyApproval', 'slip-btn');
      const nativeBtn = action('核对详情', 'review', 'slip-btn slip-btn-native');
      const approveBtn = action('签字准许', 'approveSlip', 'slip-btn slip-btn-approve');
      actions.append(denyBtn, nativeBtn, approveBtn);

      slip.append(clip, head, grid, actions);
      nodes.push(slip);
    } else {
      const slip = el('section', 'ask-slip');
      slip.append(el('small', 'sup', '待交回答条'), el('h3', '', req.title || '请回答'));
      for (const q of req.questions || []) {
        if (typeof (q.questionId || q.id) !== 'string') continue;
        const qid = q.questionId || q.id;
        const field = el('fieldset', 'ask-group');
        field.append(el('legend', '', q.title || q.prompt || q.question || '请回答'));
        for (const [index, option] of (Array.isArray(q.options) ? q.options : []).entries()) {
          const lbl = el('label'), input = el('input');
          input.type = q.multiSelect || q.kind === 'multiple_choice' ? 'checkbox' : 'radio';
          input.name = qid;
          input.value = index;
          input.dataset.question = qid;
          input.checked = req.answers.get(qid)?.selectedOptionIndices.includes(index) || false;
          lbl.append(input, document.createTextNode(typeof option === 'string' ? option : option.label || option.title || ''));
          field.append(lbl);
        }
        if (!q.options?.length || q.allowFreeText) {
          const fieldText = el('input');
          fieldText.type = 'text';
          fieldText.maxLength = 2000;
          fieldText.dataset.question = qid;
          fieldText.setAttribute('aria-label', '文字回答');
          fieldText.value = req.answers.get(qid)?.text || '';
          field.append(fieldText);
        }
        slip.append(field);
      }
      slip.append(action('交回答条', 'submitAsk', 'slip-btn slip-btn-approve'));
      nodes.push(slip);
    }
  }

  return nodes;
}

function blocksFor(book) {
  const result = [];
  for (const node of buildLetterNodes(book)) {
    if (node.dataset?.turn) result.push(node);
    for (const child of $$('[data-turn]', node)) result.push(child);
  }
  return result;
}
