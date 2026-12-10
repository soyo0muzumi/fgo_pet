'use strict';
let saved = defaults(), page = 'MashProfile', nickDraft = '', saving = false, openingSettings = false;
const view = { pack: null, packQuery: '', guide: null, adapter: null, endpointReady: false, lastCheck: null, revision: 0, seenTips: [] };
const activePack = () => saved.MashProfile.packs.find(pack => pack.id === saved.MashProfile.active);
const activeName = () => activePack()?.name || '未激活';
const dirty = () => nickDraft !== saved.MashProfile.nickname;
const groupIndex = () => groups.findIndex(group => group[2].includes(page));
function footer() {
  const index = groupIndex();
  $('.paper-foot').innerHTML = '<span id="foot-status" role="status">' +
    (dirty() ? '称呼草稿未写入' : esc(groups[index][0])) + '</span><span class="folio-no">Folio　0' + (index + 1) + ' / 05</span>';
}
function refresh(keep = true) {
  const roll = $('.roll'), scroll = keep ? roll.scrollTop : 0, index = groupIndex();
  const details = keep ? $$('details[open]', roll).map(detail => detail.id) : [];
  $('#frame').dataset.page = page;
  for (const tab of $$('.tabrail .tab')) tab.setAttribute('aria-pressed', String(Number(tab.dataset.i) === index));
  $('#heading').innerHTML = '<h1>' + esc(catalog[page][0]) + '</h1><span class="en">' + esc(groups[index][1]) + '</span>';
  $('#content').innerHTML = '<div class="page-lead"><p class="desc">' + esc(catalog[page][1]) + '</p></div>' + pages[page](saved[page]);
  details.forEach(id => { if (document.getElementById(id)) document.getElementById(id).open = true; });
  roll.scrollTo({ top: scroll, behavior: 'instant' });
  footer();
  Desk.folds();
}
async function hostState(scan = false) {
  const state = await StageHost.call('stage.state');
  if (scan || !saved.MashProfile.packs.length) {
    const packs = await StageHost.call('settings.pack.list');
    saved.MashProfile.packs = packs.map(pack => {
      const idx = pack.appearances.findIndex(a =>
        a.id === state.appearanceId && (!state.packageVersion || a.version === state.packageVersion));
      return { ...pack, name: pack.name || pack.id, selected: Math.max(0, idx) };
    });
  }
  const wasDirty = dirty(), profile = state.profile, meta = profile.relationshipState;
  const [start = '', end = ''] = (profile.proactivePreferences.quietHoursLocal[0] || '').split('-');
  view.revision = profile.revision;
  if (view.adapter?.adapterName !== state.adapter?.adapterName || view.adapter?.tier !== state.adapter?.tier) view.lastCheck = null;
  view.adapter = state.adapter;
  view.bundledHermes = state.bundledHermesAvailable === true;
  saved.Connection.mode = state.preferences.backendMode || "auto";
  view.endpointReady = state.endpointReady;
  view.seenTips = Array.isArray(state.preferences?.seenTips) ? state.preferences.seenTips : [];
  Object.assign(saved.MashProfile, {
    active: state.appearanceId ? state.roleId : null,
    activeVersion: state.packageVersion || '',
    nickname: profile.identityOverlay.userNickname || '',
    scale: state.preferences.scale + '%', voiceEnabled: state.preferences.voiceEnabled,
    voiceVolume: Math.round(state.speech.volume * 100), proactiveMode: profile.proactivePreferences.mode,
    quietStart: start, quietEnd: end,
    profileMeta: { ...meta, bondedDate: meta.bondedSinceUtc?.slice(0, 10) || '—',
      confirmedPreferences: profile.confirmedPreferences, memoryCorrections: profile.memoryCorrections }
  });
  Object.assign(saved.WindowSenses, state.preferences, { muteAll: state.speech.doNotDisturb });
  saved.Theme.mode = state.preferences.theme;
  Desk.setTheme(saved.Theme.mode, false);
  if (!wasDirty) nickDraft = saved.MashProfile.nickname;
}
function errorText(error) {
  return ({ ROLE_SWITCH_BLOCKED: '角色忙碌或外观不可用', PROFILE_CONFLICT: '档案已变化，请重新核对',
    PACK_ALREADY_INSTALLED: '该版本角色包已安装，无需重复导入', PACK_INSTALL_FAILED: '角色包未通过安装校验', LINK_UNAVAILABLE: '当前适配器未提供有效入口' })[error.message] || '操作暂未完成';
}
async function saveNickname() {
  if (saving) return false;
  saving = true;
  try {
    await StageHost.call('settings.profile', { nickname: nickDraft, expectedRevision: view.revision });
    saved.MashProfile.nickname = nickDraft = nickDraft.trim();
    await hostState();
    refresh();
    Desk.notice('称呼已写入');
    return true;
  } catch (error) { Desk.notice(errorText(error)); return false; }
  finally { saving = false; }
}
function leave(next) {
  if (!dirty()) { next(); return; }
  Desk.dialog('保存称呼草稿？', '<p>写好后再离开，或放弃修改。</p>', [
    ['保存修改', () => saveNickname().then(ok => { if (ok) next(); }), 'primary'],
    ['放弃修改', () => { nickDraft = saved.MashProfile.nickname; next(); }, 'danger'], ['留在此页']
  ], 2);
}
async function update(type, payload, scan = false) {
  try { await StageHost.call(type, payload); await hostState(scan); refresh(); return true; }
  catch (error) { Desk.notice(errorText(error)); return false; }
}
function actions(name, button) {
  if (name === 'route' || name === 'guide' || name === 'all-guides') {
    const nextPage = name === 'route' ? button.dataset.page : 'Guiding';
    const nextGuide = name === 'guide' ? button.dataset.guide : null;
    if (nextPage === page && nextGuide === view.guide) return;
    leave(() => {
      page = nextPage;
      view.guide = nextGuide;
      refresh(false);
      Desk.turn();
      if (!button.isConnected) $('.tabrail [data-page=Guiding]').focus({ preventScroll: true });
    });
    return;
  }
  if (name === 'save-nick') { saveNickname(); return; }
  if (name === 'choose') {
    const field = button.dataset.fieldName, value = button.dataset.value;
    if (field === 'proactiveMode') update('settings.profile', { proactiveMode: value, expectedRevision: view.revision });
    else update('settings.preferences', { [field]: field === 'scale' ? parseInt(value, 10) : value });
    return;
  }
  if (name === 'toggle') {
    const field = button.dataset.name, value = !saved[page][field];
    update('settings.preferences', { [field]: value });
    return;
  }
  if (name === 'pack') { view.pack = view.pack === button.dataset.id ? null : button.dataset.id; refresh(); return; }
  if (name === 'scan') { hostState(true).then(() => refresh(), error => Desk.notice(errorText(error))); return; }
  if (name === 'import-pack') { update('settings.pack.import', {}, true); return; }
  if (name === 'activate') {
    const pack = saved.MashProfile.packs.find(p => p.id === view.pack), appearance = pack?.appearances[pack.selected];
    if (appearance) leave(() => update('settings.pack.activate', { id: pack.id, appearanceId: appearance.id, version: appearance.version }, true));
    return;
  }
  if (name === 'export-profile') { StageHost.call('settings.profile.export').catch(error => Desk.notice(errorText(error))); return; }
  if (name === 'copy-dsh-patrol') {
    navigator.clipboard.writeText('patrol:\n  topics:\n    - "本地周末展览"\n')
      .then(() => Desk.notice('配置示例已复制'), () => Desk.notice('无法复制。可在 DSH 的巡检设置中填写话题。'));
    return;
  }
  if (name === 'journal') { StageHost.call('drawer.open', { kind: 'journal', chapter: button.dataset.chapter }).catch(error => Desk.notice(errorText(error))); return; }
  if (name === 'open-settings-url' || name === 'open-workbench-url') {
    if (openingSettings) return;
    openingSettings = true;
    Desk.notice('正在打开后台配置页，首次启动可能需要稍候…');
    StageHost.call('settings.link', { id: name === 'open-settings-url' ? 'settings' : 'workbench' }, 125000)
      .catch(error => Desk.notice(errorText(error)))
      .finally(() => { openingSettings = false; });
    return;
  }
  if (name === 'self-check') hostState().then(() => {
    view.lastCheck = { time: new Date().toLocaleTimeString('zh-CN'), summary: view.adapter ? '已核对协商能力' : '未连接' };
    refresh();
  }, error => Desk.notice(errorText(error)));
  if (name === 'reset-tips') {
    StageHost.call('tips.reset').then(result => {
      view.seenTips = Array.isArray(result?.seenTips) ? result.seenTips : [];
      refresh();
      Desk.notice('新手提示已重置，再次打开道具时会重新显示');
    }, error => Desk.notice(errorText(error)));
  }
}
Desk.mount({
  name: '活页档案夹', w: 718, h: 720, tail: 96, top: 16,
  closed: `<div id="closed-folio" class="grip" aria-label="已合盖的活页档案夹">
    <img src="layers/settings-preview.png" alt="" draggable="false">
    <button id="mini-clasp" class="foil-hit" type="button" aria-label="拨开黄铜按扣，双击收纳"
      title="拨开黄铜按扣 · 双击收纳"></button>
  </div>`,
  hardware: `<div class="spine grip"></div>
    <div class="rings" aria-hidden="true">${'<i class="ring"></i>'.repeat(5)}</div>
    ${['a', 'b', 'c', 'd'].map(k => '<i class="corner ' + k + '"></i>').join('')}
    <button id="folio-spine" class="foil-hit" type="button" aria-label="扣合档案夹留在桌面" title="扣合留在桌面"><span></span></button>
    <button id="folio-clasp" class="foil-hit" type="button" aria-label="扣合活页档案夹" title="扣合留在桌面">
      <img src="layers/settings-clasp.png" alt="" draggable="false">
    </button>`,
  action: actions
});
const desk = $('#desk'), frame = $('#frame'), closed = $('#closed-folio'), miniClasp = $('#mini-clasp');
const reducedMotion = StageHost.motion;
const isFolioOpen = () => desk.dataset.state === 'open';
$('.tabrail').innerHTML = groups.map(([label, , ids], i) =>
  `<button type="button" class="tab" data-act="route" data-i="${i}" data-page="${ids[0]}" title="${label}">${esc(label)}</button>`).join('');
