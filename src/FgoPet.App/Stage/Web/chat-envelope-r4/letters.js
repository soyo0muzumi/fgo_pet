'use strict';
function blocksFor(book) {
  const blocks = [];
  function add(key, node, turn = key) {
    node.classList.add('block');
    node.dataset.key = key;
    node.dataset.turn = turn;
    $$('button,input,textarea', node).forEach((control, i) => { control.dataset.focus = key + '-' + i; });
    blocks.push(node);
  }
  function paragraph(key, value, cls, turn) {
    const p = el('p', cls, value);
    p.dataset.prose = '1';
    add(key, p, turn);
  }
  const opening = el('header', 'opening'), title = el('div');
  title.append(el('h1', '', book.title));
  if (book.resumedFromTitle) title.append(el('span', 'resumed-mark', '承接往日信笺：《' + book.resumedFromTitle + '》'));
  const date = new Date(book.updatedAtUtc || Date.now());
  opening.append(title, el('p', '', '致' + state.address + ' · ' +
    (Number.isFinite(+date) ? date.toLocaleDateString('zh-CN', { month: 'long', day: 'numeric' }) : '') +
    (isOffline() ? ' · 离线阅览' : '')));
  add('opening', opening);
  for (const turn of book.turns) {
    const key = turn.id;
    const text = turn.text || turn.transcript || '';
    const parts = text.split(/\n\s*\n/);
    parts.forEach((part, index) => paragraph(key + '-p' + index, part, turn.role === 'user' ? 'user-line' : 'reply-p', key));
    if (turn.role === 'user') continue;
    const sticker = state.stickers.get(turn.stickerId);
    if (sticker) {
      const sign = el('div', 'signoff');
      if (sticker.src) {
        const img = el('img', 'sticker'); img.src = sticker.src; img.alt = sticker.label; sign.append(img);
      } else sign.append(el('span', '', '〔' + sticker.label + '〕'));
      sign.append(document.createTextNode('　' + state.roleName));
      add(key + '-sign', sign, key);
    }
    const tail = el('div', 'turn-end');
    tail.tabIndex = 0;
    const marks = el('div', 'marks');
    const copy = action('▤', 'copy', 'paper-mark', key);
    label(copy, '复制正文');
    marks.append(copy);
    if (turn.toolReceipts?.length) {
      const notes = action('⁕', 'notes', 'paper-mark', key);
      label(notes, '展开或收起附注');
      marks.append(notes);
    }
    tail.append(marks);
    if (turn.stopped) tail.append(el('small', '', '已停笔'));
    add(key + '-end', tail, key);
    if (book.openNotes.has(key)) {
      for (const [index, receipt] of (turn.toolReceipts || []).entries()) {
        if (!['companion_receipt', 'collapsed_summary'].includes(receipt.visibility) || typeof receipt.summary !== 'string') continue;
        paragraph(key + '-receipt-' + index, receipt.summary, 'note', key);
      }
    }
  }
  for (const tool of book.toolRows) {
    const row = el('section', 'task tool-receipt');
    if (tool.visibility === 'companion_receipt') row.append(el('span', 'receipt-text', tool.summary));
    else {
      const details = el('details');
      details.append(el('summary', '', '附注'), el('p', '', tool.summary));
      row.append(details);
    }
    add('tool-' + tool.toolCallId, row);
  }
  if (pending(book)) {
    const req = book.request, key = 'request-' + req.requestId;
    const slip = el('section', 'task');
    slip.dataset.local = '1';
    slip.append(el('small', 'sup', req.kind === 'approval' ? '待本人核对' : '待交回答条'), el('h3', '', req.title));
    if (req.kind === 'approval') {
      slip.append(el('p', '', '请在本机窗口核对操作。'), action('核对并决定', 'review', 'btn-outline'));
    } else {
      for (const q of req.questions || []) {
        if (typeof (q.questionId || q.id) !== 'string') continue;
        const qid = q.questionId || q.id, field = el('fieldset', 'ask-group');
        field.append(el('legend', '', q.title || q.prompt || q.question || '请回答'));
        for (const [index, option] of (Array.isArray(q.options) ? q.options : []).entries()) {
          const label = el('label'), input = el('input');
          input.type = q.multiSelect || q.kind === 'multiple_choice' ? 'checkbox' : 'radio';
          input.name = qid; input.value = index; input.dataset.question = qid;
          input.checked = req.answers.get(qid)?.selectedOptionIndices.includes(index) || false;
          label.append(input, document.createTextNode(typeof option === 'string' ? option : option.label || option.title || ''));
          field.append(label);
        }
        if (!q.options?.length || q.allowFreeText) {
          const fieldText = el('input');
          fieldText.type = 'text'; fieldText.maxLength = 2000; fieldText.dataset.question = qid;
          fieldText.setAttribute('aria-label', '文字回答');
          fieldText.value = req.answers.get(qid)?.text || '';
          field.append(fieldText);
        }
        slip.append(field);
      }
      slip.append(action('交回答条', 'submitAsk', 'btn-outline'));
    }
    add(key, slip, key);
  }
  return blocks;
}
