"use strict";
const groups = [
  ["玛修档案", "Mash Profile", ["MashProfile"]],
  ["窗口与感知", "Window & Senses", ["WindowSenses"]],
  ["界面主题", "Theme", ["Theme"]],
  ["连接管理", "Connections", ["Connection"]],
  ["使用指南", "Field guide", ["Guiding"]]
];
const catalog = {
  MashProfile: ["玛修档案", "角色包、桌宠大小、称呼、语音与陪伴偏好。"],
  WindowSenses: ["窗口与感知", "桌宠与道具层级、主动搭话提醒、免打扰与本地感知授权。"],
  Theme: ["界面主题", "选择适合当前桌面光线的纸色。"],
  Connection: ["连接管理", "连接信笺与手记服务，或离线使用桌宠。"],
  Guiding: ["使用指南", "翻阅四件桌面道具的使用说明。"]
};
function defaults() {
  return {
    MashProfile: { active: null, activeVersion: "", packs: [], scale: "100%", nickname: "", voiceEnabled: true, voiceVolume: 100,
      proactiveMode: "gentle", quietStart: "", quietEnd: "",
      profileMeta: { bondedDate: "—", companionDays: 0, sharedFocusMinutes: 0, milestones: [],
        confirmedPreferences: [], memoryCorrections: [] } },
    WindowSenses: { petTop: true, propTop: false, dockSide: "left", fold: false, proactiveRemind: "bubble", muteAll: false },
    Theme: { mode: "system" },
    Connection: { mode: "offline" }
  };
}
const options = (name, label, values, current) =>
  `<label class="row"><b>${esc(label)}</b><select data-field="${name}">${values.map(v => `<option ${v === current ? "selected" : ""}>${esc(v)}</option>`).join("")}</select></label>`;
const row = (label, desc, control = "") =>
  `<div class="row"><div><b>${esc(label)}</b>${desc ? `<small>${esc(desc)}</small>` : ""}</div>${control}</div>`;
const choice = (name, values, current, labels = values) =>
  `<div class="choices">${values.map((v, i) => button("choose", labels[i], "", `data-field-name="${name}" data-value="${esc(v)}" aria-pressed="${v === current}"`)).join("")}</div>`;
const toggle = (name, label, desc, v) =>
  row(label, desc, button("toggle", "", "switch", `aria-label="${esc(label)}" data-name="${name}" aria-pressed="${!!v}"`));
const card = (tag, title, body, cls = "") =>
  `<section class="folio-card ${cls}"><div class="card-head"><h3>${esc(title)}</h3><span class="card-tag">${esc(tag)}</span></div>${body}</section>`;
const themeChoices = () => '<div class="choices theme-choices">' +
  [["system", "跟随系统"], ["light", "浅色"], ["dark", "深色"]].map(([mode, label]) =>
    button("choose", label, "theme-choice", `data-field-name="theme" data-value="${mode}" aria-pressed="${mode === Desk.theme}"`)).join("") + '</div>';