let claspTimer, stowing = false;
function setFolioOpen(open, animate = false) {
  clearTimeout(claspTimer);
  const changed = open !== isFolioOpen();
  desk.dataset.state = open ? 'open' : 'folded';
  frame.inert = !open;
  closed.inert = open;
  if (changed && animate) {
    if (!reducedMotion.matches) desk.dataset.motion = open ? 'opening' : 'closing';
    else delete desk.dataset.motion;
    (open ? $('.tabrail [aria-pressed=true]') : miniClasp)?.focus({ preventScroll: true });
    StageHost.call('prop.state', { state: desk.dataset.state }).catch(error => Desk.notice(errorText(error)));
  } else if (!animate) delete desk.dataset.motion;
  StageHost.refreshRegions();
}
frame.addEventListener('animationend', event => {
  if (event.target === frame) {
    delete desk.dataset.motion;
    StageHost.refreshRegions();
  }
});
function foldFolio() {
  if (!isFolioOpen() || $('dialog').open) return;
  leave(() => { refresh(); setFolioOpen(false, true); });
}
$('#folio-clasp').onclick = foldFolio;
$('#folio-spine').onclick = foldFolio;
let claspX;
miniClasp.onpointerdown = event => {
  if (event.button !== 0) return;
  claspX = event.clientX;
  miniClasp.setPointerCapture(event.pointerId);
};
miniClasp.onpointerup = event => {
  if (Math.abs(claspX - event.clientX) > 16 && !stowing) setFolioOpen(true, true);
  claspX = undefined;
};
miniClasp.onlostpointercapture = () => { claspX = undefined; };
miniClasp.onclick = event => {
  if (isFolioOpen() || stowing || event.detail > 1) return;
  if (!event.detail) setFolioOpen(true, true);
  else claspTimer = setTimeout(() => setFolioOpen(true, true), 260);
};
async function stowFolio() {
  clearTimeout(claspTimer);
  if (isFolioOpen() || stowing) return;
  stowing = true;
  try { await StageHost.call('prop.stow'); }
  catch (error) { Desk.notice(errorText(error)); }
  finally { stowing = false; }
}
miniClasp.ondblclick = stowFolio;
closed.ondblclick = stowFolio;
miniClasp.onkeydown = event => {
  if (event.key === 'Delete') { event.preventDefault(); stowFolio(); }
};
document.addEventListener('keydown', event => {
  if (event.key !== 'Escape' || event.isComposing || $('dialog').open || !isFolioOpen()) return;
  event.preventDefault();
  foldFolio();
});
document.addEventListener('input', event => {
  const control = event.target;
  if (control.id === 'pack-filter') { view.packQuery = control.value; $('#packs').innerHTML = packsHTML(saved.MashProfile); }
  if (control.dataset.nick === 'role') { nickDraft = control.value; footer(); }
  if (control.id === 'voice-volume') control.nextElementSibling.textContent = control.value + '%';
});
document.addEventListener('change', event => {
  const control = event.target;
  if (control.id === 'voice-volume') update('settings.preferences', { voiceVolume: Number(control.value) });
  if (control.type === 'time') {
    const start = $("input[data-field='quietStart']").value, end = $("input[data-field='quietEnd']").value;
    if ((!start && !end) || (start && end)) update('settings.profile', { quietStart: start, quietEnd: end, expectedRevision: view.revision });
  }
  if (control.dataset.field === 'variant') {
    const pack = saved.MashProfile.packs.find(item => item.id === view.pack);
    if (pack) pack.selected = Number(control.value);
  }
});
function reload(scan = false) {
  hostState(scan).then(() => refresh(), error => Desk.notice(errorText(error)));
}
StageHost.on('prop.open', event => {
  setFolioOpen(event.initialState === 'open');
  reload(true);
});
StageHost.on('settings.openConnection', () => { page = 'Connection'; refresh(false); });
StageHost.on('stage.changed', () => reload());
StageHost.on('tips.state', event => {
  view.seenTips = Array.isArray(event?.seenTips) ? event.seenTips : [];
  if (page === 'Guiding') refresh();
});
StageHost.ready(['#frame:not([inert])', '#frame:not([inert]) .tabrail .tab',
  '#frame:not([inert]) #folio-clasp', '#closed-folio:not([inert])', 'dialog[open]']);
refresh();
reload();
