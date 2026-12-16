'use strict';
const $ = s => document.querySelector(s);
const safe = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const library = new Map();
const view = { role: 'active', chapter: 'diary', filter: 'all', spread: 0, last: {}, offline: false };
let correctionBusy = false;
let records = [], leaves = [], contents = [], indexSize = 1, indexSheets = 1, editor = null, composing = false, noticeTimer, frameTick;

const roleData = () => { if (!library.has(view.role)) library.set(view.role, { diary: [], memo: [], topics: [] }); return library.get(view.role); };
const all = () => roleData()[view.chapter];
const mark = (a, t, extra = '') => '<button type="button" data-action="' + a + '" ' + extra + '>' + safe(t) + '</button>';
const number = n => 'p.' + String(n).padStart(2, '0');

function notice(msg) {
  clearTimeout(noticeTimer);
  $('#notice').textContent = msg;
  noticeTimer = setTimeout(() => $('#notice').textContent = '', 2800);
}
function ask(title, detail, choices) {
  const d = $('#confirm'); if (d.open) return;
  $('#question').textContent = title; $('#detail').textContent = detail; $('#choices').replaceChildren();
  for (const [text, fn, primary] of choices) {
    const b = document.createElement('button');
    b.type = 'button';
    b.textContent = text;
    if (primary) b.className = 'primary';
    b.onclick = () => { d.close(); fn?.(); };
    $('#choices').append(b);
  }
  d.showModal();
  $('#choices').lastElementChild.focus();
}
function guarded(next) {
  if ($('#confirm').open || composing || correctionBusy) return;
  if (!editor || editor.value === editor.original) { editor = null; next(); return; }
  ask('这一页还没有保存', '离开前，要把刚才的纠正写进手记吗？', [
    ['保存纠正', () => { save().then(ok => { if (ok) next(); }); }, true],
    ['放弃', () => { editor = null; next(); }],
    ['留在此页', () => $('#correction')?.focus()]
  ]);
}
function memoStatusLabel(r) {
  const addr = people[view.role].address;
  if (r.verificationStatus === 'user_corrected') return addr + '已纠正 ✓';
  if (r.verificationStatus === 'pending_sync') return '待同步至大脑';
  return '自动备忘';
}
function renderSticker(stickerId) {
  if (!stickerId) return '';
  const st = stickers[stickerId] || { label: stickerId, src: null };
  if (st.src) return '<figure class="diary-sticker"><img src="' + safe(st.src) + '" alt="' +
    safe(st.label) + '"><figcaption>' + safe(st.label) + '</figcaption></figure>';
  return '<span class="sticker-fallback">〔' + safe(st.label) + '〕</span>';
}
function card(r, text, continued, last) {
  if (view.chapter === 'diary') {
    const media = !continued ? (
      (r.imageAssetOrUrl ? '<figure class="diary-illus"><img src="' + safe(r.imageAssetOrUrl) + '" alt="' + safe(r.title) + '"></figure>' : '')
      + renderSticker(r.stickerId)
    ) : '';
    return '<article class="entry diary-entry" data-record="' + safe(r.id) + '">'
      + '<div class="dateline"><span class="flag mood-' + safe(r.mood || 'calm') + '">' + safe(r.moodLabel || '随笔') + '</span><small class="micro">' + safe(r.stamp) + (continued ? '　/　续页' : '') + '</small></div>'
      + '<h2>' + safe(r.title) + '</h2>'
      + '<p class="prose">' + safe(text) + '</p>'
      + media
      + (last ? '<div class="meta">共同日记 · ' + safe(people[view.role].name) + '手记</div>' : '<small class="micro">接下页 →</small>')
      + '</article>';
  }
  if (view.chapter === 'memo') {
    const st = memoStatusLabel(r);
    const oldClaim = last && r.originalClaim ? '<p class="old-claim"><s>原记：' + safe(r.originalClaim) + '</s></p>' : '';
    const actions = last && !view.mirror ? '<div class="actions">' + mark('edit', '纠正这条', 'class="primary"') + mark('delete', '删除这条') + '</div>' : '';
    return '<article class="entry memo-entry" data-record="' + safe(r.id) + '">'
      + '<div class="dateline"><span class="flag status-' + safe(r.verificationStatus) + '">' + safe(st) + '</span><small class="micro">' + safe(r.stamp) + (continued ? '　/　续页' : '') + '</small></div>'
      + '<h2>' + safe(r.title) + '</h2>'
      + (view.mirror ? '<p class="prose">' + safe(text || r.title) + '</p>' :
        mark('edit', text || r.title, 'class="prose memo-text" aria-label="纠正备忘正文"'))
      + oldClaim
      + (last ? '<div class="meta">来源 · ' + safe(r.source) + (view.offline ? ' · 离线只读镜像' : '') + '</div>' + actions : '<small class="micro">接下页 →</small>')
      + '</article>';
  }
  const sourceHost = (() => { try { return new URL(r.url).hostname; } catch { return '来源不可用'; } })();
  return '<article class="entry topic-entry" data-record="' + safe(r.id) + '">'
    + '<div class="dateline"><span class="flag platform-' + safe(r.platform || 'web') + '">' + safe(r.platformLabel || r.platform) + '</span><small class="micro">' + safe(r.stamp) + (continued ? '　/　续页' : '') + '</small></div>'
    + '<h2>' + safe(r.title) + '</h2>'
    + '<p class="prose">' + safe(text) + '</p>'
    + (last ? '<blockquote class="topic-note">' + safe(people[view.role].name) + '的批注：' + safe(r.note) + '</blockquote>'
      + '<div class="meta">来源 · ' + safe(r.sourceTitle) + '（' + safe(sourceHost) + '）</div>'
      + (view.mirror ? '' : '<div class="actions topic-actions">' + mark('discuss', '拿去信笺聊聊', 'class="topic-discuss" title="用信封印章打开信笺"') + mark('open-source', '打开原文', 'class="topic-source" title="用邮戳打开原文"') + '</div>')
      + (view.canFeedback ? '<div class="actions">' + mark('feedback', '继续关注', 'data-choice="more"') + mark('feedback', '不感兴趣', 'data-choice="less"') + '</div>' : '')
      : '<small class="micro">接下页 →</small>')
    + '</article>';
}
function editorHTML(r) {
  return '<article class="entry"><span class="flag">原地纠正</span><h2>' + safe(r.title) + '</h2>'
    + '<textarea aria-label="纠正正文" id="correction">' + safe(editor.value) + '</textarea>'
    + '<div class="edit-count">' + editor.value.length + ' / 500</div>'
    + '<div class="error" role="alert"></div>'
    + '<div class="actions">' + mark('save', '保存纠正', 'class="primary"') + mark('cancel', '取消') + '</div></article>';
}
function measure() {
  const box = $('#recto'), w = box.clientWidth, h = box.clientHeight - parseFloat(getComputedStyle(box).paddingTop) - parseFloat(getComputedStyle(box).paddingBottom);
  if (w < 50 || h < 80) return;
  const probe = document.createElement('div');
  probe.style.cssText = 'position:absolute;visibility:hidden;pointer-events:none;width:' + w + 'px;top:0';
  box.append(probe);
  probe.innerHTML = indexHTML([], false);
  const heading = probe.querySelector('.index-head').offsetHeight + probe.querySelector('.section-label').offsetHeight + 20;
  probe.innerHTML = indexRow({ id: 'sample', title: '书页', verificationStatus: 'auto_noted' }, 2);
  indexSize = Math.max(1, Math.floor((h - heading - 25) / probe.firstElementChild.offsetHeight));
  records = all().filter(r => view.chapter !== 'memo' || view.filter === 'all' || r.verificationStatus === 'pending_sync');
  contents = [[]];
  const ordered = view.chapter === 'topics'
    ? [...new Set(records.map(r => r.platformLabel))].flatMap(src => records.filter(r => r.platformLabel === src))
    : records;
  for (const r of ordered) {
    const current = contents.at(-1);
    probe.innerHTML = indexHTML([...current, r]);
    if (current.length && (current.length >= indexSize || probe.offsetHeight > h)) contents.push([r]);
    else current.push(r);
  }
  indexSheets = contents.length;
  leaves = [];
  if (view.chapter === 'topics') records = ordered;
  const fits = html => { probe.innerHTML = html; return probe.offsetHeight <= h - 3; };
  for (const r of records) {
    let remaining = Array.from(r.body), part = 0;
    do {
      const final = fits(card(r, remaining.join(''), part, true));
      if (final) { leaves.push({ r, text: remaining.join(''), part, last: true }); break; }
      let lo = 0, hi = remaining.length;
      while (lo < hi) {
        const mid = Math.ceil((lo + hi) / 2);
        if (fits(card(r, remaining.slice(0, mid).join(''), part, false))) lo = mid; else hi = mid - 1;
      }
      if (!remaining.length) { leaves.push({ r, text: '', part, last: true }); break; }
      if (lo === 0) { leaves.push({ r, text: remaining.join(''), part, last: true, overflow: true }); break; }
      leaves.push({ r, text: remaining.splice(0, lo).join(''), part, last: false });
      part++;
    } while (true);
  }
  probe.remove();
}
function rowDot(r) {
  if (view.chapter === 'diary') return r.stickerId ? '✦' : '◇';
  if (view.chapter === 'memo') {
    if (r.verificationStatus === 'pending_sync') return '●';
    if (r.verificationStatus === 'user_corrected') return '✓';
    return '◇';
  }
  return '✧';
}
function indexRow(r, n) {
  const cls = r.verificationStatus === 'pending_sync' ? 'pending' : (r.verificationStatus || '');
  return '<button type="button" class="index-row ' + safe(cls) + '" data-open="' + safe(r.id) + '"><span class="dot">' + rowDot(r) + '</span><strong>' + safe(r.title) + '</strong><i></i><small>' + number(n) + '</small></button>';
}
function indexHTML(items, real = true) {
  const legend = view.chapter === 'diary'
    ? '✦ 含贴纸/插图　　◇ 图文日记'
    : view.chapter === 'memo'
      ? '✓ ' + people[view.role].address + '已纠正　　● 待同步至大脑　　◇ 自动备忘'
      : '✧ 每日巡检剪报 · 可直接拿去信笺聊聊';
  return '<div class="index-page"><span class="section-label">TABLE OF CONTENTS</span><div class="index-head"><h2>本章目录</h2><i>Index</i></div>'
    + items.map((r, i) => (view.chapter === 'topics' && r.platformLabel !== items[i - 1]?.platformLabel ? '<h3 class="source-group">' + safe(r.platformLabel) + '</h3>' : '') + indexRow(r, indexSheets * 2 + leaves.findIndex(l => l.r === r))).join('')
    + (real && !items.length ? '<p>这一章暂时没有符合筛选的条目。</p>' : '')
    + '<p class="index-key">' + safe(legend) + '</p></div>';
}
function overview() {
  const c = chapters[view.chapter], data = all();
  let stats;
  if (view.chapter === 'diary') {
    stats = [[data.length, '篇手记'], [data.filter(r => r.stickerId).length, '枚贴纸']];
  } else if (view.chapter === 'memo') {
    stats = [
      [data.length, '条备忘'],
      [data.filter(r => r.verificationStatus === 'user_corrected').length, '已纠正'],
      [data.filter(r => r.verificationStatus === 'pending_sync').length, '待同步']
    ];
  } else {
    stats = [[data.length, '份剪报'], [new Set(data.map(r => r.platformLabel)).size, '个来源']];
  }
  const filters = view.chapter === 'memo'
    ? '<div class="filters">' + [['all', '全部'], ['pending_sync', '待同步']].map(([f, lbl]) => mark('filter', lbl, 'data-value="' + f + '" aria-pressed="' + (view.filter === f) + '"')).join('') + '</div>'
    : '';
  const artwork = view.chapter === 'topics'
    ? '<img class="scrapbook-art" src="layers/journal-scrapbook-cards.png" alt="">'
    : '<span class="plate" aria-hidden="true">◇◇</span>';
  return '<div class="cover-page"><span class="section-label">CHAPTER　' + c.no + '</span>' + artwork + '<div class="titlegroup"><i class="latin">' + c.en + '</i><h1>' + c.title + '</h1></div><div class="stats">' + stats.map(([v, k]) => '<span><b>' + v + '</b>' + k + '</span>').join('') + '</div>' + filters + '</div>';
}
function atRecord(id) { const i = leaves.findIndex(l => l.r.id === id); return i < 0 ? 0 : indexSheets + Math.floor(i / 2); }
const lastSpread = () => indexSheets + Math.ceil(leaves.length / 2) - 1;
function paint(highlight) {
  view.spread = Math.max(0, Math.min(view.spread, lastSpread()));
  const c = chapters[view.chapter], person = people[view.role], idx = view.spread < indexSheets;
  $('#owner').textContent = person.name + '的手记' + (view.offline ? ' · 离线只读镜像' : '');
  $('.emblem').textContent = person.mark;
  $('#running').textContent = '卷 ' + c.no + '　/　' + c.name;
  [...$('#tabs').children].forEach(b => b.setAttribute('aria-current', String(view.chapter === b.dataset.chapter)));
  if (idx) {
    $('#verso').classList.remove('copy-overflow');
    $('#recto').classList.remove('copy-overflow');
    $('#verso').innerHTML = overview();
    $('#recto').innerHTML = indexHTML(contents[view.spread] || []);
  } else {
    const i = (view.spread - indexSheets) * 2;
    const remembered = leaves.slice(i, i + 2).find(l => l.r.id === highlight) || leaves[i];
    if (remembered) view.last[view.chapter] = [remembered.r.id, remembered.part];
    [$('#verso'), $('#recto')].forEach((side, n) => {
      const l = leaves[i + n];
      side.classList.toggle('copy-overflow', !!l?.overflow);
      side.innerHTML = !l
        ? '<div class="cover-page"><span class="section-label">本章完</span></div>'
        : (editor?.id === l.r.id && l.last ? editorHTML(l.r) : card(l.r, l.text, l.part, l.last));
      if (l?.r.id === highlight) side.firstElementChild.classList.add('glow');
    });
  }
  $('#leftNum').textContent = idx ? '目录　' + (view.spread + 1) + ' / ' + indexSheets : number(view.spread * 2);
  $('#rightNum').textContent = idx ? '索引　' + c.no : number(view.spread * 2 + 1);
  $('.prev').disabled = view.spread === 0;
  $('.next').disabled = view.spread === lastSpread();
  $('#ribbon').disabled = idx && !leaves.length;
  const shareBtn = $('#shareJournal');
  if (shareBtn) {
    shareBtn.disabled = idx;
    shareBtn.title = idx ? '翻到正文页即可分享匿名图' : '分享匿名图';
  }
}
function layout() { measure(); paint(); }
let pageTurnAnim = null;
function move(to, id) {
  const old = view.spread;
  const next = Math.max(0, Math.min(to, lastSpread()));
  const changed = next !== old;
  const forward = next >= old;
  const sheet = $('.turn-sheet');
  pageTurnAnim?.cancel();
  pageTurnAnim = null;
  if (changed && !StageHost.motion.matches && isBookOpen() && sheet) {
    const leafClone = (forward ? $('.leaf.right') : $('.leaf.left')).cloneNode(true);
    for (const node of [leafClone, ...leafClone.querySelectorAll('[id]')]) node.removeAttribute('id');
    sheet.replaceChildren(...leafClone.children);
  } else if (sheet) {
    sheet.replaceChildren();
  }
  view.spread = next;
  paint(id);
  if (changed) StageHost.propSound();
  const b = $('#book');
  b.classList.remove('turn-forward', 'turn-back');
  void b.offsetWidth;
  b.classList.add(forward ? 'turn-forward' : 'turn-back');
  if (changed && !StageHost.motion.matches && isBookOpen() && sheet) {
    pageTurnAnim = sheet.animate([
      { opacity: 0.96, transform: 'perspective(1400px) rotateY(0deg)' },
      { opacity: 0.85, transform: `perspective(1400px) rotateY(${forward ? -90 : 90}deg)`, offset: 0.55 },
      { opacity: 0, transform: `perspective(1400px) rotateY(${forward ? -155 : 155}deg)` }
    ], { duration: 260, easing: 'cubic-bezier(.25,.7,.3,1)' });
    pageTurnAnim.onfinish = pageTurnAnim.oncancel = () => {
      pageTurnAnim = null;
      sheet.replaceChildren();
      b.classList.remove('turn-forward', 'turn-back');
    };
  }
}
function turn(delta) { if (view.spread + delta < 0 || view.spread + delta > lastSpread()) return; guarded(() => move(view.spread + delta)); }
function route(ch, filter = 'all') {
  void StageTips.complete('journal.memo');
  const mapped = ch === 'memory' || ch === 'understanding' ? 'memo' : ch;
  view.chapter = Object.hasOwn(chapters, mapped) ? mapped : 'diary';
  view.filter = view.chapter === 'memo' ? filter : 'all';
  view.spread = 0;
  layout();
  move(0);
}
async function save() {
  if (!editor || composing || correctionBusy) return false;
  const r = all().find(x => x.id === editor.id), value = editor.value.trim();
  const error = !value ? '请填写纠正后的备忘内容。' : editor.value.length > 500 ? '正文超过 500 字。'
    : r?.version !== editor.version ? '条目已变化，请重新核对。' : '';
  if (error) { $('.error').textContent = error; return false; }
  return changeMemo(r, value);
}
async function changeMemo(r, correctedFact) {
  if (correctionBusy) return false;
  correctionBusy = true;
  try {
    const entries = await StageHost.call('journal.correct', { id: r.id, correctedFact });
    editor = null;
    applyEntries(entries);
    layout();
    if (correctedFact !== null) {
      const index = leaves.findLastIndex(leaf => leaf.r.id === r.id);
      if (index >= 0) {
        view.spread = indexSheets + Math.floor(index / 2);
        paint(r.id);
        const page = index % 2 ? $('#recto') : $('#verso');
        const seal = new Image();
        seal.className = 'wax-drop';
        seal.src = 'layers/journal-wax-seal.png';
        seal.alt = '';
        page.append(seal);
        seal.addEventListener('animationend', () => seal.remove(), { once: true });
      }
    }
    notice(correctedFact === null ? '已移出她的备忘' : '已保存纠正');
    return true;
  } catch { notice('未能保存，请重新核对这条备忘'); return false; }
  finally { correctionBusy = false; }
}
function dispatch(a, b) {
  const r = all().find(x => x.id === b.closest('[data-record]')?.dataset.record);
  if (a === 'delete' && r) guarded(() => {
    paint();
    ask('删除这条备忘？', r.body, [['确认删除', () => changeMemo(r, null)], ['取消']]);
  });
  if (a === 'edit' && r) guarded(() => {
    void StageTips.complete('journal.memo');
    const index = leaves.findLastIndex(leaf => leaf.r.id === r.id);
    if (index < 0) return;
    editor = { id: r.id, value: r.body, original: r.body, version: r.version };
    view.spread = indexSheets + Math.floor(index / 2);
    paint();
    $('#correction').focus();
  });
  if (a === 'save') save();
  if (a === 'cancel') guarded(() => paint());
  if (a === 'filter') guarded(() => route(view.chapter, b.dataset.value));
  if (a === 'discuss' && r) StageHost.call('journal.discuss', { id: r.id }).catch(() => notice('暂时无法打开信笺'));
  if (a === 'open-source' && r) StageHost.call('journal.source', { id: r.id }).catch(() => notice('原文链接不可用'));
}
const table = $('#table'), book = $('#book'), closedBook = $('#closed-book');
const isBookOpen = () => table.dataset.state === 'open';
let bookAnims = [], bookMotionGen = 0, bookRegionUntil = 0, bookTracking = false;
function trackBookRegions(ms) {
  StageHost.refreshRegions();
  if (StageHost.motion.matches) return;
  bookRegionUntil = Math.max(bookRegionUntil, performance.now() + ms);
  if (bookTracking) return;
  bookTracking = true;
  const step = now => {
    StageHost.refreshRegions();
    bookTracking = now < bookRegionUntil;
    if (bookTracking) requestAnimationFrame(step);
  };
  requestAnimationFrame(step);
}
function clearBookAnims() {
  for (const a of bookAnims) a.cancel();
  bookAnims = [];
}
function setBookOpen(open, animate = false) {
  const changed = open !== isBookOpen();
  const generation = ++bookMotionGen;
  clearBookAnims();
  const closedRect = closedBook.getBoundingClientRect();
  const bookRect = book.getBoundingClientRect();
  table.dataset.state = open ? 'open' : 'folded';
  book.inert = !open;
  closedBook.inert = open;
  StageTips.setHelpVisible(open);
  if (!open) StageTips.hideLocal();
  if (open) {
    reflow();
    if (typeof refreshJournal === 'function') void refreshJournal();
  }
  if (changed && animate) {
    StageHost.propSound();
    (open ? $('#tabs [aria-current=true]') : $('#open-book'))?.focus({ preventScroll: true });
    StageHost.call('prop.state', { state: table.dataset.state }).catch(() => notice('手记状态暂未同步'));
    if (open) void StageTips.trigger('journal.memo');
  }
  if (changed && animate && !StageHost.motion.matches && closedRect.width > 0 && bookRect.width > 0) {
    table.dataset.motion = open ? 'opening' : 'closing';
    const base = book.style.transform === 'none' ? '' : 'translate(-50%, -50%) ';
    const sx = (closedRect.width * 2) / bookRect.width;
    const sy = closedRect.height / bookRect.height;
    const dx = closedRect.left - (bookRect.left + bookRect.width / 2);
    const dy = (closedRect.top + closedRect.height / 2) - (bookRect.top + bookRect.height / 2);
    const flippedTransform = `${base}translate(${dx}px, ${dy}px) scale(${sx}, ${sy})`;
    const hinge = $('#book-hinge');
    const sheets = $('.sheets');
    const shell = $('.book-shell');
    const tabs = [...document.querySelectorAll('#tabs button')];
    const ribbon = $('#ribbon');
    if (open) {
      bookAnims.push(
        closedBook.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 100, easing: 'ease-out', fill: 'both' }),
        book.animate([
          { transform: flippedTransform },
          { transform: `${base}none`.trim() || 'none' }
        ], { duration: 360, easing: 'cubic-bezier(.22,1,.36,1)', fill: 'both' }),
        hinge.animate([
          { transform: 'perspective(1200px) rotateY(176deg)', opacity: 1 },
          { transform: 'perspective(1200px) rotateY(88deg)', opacity: 1, offset: 0.45 },
          { transform: 'perspective(1200px) rotateY(0deg)', opacity: 0 }
        ], { duration: 360, easing: 'cubic-bezier(.3,.62,.3,1)', fill: 'both' }),
        sheets.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 220, delay: 130, easing: 'ease-out', fill: 'both' }),
        shell.animate([{ opacity: 0.4 }, { opacity: 1 }], { duration: 200, delay: 100, easing: 'ease-out', fill: 'both' })
      );
      [...tabs, ribbon].forEach((node, index) => {
        bookAnims.push(node.animate([
          { transform: 'translateX(-12px)', opacity: 0 },
          { transform: 'none', opacity: 1 }
        ], { duration: 170, delay: 190 + index * 35, easing: 'cubic-bezier(.24,1.25,.45,1)', fill: 'both' }));
      });
    } else {
      [...tabs, ribbon].forEach((node, index) => {
        bookAnims.push(node.animate([
          { transform: 'none', opacity: 1 },
          { transform: 'translateX(-12px)', opacity: 0 }
        ], { duration: 120, delay: index * 18, easing: 'ease-in', fill: 'both' }));
      });
      bookAnims.push(
        sheets.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 150, easing: 'ease-in', fill: 'both' }),
        shell.animate([{ opacity: 1 }, { opacity: 0.3 }], { duration: 220, delay: 60, easing: 'ease-in', fill: 'both' }),
        book.animate([
          { transform: `${base}none`.trim() || 'none' },
          { transform: flippedTransform }
        ], { duration: 350, delay: 30, easing: 'cubic-bezier(.4,0,.2,1)', fill: 'both' }),
        hinge.animate([
          { transform: 'perspective(1200px) rotateY(0deg)', opacity: 0 },
          { transform: 'perspective(1200px) rotateY(88deg)', opacity: 1, offset: 0.45 },
          { transform: 'perspective(1200px) rotateY(176deg)', opacity: 1 }
        ], { duration: 350, delay: 30, easing: 'cubic-bezier(.3,.62,.3,1)', fill: 'both' }),
        closedBook.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 110, delay: 270, easing: 'ease-out', fill: 'both' })
      );
    }
    trackBookRegions(400);
    Promise.allSettled(bookAnims.map(a => a.finished)).then(() => {
      if (generation !== bookMotionGen) return;
      clearBookAnims();
      delete table.dataset.motion;
      StageHost.refreshRegions();
    });
    return;
  }
  delete table.dataset.motion;
  StageHost.refreshRegions();
}
function closeBook() { guarded(() => setBookOpen(false, true)); }
function setTheme(t) {
  document.documentElement.dataset.theme = t;
  StageTips.applyTheme(t);
}
function place(x, y, w, h) {
  const maxW = Math.max(230, innerWidth - 54), maxH = Math.max(210, innerHeight - 41);
  w = Math.min(maxW, Math.max(Math.min(560, maxW), w)); h = Math.min(maxH, Math.max(Math.min(385, maxH), h));
  Object.assign($('#book').style, { transform: 'none', width: w + 'px', height: h + 'px', left: Math.max(0, Math.min(innerWidth - w - 45, x)) + 'px', top: Math.max(0, Math.min(innerHeight - h - 34, y)) + 'px' });
}
Object.keys(chapters).forEach(id => {
  const b = document.createElement('button');
  b.type = 'button';
  b.innerHTML = '<span>' + chapters[id].name + '</span>';
  b.setAttribute('aria-label', chapters[id].title);
  b.dataset.chapter = id;
  b.onclick = () => guarded(() => route(id));
  $('#tabs').append(b);
});
for (const catchButton of document.querySelectorAll('.cover-edge,.spine-catch')) catchButton.onclick = closeBook;
const openingEdge = $('#open-book');
openingEdge.onclick = () => setBookOpen(true, true);
let openingX;
openingEdge.onpointerdown = event => {
  if (event.button !== 0) return;
  openingX = event.clientX;
  openingEdge.setPointerCapture(event.pointerId);
};
openingEdge.onpointerup = event => {
  if (openingX - event.clientX > 20) setBookOpen(true, true);
  openingX = undefined;
};
openingEdge.onlostpointercapture = () => { openingX = undefined; };
let stowingBook = false;
async function stowBook() {
  if (isBookOpen() || stowingBook) return;
  StageTips.setHelpVisible(false);
  StageTips.hideLocal();
  stowingBook = true;
  try { await StageHost.call('prop.stow'); }
  catch { notice('手记未能收回'); }
  finally { stowingBook = false; }
}
$('#stow-book').ondblclick = stowBook;
$('#stow-book').onclick = event => { if (event.detail === 0) stowBook(); };
closedBook.addEventListener('dblclick', event => { if (!event.target.closest('#open-book')) stowBook(); });
$('#ribbon').onclick = () => guarded(() => {
  const old = view.last[view.chapter] || [];
  const n = leaves.findIndex(l => l.r.id === old[0] && l.part === old[1]);
  move(view.spread >= indexSheets ? 0 : indexSheets + Math.floor(Math.max(0, n) / 2));
});
document.addEventListener('click', e => {
  const b = e.target.closest('button'); if (!b) return;
  if (b.dataset.action === 'feedback') {
    const id = b.closest('[data-record]')?.dataset.record;
    if (id && view.canFeedback && !b.disabled) {
      const choices = b.parentElement.querySelectorAll('button');
      choices.forEach(item => { item.disabled = true; });
      const choice = b.dataset.choice;
      StageHost.call('journal.topic.feedback', { id, choice })
        .then(() => {
          choices.forEach(item => item.setAttribute('aria-pressed', String(item === b)));
          notice(choice === 'more' ? '已记下，会优先留意相关话题' : '已记下，会避开这类话题');
        }, () => notice('反馈暂时无法保存'))
        .finally(() => choices.forEach(item => { item.disabled = false; }));
    }
    return;
  }
  if (b.dataset.open) { guarded(() => move(atRecord(b.dataset.open), b.dataset.open)); return; }
  if (b.dataset.action) dispatch(b.dataset.action, b);
});
$('#shareJournal').onclick = async () => {
  try {
    const ids = new Set(Array.from(book.querySelectorAll('.copy [data-record]')).map(entry => entry.dataset.record));
    const result = await StageHost.call('share.page', { entries: ids.size }, null);
    if (result.saved) notice('已保存匿名分享图');
  } catch { notice('分享图未能保存'); }
};
document.addEventListener('input', e => {
  if (e.target.id === 'correction' && editor) {
    editor.value = e.target.value;
    $('.edit-count').textContent = editor.value.length + ' / 500';
    $('.error').textContent = '';
  }
});
document.addEventListener('compositionstart', () => composing = true);
document.addEventListener('compositionend', () => composing = false);
document.addEventListener('keydown', e => {
  if (e.isComposing || composing || e.keyCode === 229 || $('#confirm').open || !isBookOpen()) return;
  if (e.key === 'Escape') { e.preventDefault(); if (editor) guarded(() => paint()); else closeBook(); return; }
  if (e.target.matches('textarea,input,select')) return;
  const n = { PageDown: 1, PageUp: -1, ArrowRight: 1, ArrowLeft: -1 }[e.key];
  if (n && (e.key.startsWith('Page') || e.target.matches('.edge,#ribbon'))) { e.preventDefault(); turn(n); }
});
let wheelAt = 0;
$('#book').addEventListener('wheel', e => {
  if (e.target.closest('textarea') || !e.deltaY || e.ctrlKey) return;
  e.preventDefault();
  if (Date.now() - wheelAt < 330) return;
  wheelAt = Date.now();
  turn(Math.sign(e.deltaY));
}, { passive: false });
for (const [el, dir] of [[$('.prev'), -1], [$('.next'), 1]]) {
  let start, suppress = false;
  el.onpointerdown = e => { start = e.clientX; el.setPointerCapture(e.pointerId); };
  el.onpointerup = e => { if (start === undefined) return; const dx = e.clientX - start; start = undefined; if (Math.abs(dx) > 10) { suppress = true; if (dx * dir < -25) turn(dir); setTimeout(() => suppress = false, 0); } };
  el.onpointercancel = () => start = undefined;
  el.onclick = () => { if (!suppress) turn(dir); };
}
let gesture = null, jMoveRaf = 0, jPendingDx = 0, jPendingDy = 0;
table.addEventListener('pointerdown', e => {
  if (e.button !== 0) return;
  const isSize = e.target.id === 'size';
  const dragSurface = (e.target.closest('#closed-book') && !e.target.closest('#open-book,#stow-book')) ||
    e.target === book || (e.target.closest('.leaf > header') && !e.target.closest('button'));
  if (!isSize && !dragSurface) return;
  gesture = { x: e.clientX, y: e.clientY, sx: e.screenX, sy: e.screenY, r: book.getBoundingClientRect(), size: isSize };
  e.target.setPointerCapture(e.pointerId);
});
table.addEventListener('pointermove', e => {
  if (!gesture) return;
  if (!gesture.size) {
    if (e.screenX === gesture.sx && e.screenY === gesture.sy) return;
    gesture.moved = true;
    jPendingDx += e.screenX - gesture.sx;
    jPendingDy += e.screenY - gesture.sy;
    gesture.sx = e.screenX;
    gesture.sy = e.screenY;
    if (!jMoveRaf) {
      jMoveRaf = requestAnimationFrame(() => {
        jMoveRaf = 0;
        const dx = jPendingDx, dy = jPendingDy;
        jPendingDx = jPendingDy = 0;
        if (dx || dy) StageHost.call('window.move', { dx, dy }).catch(() => {});
      });
    }
    return;
  }
  const { x, y, r } = gesture;
  place(r.x, r.y, r.width + e.clientX - x, r.height + e.clientY - y);
});
function endBookDrag(event) {
  const moved = gesture?.moved;
  gesture = null;
  if (!moved) return;
  if (jPendingDx || jPendingDy) {
    const dx = jPendingDx, dy = jPendingDy;
    jPendingDx = jPendingDy = 0;
    StageHost.call('window.move', { dx, dy }).catch(() => {});
  }
  StageHost.call('window.drop', { cancelled: event.type !== 'pointerup' }).catch(() => {});
}
table.addEventListener('pointerup', endBookDrag);
table.addEventListener('pointercancel', endBookDrag);
table.addEventListener('lostpointercapture', endBookDrag);
$('#size').onkeydown = e => { const d = { ArrowLeft: [-16, 0], ArrowRight: [16, 0], ArrowUp: [0, -16], ArrowDown: [0, 16] }[e.key]; if (d) { e.preventDefault(); const r = $('#book').getBoundingClientRect(); place(r.x, r.y, r.width + d[0], r.height + d[1]); } };
function reflow() {
  if (!isBookOpen() || composing) return;
  const anchor = leaves[(view.spread - indexSheets) * 2];
  measure();
  if (editor) { const i = leaves.findIndex(l => l.r.id === editor.id && l.last); if (i >= 0) view.spread = indexSheets + Math.floor(i / 2); }
  else if (anchor) { let i = leaves.findIndex(l => l.r.id === anchor.r.id && l.part === anchor.part); view.spread = i < 0 ? atRecord(anchor.r.id) : indexSheets + Math.floor(i / 2); }
  paint();
}
new ResizeObserver(() => { cancelAnimationFrame(frameTick); frameTick = requestAnimationFrame(reflow); }).observe(book);
addEventListener('resize', () => { if ($('#book').style.width) { const r = $('#book').getBoundingClientRect(); place(r.x, r.y, r.width, r.height); } });
setTheme(new URLSearchParams(location.search).get('theme') === 'dark' ? 'dark' : 'light');
StageTips.init({
  helpTips: ['journal.memo'],
  helpAnchor: '.sheets',
  helpCorner: 'bottom-left',
  helpOffset: [14, 12],
  tipAnchor: '.sheets',
  tipPlacement: 'top-inside-left'
});
layout();