const capLabel = {
  ok: "● 可用",
  degraded: "◐ 降级",
  off: "○ 不可用",
  untested: "– 未自检"
};
function packsHTML(s) {
  return s.packs.filter(p => p.name.includes(view.packQuery)).map(p =>
    `<article class="pack"><button type="button" class="pack-head" data-act="pack" data-id="${esc(p.id)}" aria-expanded="${view.pack === p.id}"><span>${esc(p.name)}</span><small>${p.id === s.active ? "当前角色 · " : ""}${view.pack === p.id ? "收起 −" : "展开 +"}</small></button>${view.pack !== p.id ? "" :
      `<label class="row"><b>外观差分</b><select data-field="variant">${p.appearances.map((item, i) =>
        `<option value="${i}" ${i === p.selected ? "selected" : ""}>${esc(item.name || item.id)} · v${esc(item.version)}</option>`).join("")}</select></label>`
      + `<div class="actions">${button("activate", "设为当前角色", "", p.appearances.length ? "" : "disabled")}</div>`}</article>`
  ).join("") || "<p>没有匹配的角色包</p>";
}
function resolvedConnection() {
  const adapter = view.adapter;
  const flags = adapter?.capabilities;
  const status = available => !available ? "off" : view.lastCheck ? "ok" : "untested";
  return { adapterName: adapter?.adapterName || "未连接服务", tier: adapter?.tier || "离线",
    protocolVersion: adapter?.selectedProtocolVersion || "—", settingsUrl: view.bundledHermes || adapter?.hasSettings,
    workbenchUrl: adapter?.hasWorkbench, caps: { letter: status(flags?.streamingChat),
      memory: status(flags?.relationshipProfileSync), patrol: status(flags?.proactiveSchedule), voice3d: status(flags?.voice?.tts) }
  };
}
const guides = [
  ["focus", "机械专注", "从文具匣打开本地专注计时。"],
  ["todo", "待办夹本", "抽出右下黄铜铅笔写新待办。点击圆形勾选框后，8 秒内可从绿亚麻底袋撤销。"],
  ["chat", "私人信笺与轻气泡", "日常直接开启私人信笺对话，主动搭话会在角色旁浮出轻气泡。点右下「新页」折角或 Ctrl+N 可封存本信并另起新笺。"],
  ["journal", "手记与记忆纠正", "从文具匣打开日记。历史备忘可在独立档案中纠正，巡查话题可带去信笺。"]
];
function wardrobeHTML(s, outfits, scale) {
  const photos = outfits.map(o => {
    const current = o.id === s.activeAppearance && o.version === s.activeVersion;
    return `<button type="button" class="shot" data-act="outfit" data-outfit="${esc(o.id)}"
      data-version="${esc(o.version)}" aria-pressed="${current}" aria-disabled="${current || s.wardrobePending}">
      <svg class="clip" aria-hidden="true"><use href="#pin"/></svg>
      <span class="scene">
      <svg class="glint a" aria-hidden="true" viewBox="0 0 14 20"><use href="#star"/></svg><svg class="glint b" aria-hidden="true" viewBox="0 0 14 20"><use href="#star"/></svg><svg class="glint c" aria-hidden="true" viewBox="0 0 14 20"><use href="#star"/></svg>
      <img alt="" draggable="false" style="--cx:${o.centerX};--under:${512 - o.soleY}" src="${esc(o.image)}"></span>
      <span class="caption">${esc(o.name)}</span>
      <svg class="check" aria-hidden="true"><use href="#seal"/></svg></button>`;
  }).join("");
  return `<section class="folio-card collection">
    <svg width="0" height="0" aria-hidden="true" style="position:absolute"><defs>
    <linearGradient id="wire" x2="1" y2=".22"><stop stop-color="#986436"/><stop offset=".19" stop-color="#ffe8a6"/><stop offset=".38" stop-color="#c29551"/><stop offset=".6" stop-color="#f4d788"/><stop offset="1" stop-color="#ac713b"/></linearGradient>
    <path id="loop" d="M3.5 13V10a7 7 0 0 1 14 0v27a6.2 6.2 0 0 1-12.4 0V18a4 4 0 0 1 8 0v16"/>
    <symbol id="pin" viewBox="0 0 21 49"><g fill="none" stroke-linecap="round"><use href="#loop" stroke="#75503b" stroke-width="3.2"/><use href="#loop" stroke="url(#wire)" stroke-width="2"/><use href="#loop" stroke="#ffeda8" stroke-width=".65" transform="translate(-.45 -.45)"/></g></symbol>
    <symbol id="star" viewBox="0 0 14 20"><path d="M7 0C8 7 9 8 14 10 9 12 8 13 7 20 6 13 5 12 0 10 5 8 6 7 7 0Z"/></symbol>
    <symbol id="seal" viewBox="0 0 36 36">
    <circle cx="18" cy="18" r="15.5" stroke="#9f7136" stroke-width="1" fill="#fffae7"/>
    <circle cx="18" cy="18" r="13" stroke="#edcd87" stroke-width=".9" fill="#fff5d9"/>
    <path d="M8.6 18.4Q11.3 19 15.2 22.8 21.2 14.3 29 10.9 21 18.8 16 27L14.3 27Z" stroke="#a3742b" stroke-width=".8" stroke-linejoin="round" fill="#cc9835"/></symbol>
    </defs></svg>
    <div class="card-head"><h3><svg class="hanger" viewBox="0 0 26 20" fill="none" stroke="currentColor" stroke-linecap="round" stroke-width="1.65"><path d="M10 5a3 3 0 1 1 4 2.8q-1 .3-1 2L2 16q-1.6 1.5 1 1.5h20q2.6 0 1-1.5L13 9.8"/></svg>衣装选择</h3>
      <span class="card-tag" role="status">${s.wardrobePending ? "等待换装…" : "01 · 角色包与外观"}</span></div>
    <div class="photos" role="group" aria-label="衣装" aria-busy="${s.wardrobePending}">${photos}</div>
    ${scale}</section>`;
}
const pages = {
  MashProfile(s) {
    const ap = activePack();
    const m = s.profileMeta;
    const hours = Math.floor(m.sharedFocusMinutes / 60), mins = m.sharedFocusMinutes % 60;
    const outfits = (ap?.outfits ?? []).filter(o => o.image?.startsWith("data:image/png;base64,"));
    const scale = row("桌宠大小", "", choice("scale", ["50%", "60%", "75%", "100%"], s.scale));
    const wardrobe = outfits.some(o => o.id === s.activeAppearance && o.version === s.activeVersion)
      ? wardrobeHTML(s, outfits, scale) : "";
    const card1 = wardrobe + card(wardrobe ? activeName() : "01 · 角色包与外观", "已安装的角色包",
      `<div class="profile"><div><small>当前激活角色</small><br><strong>${esc(activeName())}</strong></div><span class="index-label">${esc(ap?.appearances[ap?.selected]?.name || ap?.appearances[ap?.selected]?.id || "—")}${s.activeVersion ? " · v" + esc(s.activeVersion) : ""} · ${esc(s.scale)}</span></div>`
      + `<div class="actions"><input id="pack-filter" placeholder="搜索角色目录" aria-label="搜索角色目录" value="${esc(view.packQuery)}">${button("scan", "扫描目录")}${button("import-pack", "导入角色包")}</div>`
      + `<div id="packs">${packsHTML(s)}</div>`
      + (wardrobe ? "" : scale)
    );
    const card2 = card("02 · 称呼与声音", "称呼与语音偏好",
      row("角色称呼", "保存在当前角色的伴侣档案",
        `<div class="inline-nick"><input id="nick-role" data-nick="role" type="text" maxlength="80" value="${esc(nickDraft)}" aria-label="角色称呼">${button("save-nick", "写入称呼", nickDraft !== s.nickname ? "primary" : "")}</div>`)
      + toggle("voiceEnabled", "回信朗读", "朗读玛修的回信", s.voiceEnabled)
      + row("朗读音量", "调节回信朗读", `<div class="range-wrap"><input id="voice-volume" data-field="voiceVolume" type="range" min="0" max="100" value="${s.voiceVolume}" aria-label="局部语音音量"><span>${s.voiceVolume}%</span></div>`)
      + toggle("interactionVoiceEnabled", "互动原声", !s.interactionVoiceEnabled ? "使用本地角色录音" :
          s.interactionCount ? `已就绪 · ${s.interactionCount} 条` : "未找到本地原声", s.interactionVoiceEnabled)
      + row("原声音量", "朗读期间暂停互动原声", `<div class="range-wrap"><input id="interaction-volume" data-field="interactionVoiceVolume" type="range" min="0" max="100" value="${s.interactionVoiceVolume ?? 65}" aria-label="原声音量"><span>${s.interactionVoiceVolume ?? 65}%</span></div>`)
      + toggle("effectsEnabled", "实物音效", "纸张、衣料、脚步和抽屉", s.effectsEnabled !== false)
      + row("实物音量", "说话时自动减轻", `<div class="range-wrap"><input id="effects-volume" data-field="effectsVolume" type="range" min="0" max="100" value="${s.effectsVolume ?? s.voiceVolume}" aria-label="实物音量"><span>${s.effectsVolume ?? s.voiceVolume}%</span></div>`)
    );
    const card3 = card("03 · 主动交互", "主动陪伴节奏",
      (view.personal && s.proactiveMode !== "off"
        ? row("每天最多邀请", "安静 0 次 · 克制 2 次 · 自然 4 次 · 活泼 8 次",
          choice("invitationLimit", ["0", "2", "4", "8"], String(s.invitationLimit), ["安静", "克制", "自然", "活泼"]))
        : row("主动交互风格", "控制巡检与空闲窗口的搭话倾向", choice("proactiveMode", ["gentle", "active", "off"], s.proactiveMode, ["温和", "积极", "关闭"])))
      + row("本机安静时段", "安静时段内绝不主动弹窗或出声",
        `<div class="time-pair"><input type="time" data-field="quietStart" value="${esc(s.quietStart)}" aria-label="安静开始时间"><span>至</span><input type="time" data-field="quietEnd" value="${esc(s.quietEnd)}" aria-label="安静结束时间"></div>`)
    );
    const card4 = card("04 · 独立档案", "Mash Relationship Profile · 关系连续性名片",
      `<dl class="rel-dl">
        <dt>建立日期</dt><dd>${esc(m.bondedDate)}</dd>
        <dt>陪伴天数</dt><dd>${m.companionDays} 天</dd>
        <dt>共同专注</dt><dd>${hours} 小时 ${mins} 分（${m.sharedFocusMinutes} 分钟）</dd>
        <dt>已记录偏好</dt><dd>${m.confirmedPreferences.length} 条</dd>
        <dt>已纠正记忆</dt><dd>${m.memoryCorrections.length} 条</dd>
        <dt>纪念里程碑</dt><dd>${esc(m.milestones.join(" · "))}</dd>
      </dl>
      <div class="actions">
        ${button("export-profile", "导出/迁出伴侣档案 ↗", "primary")}
        ${button("journal", "巡查话题 ↗", "journal-link", 'data-chapter="topics"')}
        ${button("journal", "历史备忘与纠正 ↗", "journal-link", 'data-chapter="memo"')}
      </div>`
    );
    const usage = s.routineUsage;
    const routine = view.personal ? card("05 · 日常安排", "电脑本地时间 · 个人版连接后运行",
      toggle("routinePaused", "暂停日常安排", "暂停自动查询、手记、周回顾和邀请，保留待办提醒", s.routinePaused)
      + toggle("topicSearch", "自动联网查资料", "09:30 近期重点 · 15:30 延续话题 · 20:30 自主探索", s.topicSearch)
      + toggle("dailyNotes", "每日手记", "22:30 记录当天活动，没留下记录就不写", s.dailyNotes)
      + toggle("weeklyReview", "每周回顾", "周日 21:30 整理最近七天的手记和剪贴", s.weeklyReview)
      + row("近七天", usage
        ? `执行 ${usage.tasks} 项 · 检索与读取约 ${usage.calls} 次 · 写入 ${usage.saved} 篇 · 失败 ${usage.failed} 项`
        : "暂无任务记录")
    ) : "";
    return card1 + card2 + card3 + card4 + routine;
  },
  WindowSenses(s) {
    const c1 = card("01 · 窗口层级", "层级与主动搭话提醒",
      toggle("petTop", "桌宠置顶", "让桌宠保持在其他普通窗口上方", s.petTop)
      + toggle("propTop", "桌面道具置顶", "信笺、手记与待办跟随置顶", s.propTop)
      + row("文具匣停靠边缘", "贴住主屏工作区边缘", choice("dockSide", ["left", "right"], s.dockSide, ["左边缘", "右边缘"]))
      + toggle("fold", "失焦自动收拢", "点击桌面其他应用后自动合盖留在桌面", s.fold)
      + toggle("reduceMotion", "减少动画", "减少翻页、机械滑动与桌宠跑腿动效", s.reduceMotion)
      + row("主动搭话提醒", "玛修有新话想说时的提示方式", choice("proactiveRemind", ["bubble", "silent"], s.proactiveRemind, ["角色轻气泡（点击进信笺）", "仅静默记入手记"]))
    );
    const c2 = card("02 · 免打扰", "主动搭话与声音",
      row("全屏与专注期间静默", "安静时段、全屏或专注期间，主动搭话会暂存", "<small>自动启用</small>")
      + toggle("muteAll", "桌面一键静音", "立即停止朗读并静音后续语音输出", s.muteAll)
    );
    const c3 = card("03 · 本地感知", "默认拒绝的桌面环境感知授权",
      row("感知读取范围", "桌面窗口内容默认拒绝", "<small>仅专注与待办</small>")
    );
    return c1 + c2 + c3;
  },
  Theme: () => card("01 · 光线纸色", "桌面纸面与五金主题", row("纸面主题", "跟随系统、日间羊皮纸或夜间深胡桃独立调色", themeChoices())),
  Connection(s) {
    const info = resolvedConnection(s.mode);
    const offline = !view.adapter;
    const c1 = card("01 · 连接", "当前连接",
      row("当前接入", "专注、待办与本机手记始终可用", esc(view.adapter?.harnessKind || "离线"))
      + row("启动时使用", "下次打开桌宠时生效", choice("backendMode", ["auto", "external-dsh", "offline"], s.mode,
        ["自动", "外部 DSH", "离线"]))
    );
    const lights = [
      ["私人信笺", info.caps.letter],
      ["记忆同步", info.caps.memory],
      ["定时巡检", info.caps.patrol],
      ["语音朗读", info.caps.voice3d]
    ].map(([name, st]) => `<div class="cap-light" data-state="${st}"><span>${name}</span><span class="cap-state">${capLabel[st]}</span></div>`).join("");
    const c2 = card("02 · 可用功能", "连接状态",
      `<div class="status-grid">
        <div><b>已连接服务</b><span>${esc(info.adapterName)}</span></div>
        <div><b>上次自检</b><span id="test-result">${esc(view.lastCheck ? `${view.lastCheck.time} · ${view.lastCheck.summary}` : "尚未执行一键自检")}</span></div>
      </div>
      <div class="cap-grid">${lights}</div>`
      + (offline ? `<p class="diag-note">离线模式：番茄钟 / 待办 / 手记只读镜像仍可用。</p>` : "")
      + (view.adapter?.harnessKind === "dsh" || s.mode === "external-dsh" ? `<details class="block" id="dsh-features"><summary>DSH 的手记、巡检与语音</summary>
        <p class="diag-note">记忆纠正在桌面手记中生效。巡检按手动配置的话题运行，标准配置未启用语音朗读。</p>
        <p>在 DSH 的玛修插件配置里设置巡检话题。</p>${button("copy-dsh-patrol", "复制配置示例")}</details>` : "")
      + (info.note ? `<p class="diag-note">${esc(info.note)}</p>` : "")
    );
    const c3 = card("03 · 设置", "后台设置与连接检查",
      `<div class="actions">
        ${button("open-settings-url", "打开后台设置 ↗", "primary", !info.settingsUrl ? 'disabled title="尚未连接可设置的服务"' : "")}
        ${info.workbenchUrl ? button("open-workbench-url", "打开工作台 ↗", "", offline ? 'disabled title="离线模式下不可用"' : "") : ""}
        ${button("self-check", "测试连接")}
      </div>`
      + `<details class="block" id="endpoint-diag"><summary>高级 / 诊断</summary>
        <div class="status-grid">
          <div><b>协议与能力分级</b><span>${esc(info.protocolVersion)} · <span class="badge-tier" id="tier-badge">${esc(info.tier)}</span></span></div>
          <div><b>stage-endpoint.json</b><span>${view.endpointReady ? "已就绪" : "未发布"}</span></div>
        </div>
        <p class="diag-note">模型、密钥、语音引擎与 MCP 可在所连接服务的后台配置。</p>
      </details>`
    );
    return c1 + c2 + c3;
  },
  Guiding() {
    const selected = guides.find(([key]) => key === view.guide);
    const seenCount = Array.isArray(view.seenTips) ? view.seenTips.length : 0;
    const resetCard = card("02 · 新手提示", "首次触发和纸便签",
      row("提示进度", `已看过 ${seenCount} / 7 条首次触发提示，重看可在道具角落点 ? 书签`,
        button("reset-tips", "重新显示新手提示"))
    );
    return (selected
      ? `<article class="guide unfolded-guide">
          <div><h3>${selected[1]}</h3><p>${selected[2]}</p></div>
          <img src="layers/guide-chibi-mash.png" alt="">
          ${button("all-guides", "收回说明卡")}
        </article>`
      : `<div class="guides">${guides.map(([key, title]) =>
          `<button class="guide" type="button" data-act="guide" data-guide="${key}">
            <img src="layers/guide-card-${key}.png" alt=""><span>${title}</span>
          </button>`).join("")}</div>`) + resetCard;
  }
};
