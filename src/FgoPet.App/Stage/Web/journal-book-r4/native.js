'use strict';
let journalRole, refreshVersion = 0;
const mirrorSelect = $('#journalMirror');
mirrorSelect.addEventListener('change', () => {
  const backend = mirrorSelect.value;
  guarded(() => {
    view.mirror = backend;
    view.last = {};
    view.spread = 0;
    refreshJournal();
  });
  mirrorSelect.value = view.mirror || '';
});
function applyEntries(entries) {
  const collection = { memo: [], topics: [] };
  for (const item of entries || []) {
    if (!Object.hasOwn(collection, item.chapter)) continue;
    const date = new Date(item.updatedAtUtc || item.createdAtUtc);
    const src = item.source && typeof item.source === 'object' ? item.source : null;
    collection[item.chapter].push({
      id: item.id, title: item.title || '手记', body: item.bodyMarkdown || '',
      stamp: Number.isFinite(+date) ? date.toLocaleDateString('zh-CN') : '',
      version: item.updatedAtUtc || item.createdAtUtc,
      verificationStatus: item.verificationStatus || 'auto',
      originalClaim: item.originalClaim, source: item.sourceLabel || src?.label || '角色手记',
      note: item.annotation || item.note || '', platform: item.platform || src?.platform || 'web',
      platformLabel: item.platform || src?.platform || '网页',
      sourceTitle: item.sourceTitle || src?.title || item.title, url: item.sourceUrl || item.url || src?.url
    });
  }
  library.set(view.role, collection);
}
async function refreshJournal() {
  const version = ++refreshVersion;
  try {
    const state = await StageHost.call('stage.state');
    const names = { hermes: 'Hermes', dsh: 'DSH', legacy: '旧版' };
    const choices = (state.mirrorBackends || []).filter(name => Object.hasOwn(names, name));
    const backend = journalRole === state.roleId && choices.includes(view.mirror) ? view.mirror : '';
    const entries = await StageHost.call('journal.read', backend ? { backend } : {});
    if (version !== refreshVersion || correctionBusy) return;
    if (journalRole !== state.roleId) {
      journalRole = state.roleId;
      editor = null;
      view.last = {};
      view.spread = 0;
    }
    people.active.name = state.roleName;
    people.active.address = state.profile.identityOverlay.userNickname || '你';
    view.mirror = backend;
    view.offline = !!backend || !state.adapter;
    view.canFeedback = !backend && state.adapter?.harnessKind === 'hermes';
    if (mirrorSelect.options.length !== choices.length + 1 ||
        choices.some((name, i) => mirrorSelect.options[i + 1]?.value !== name))
      mirrorSelect.replaceChildren(new Option('当前手记', ''), ...choices.map(name => new Option(names[name] + ' · 只读', name)));
    mirrorSelect.value = backend;
    mirrorSelect.hidden = !choices.length;
    applyEntries(entries);
    if (!editor && !composing) layout();
    if (state.preferences?.theme) StageHost.applyTheme(state.preferences.theme);
    if (Array.isArray(state.preferences?.seenTips)) StageTips.syncSeen(state.preferences.seenTips);
  } catch { notice('手记暂时不可用'); }
}
// Only a displayed clipping counts as read. The index and historical mirrors do not.
const acknowledged = new Map();
function acknowledgeTopics() {
  if (!StageHost.visible || document.hidden || !isBookOpen() || view.mirror || view.chapter !== 'topics') return;
  for (const node of document.querySelectorAll('#book .topic-entry[data-record]')) {
    const row = all().find(r => r.id === node.dataset.record);
    if (!row || acknowledged.get(row.id) === row.version) continue;
    acknowledged.set(row.id, row.version);
    StageHost.call('journal.seen', {id:row.id, version:row.version}).catch(() => acknowledged.delete(row.id));
  }
}
new MutationObserver(() => requestAnimationFrame(acknowledgeTopics))
  .observe($('#book'), {subtree:true, childList:true});
StageHost.on('journal.open', event => guarded(() => {
  setBookOpen(true);
  route(event.chapter);
}));
StageHost.on('prop.open', event => {
  const open = event.initialState === 'open';
  setBookOpen(open);
  void refreshJournal().then(() => {
    if (open && view.chapter === 'memo') void StageTips.trigger('journal.memo');
  });
});
StageHost.on('prop.fold', () => {
  if (isBookOpen() && !$('#confirm').open && !editor && !correctionBusy) setBookOpen(false, true);
});
StageHost.on('prop.visibility', event => {
  if (event?.visible !== false && isBookOpen() && !editor) void refreshJournal();
});
StageHost.on('stage.changed', () => refreshJournal());
StageHost.ready(['#book:not([inert]) .book-shell', '#book:not([inert]) .sheets', '#book:not([inert]) #tabs',
  '#book:not([inert]) #ribbon', '#closed-book:not([inert])', 'dialog[open]']);
refreshJournal();
setInterval(() => { if (StageHost.visible && !document.hidden && isBookOpen() && !editor) refreshJournal(); }, 4000);
