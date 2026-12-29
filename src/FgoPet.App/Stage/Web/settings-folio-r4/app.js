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
  const hasOutfits = page === 'MashProfile' && activePack()?.outfits?.length;
  $('#content').innerHTML = '<div class="page-lead"><p class="desc">' + (hasOutfits ? '衣装、' : '') + esc(catalog[page][1]) + '</p></div>' + pages[page](saved[page]);
  details.forEach(id => { if (document.getElementById(id)) document.getElementById(id).open = true; });
  roll.scrollTo({ top: scroll, behavior: 'instant' });
  footer();
  Desk.folds();
}
let stateRequest = 0;
async function hostState(scan = false) {
  // Read the selection after the photos. A menu switch can finish during the scan.
  if (scan || !saved.MashProfile.packs.length) {
    const packs = await StageHost.call('settings.pack.list');
    saved.MashProfile.packs = packs.map(pack => ({ ...pack, name: pack.name || pack.id, selected: 0 }));
  }
  const request = ++stateRequest;
  const state = await StageHost.call('stage.state');
  if (request !== stateRequest) return;
  if (scan || state.roleId !== saved.MashProfile.active || state.appearanceId !== saved.MashProfile.activeAppearance ||
      state.packageVersion !== saved.MashProfile.activeVersion || saved.MashProfile.wardrobePending || state.wardrobePending) {
    const current = saved.MashProfile.packs.find(pack => pack.id === state.roleId);
    const selected = current?.appearances.findIndex(a => a.id === state.appearanceId && a.version === state.packageVersion);
    if (selected >= 0) current.selected = selected;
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
  view.personal = state.personalDesktopEnabled === true;
  Object.assign(saved.MashProfile, {
    routineUsage: state.routineUsage,
    routinePaused: state.preferences.routinePaused, topicSearch: state.preferences.topicSearch,
    dailyNotes: state.preferences.dailyNotes, weeklyReview: state.preferences.weeklyReview,
    invitationLimit: state.preferences.invitationLimit,
    active: state.appearanceId ? state.roleId : null,
    activeVersion: state.packageVersion || '',
    activeAppearance: state.appearanceId || '',
    wardrobePending: !!state.wardrobePending,
    nickname: profile.identityOverlay.userNickname || '',
    scale: state.preferences.scale + '%', voiceEnabled: state.preferences.voiceEnabled,
    interactionVoiceEnabled: state.preferences.interactionVoiceEnabled === true,
    interactionVoiceVolume: state.preferences.interactionVoiceVolume ?? 65,
    effectsEnabled: state.preferences.effectsEnabled !== false,
    effectsVolume: state.preferences.effectsVolume ?? Math.round(state.speech.volume * 100),
    interactionCount: state.speech.interactionCount || 0,
    voiceVolume: Math.round(state.speech.volume * 100), proactiveMode: profile.proactivePreferences.mode,
    quietStart: start || (view.personal ? '23:30' : ''), quietEnd: end || (view.personal ? '08:00' : ''),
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
let updateQueue = Promise.resolve();
function update(type, payload, scan = false) {
  const run = async () => {
    try { const result = await StageHost.call(type, payload); await hostState(scan); refresh();
      if(type === 'settings.pack.activate' && result?.queued && !payload.outfit) Desk.notice('等待当前动作结束后换装');
      return true; }
    catch (error) { Desk.notice(errorText(error)); return false; }
  };
  const next = updateQueue.then(run, run);
  updateQueue = next.then(() => {}, () => {});
  return next;
}
function actions(name, button) {
  if (name === 'route' || name === 'guide' || name === 'all-guides') {
    const nextPage = name === 'route' ? button.dataset.page : 'Guiding';
    const nextGuide = name === 'guide' ? button.dataset.guide : null;
    if (nextPage === page && nextGuide === view.guide) return;
    leave(() => {
      page = nextPage;
      view.guide = nextGuide;
      StageHost.propSound();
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
    else update('settings.preferences', { [field]: ['scale', 'invitationLimit'].includes(field) ? parseInt(value, 10) : value });
    return;
  }
  if (name === 'toggle') {
    const field = button.dataset.name, value = !saved[page][field];
    if (field === 'topicSearch' && value) {
      Desk.dialog('允许玛修自动联网查资料？',
        '<p>每天最多三个时段。玛修在本机参考近期信笺和反馈选题，只向检索服务提交预设的公开关键词，并读取公开网页。不会发送信笺原文、附件或本机路径。服务可能计费，随时可以关闭。</p>',
        [['暂不开启'], ['允许自动查询', () => update('settings.preferences', { topicSearch: true })]], 0);
      return;
    }
    update('settings.preferences', { [field]: value });
    return;
  }
  if (name === 'pack') { view.pack = view.pack === button.dataset.id ? null : button.dataset.id; refresh(); return; }
  if (name === 'scan') { hostState(true).then(() => refresh(), error => Desk.notice(errorText(error))); return; }
  if (name === 'import-pack') { update('settings.pack.import', {}, true); return; }
  if (name === 'outfit') {
    if (button.getAttribute('aria-disabled') === 'true' || saved.MashProfile.wardrobePending) return;
    const pack = activePack();
    const outfit = pack?.outfits?.find(o => o.id === button.dataset.outfit && o.version === button.dataset.version);
    if (outfit) update('settings.pack.activate', { id: pack.id, appearanceId: outfit.id, version: outfit.version, outfit: true });
    return;
  }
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
  closed: `<div id="closed-folio" class="grip" aria-label="已合盖的活页档案夹" title="拖动移位 · 双击外壳收纳">
    <img src="layers/settings-preview.png" alt="" draggable="false">
    <button id="mini-clasp" class="foil-hit" type="button" aria-label="拨开黄铜按扣"
      title="拨开黄铜按扣"></button>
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
let stowing = false, motionGeneration = 0, folioAnimations = [], regionUntil = 0, trackingRegions = false;
function trackRegions(ms) {
  StageHost.refreshRegions();
  if (reducedMotion.matches) return;
  regionUntil = Math.max(regionUntil, performance.now() + ms);
  if (trackingRegions) return;
  trackingRegions = true;
  const tick = now => {
    StageHost.refreshRegions();
    trackingRegions = now < regionUntil;
    if (trackingRegions) requestAnimationFrame(tick);
  };
  requestAnimationFrame(tick);
}
function clearFolioAnimations() {
  for (const anim of folioAnimations) anim.cancel();
  folioAnimations = [];
}
function setFolioOpen(open, animate = false) {
  const changed = open !== isFolioOpen();
  const generation = ++motionGeneration;
  clearFolioAnimations();
  const closedRect = closed.getBoundingClientRect();
  const frameRect = frame.getBoundingClientRect();
  desk.dataset.state = open ? 'open' : 'folded';
  frame.inert = !open;
  closed.inert = open;
  if (changed && animate) {
    StageHost.propSound();
    (open ? $('.tabrail [aria-pressed=true]') : miniClasp)?.focus({ preventScroll: true });
    StageHost.call('prop.state', { state: desk.dataset.state }).catch(error => Desk.notice(errorText(error)));
  }
  if (changed && animate && !reducedMotion.matches && closedRect.width > 0 && frameRect.width > 0) {
    desk.dataset.motion = open ? 'opening' : 'closing';
    const sx = closedRect.width / frameRect.width;
    const sy = closedRect.height / frameRect.height;
    const dx = closedRect.left - frameRect.left;
    const dy = closedRect.top - frameRect.top;
    const spineShift = Math.round((frameRect.left - closedRect.left) * 0.35);
    const tabs = $$('.tabrail .tab');
    const paper = $('.paper');
    const clasp = $('#folio-clasp');
    if (open) {
      folioAnimations.push(
        closed.animate([
          { transform: 'translate(-50%, -50%) perspective(900px) rotateY(0deg)', opacity: 1 },
          { transform: `translate(calc(-50% + ${spineShift}px), -50%) perspective(900px) rotateY(-82deg) scale(1.04)`, opacity: 0 }
        ], { duration: 220, easing: 'cubic-bezier(.3,.6,.35,1)', fill: 'both' }),
        frame.animate([
          { transform: `translate(${dx}px, ${dy}px) scale(${sx}, ${sy})`, opacity: .2 },
          { transform: `translate(${dx * .16}px, ${dy * .16}px) scale(${(sx + 1) / 2}, ${(sy + 1) / 2})`, opacity: .92, offset: .45 },
          { transform: 'none', opacity: 1 }
        ], { duration: 300, easing: 'cubic-bezier(.22,1,.36,1)', fill: 'both' }),
        paper.animate([{ opacity: 0 }, { opacity: 1 }], { duration: 220, delay: 70, easing: 'ease-out', fill: 'both' }),
        clasp.animate([{ transform: 'perspective(420px) rotateY(-48deg) rotate(-8deg)' }, { transform: 'none' }],
          { duration: 240, easing: 'ease-out', fill: 'both' })
      );
      tabs.forEach((tab, index) => {
        folioAnimations.push(tab.animate([
          { transform: 'translateX(-26px)', opacity: 0 },
          { transform: 'none', opacity: 1 }
        ], { duration: 180, delay: 140 + index * 28, easing: 'cubic-bezier(.24,1.25,.45,1)', fill: 'both' }));
      });
    } else {
      tabs.forEach((tab, index) => {
        folioAnimations.push(tab.animate([
          { transform: 'none', opacity: 1 },
          { transform: 'translateX(-26px)', opacity: 0 }
        ], { duration: 130, delay: index * 16, easing: 'ease-in', fill: 'both' }));
      });
      folioAnimations.push(
        paper.animate([{ opacity: 1 }, { opacity: 0 }], { duration: 150, easing: 'ease-in', fill: 'both' }),
        frame.animate([
          { transform: 'none', opacity: 1 },
          { transform: `translate(${dx * .3}px, ${dy * .3}px) scale(${(sx + 1) / 2}, ${(sy + 1) / 2})`, opacity: .88, offset: .5 },
          { transform: `translate(${dx}px, ${dy}px) scale(${sx}, ${sy})`, opacity: .05 }
        ], { duration: 280, delay: 40, easing: 'cubic-bezier(.4,0,.2,1)', fill: 'both' }),
        closed.animate([
          { transform: `translate(calc(-50% + ${spineShift}px), -50%) perspective(900px) rotateY(-78deg)`, opacity: 0 },
          { transform: 'translate(-50%, -50%) perspective(900px) rotateY(0deg)', opacity: 1 }
        ], { duration: 220, delay: 110, easing: 'cubic-bezier(.22,.61,.36,1)', fill: 'both' })
      );
    }
    trackRegions(360);
    Promise.allSettled(folioAnimations.map(anim => anim.finished)).then(() => {
      if (generation !== motionGeneration) return;
      clearFolioAnimations();
      delete desk.dataset.motion;
      StageHost.refreshRegions();
    });
    return;
  }
  delete desk.dataset.motion;
  StageHost.refreshRegions();
}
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
miniClasp.onclick = () => {
  if (isFolioOpen() || stowing) return;
  setFolioOpen(true, true);
};
async function stowFolio() {
  if (isFolioOpen() || stowing) return;
  stowing = true;
  try { await StageHost.call('prop.stow'); }
  catch (error) { Desk.notice(errorText(error)); }
  finally { stowing = false; }
}
closed.ondblclick = event => {
  if (!event.target.closest('#mini-clasp')) stowFolio();
};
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
  if (['voice-volume','interaction-volume','effects-volume'].includes(control.id)) control.nextElementSibling.textContent = control.value + '%';
});
document.addEventListener('change', event => {
  const control = event.target;
  if (control.id === 'voice-volume') update('settings.preferences', { voiceVolume: Number(control.value) });
  if (control.id === 'interaction-volume') update('settings.preferences', { interactionVoiceVolume: Number(control.value) });
  if (control.id === 'effects-volume') update('settings.preferences', { effectsVolume: Number(control.value) });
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
StageHost.on('prop.fold', () => {
  if (isFolioOpen() && !$('dialog').open && !dirty()) {
    refresh();
    setFolioOpen(false, true);
  }
});
StageHost.on('wardrobe.failed', () => Desk.notice('换装未完成，已保留原衣装'));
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
