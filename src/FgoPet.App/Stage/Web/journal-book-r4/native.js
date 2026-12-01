'use strict';
let journalRole, refreshVersion = 0;
function applyEntries(entries) {
  const collection = { diary: [], memo: [], topics: [] };
  for (const item of entries || []) {
    if (!Object.hasOwn(collection, item.chapter)) continue;
    const date = new Date(item.updatedAtUtc || item.createdAtUtc);
    const src = item.source && typeof item.source === 'object' ? item.source : null;
    collection[item.chapter].push({
      id: item.id, title: item.title || '手记', body: item.bodyMarkdown || '',
      stamp: Number.isFinite(+date) ? date.toLocaleDateString('zh-CN') : '',
      version: item.updatedAtUtc || item.createdAtUtc,
      mood: item.mood || '', stickerId: item.stickerId, verificationStatus: item.verificationStatus || 'auto',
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
    const [state, entries] = await Promise.all([StageHost.call('stage.state'), StageHost.call('journal.read')]);
    if (version !== refreshVersion || correctionBusy) return;
    if (journalRole !== state.roleId) {
      journalRole = state.roleId;
      editor = null;
      view.last = {};
      view.spread = 0;
      for (const id of Object.keys(stickers)) delete stickers[id];
    }
    people.active.name = state.roleName;
    people.active.address = state.profile.identityOverlay.userNickname || '你';
    view.offline = !state.adapter;
    applyEntries(entries);
    if (!editor && !composing) layout();
    if (state.preferences.theme) setTheme(state.preferences.theme === 'dark' ? 'dark' : 'light');
    const role = journalRole;
    for (const sticker of state.stickers || []) {
      if (Object.hasOwn(stickers, sticker.id)) continue;
      stickers[sticker.id] = { label: sticker.label };
      StageHost.call('sticker.read', { id: sticker.id }).then(src => {
        if (role !== journalRole || !stickers[sticker.id]) return;
        stickers[sticker.id].src = src;
        if (!editor && isBookOpen()) layout();
      }).catch(() => {});
    }
  } catch { notice('手记暂时不可用'); }
}
StageHost.on('journal.open', event => guarded(() => {
  setBookOpen(true);
  route(event.chapter);
}));
StageHost.on('prop.open', event => {
  setBookOpen(event.initialState === 'open');
  refreshJournal();
});
StageHost.on('stage.changed', () => refreshJournal());
StageHost.ready(['#book:not([inert]) .book-shell', '#book:not([inert]) .sheets', '#book:not([inert]) #tabs',
  '#book:not([inert]) #ribbon', '#closed-book:not([inert])', 'dialog[open]']);
refreshJournal();
setInterval(() => { if (!document.hidden && isBookOpen() && !editor) refreshJournal(); }, 4000);
