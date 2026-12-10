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

function collectPocketAttachments(book) {
  const items = [];
  if (!book) return items;
  for (const turn of book.turns || []) {
    const turnAtts = Array.isArray(turn.attachments) ? turn.attachments : [];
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

function buildLetterNodes(book) {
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

    const parts = text ? text.split(/\n\s*\n/) : (isUser ? [] : ['']);
    for (const part of parts) {
      const p = el('p', isUser ? 'turn-body user-line' : 'turn-body reply-p', part);
      p.dataset.prose = '1';
      p.dataset.turn = key;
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
