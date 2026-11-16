const labels = {
  "memory.feature": "记忆",
  "memory.enabled": "启用记忆",
  "memory.enabledHint": "开启后，已确认的记忆和有来源的自动记录可用于相关对话。关闭后记忆不再用于回复，已保存记录仍完整保留。",
  "memory.instant": "以上开关立即生效",
  "memory.review": "待你确认",
  "memory.candidates": "记忆候选",
  "memory.editCandidate": "修改候选正文",
  "memory.save": "保存修改",
  "memory.approve": "确认记住",
  "memory.reject": "不记这条",
  "memory.replace": "更正所选记忆",
  "memory.chooseReplacement": "选择要更正的记忆",
  "memory.useReplacement": "用作候选的更正对象",
  "memory.confirmed": "已保存的记忆",
  "memory.editMemory": "修改这条记忆",
  "memory.disable": "暂不用于聊天",
  "memory.enable": "恢复用于聊天",
  "memory.delete": "删除",
  "memory.maintenance": "数据管理与重置",
  "memory.refresh": "刷新",
  "memory.deleteAll": "删除所有用户数据",
  "memory.deleteGroup": "确认删除所有用户数据",
  "memory.deletePrompt": "此操作无法撤销，将清空全部记忆与个人用户数据（不含专注与羁绊历史）。确认继续？",
  "memory.confirmDelete": "确认删除",
  "memory.cancel": "取消",
  "memory.unavailable": "此页面暂时不可用。",
  "memory.empty": "这里还没有保存的记忆。",
  "memory.replacement": "更正",
  "memory.disabled": "暂不用于聊天",
  "memory.failed": "操作结果尚未确认。已尝试重新读取当前状态，请核对后再操作。"
};
const t = key => labels[key] || key;

// 统一 Web 设置：她记得的（ConversationMemory）。
// 命令（经 context.request 调用，pageId 由 root 自动注入）：
//   memory.get / setEnabled / setAutoRecord / refresh / selectCandidate / selectMemory /
//   approveCandidate / rejectCandidate / editCandidate /
//   enableMemory / disableMemory / confirmRecorded / editMemory / deleteMemory /
//   selectReplacement / deleteAll
const OWNER = "conversation-memory";

const ICONS = {
  refresh: "M16.5 9.5a6.5 6.5 0 1 1-1.6-4.2M16.5 2.8v3.4h-3.4",
  settings: "M10 6.8A3.2 3.2 0 1 0 10 13.2 3.2 3.2 0 1 0 10 6.8zm0-4.3v1.6m0 11.8v1.6m5.3-12.8-1.1 1.1M5.8 14.2l-1.1 1.1m11.8-5.3h-1.6M5.1 10H3.5m11.8 5.3-1.1-1.1M5.8 5.8 4.7 4.7",
  inbox: "M3 6.5 10 11l7-4.5M4 4.5h12a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-9a1 1 0 0 1 1-1z",
  book: "M4 4.5h4.5A1.5 1.5 0 0 1 10 6v10a1.5 1.5 0 0 0-1.5-1.5H4zM16 4.5h-4.5A1.5 1.5 0 0 0 10 6v10a1.5 1.5 0 0 1 1.5-1.5H16z",
  edit: "M13 3l4 4L7 17l-4 1 1-4z",
  pause: "M6.5 4.5v11M13.5 4.5v11",
  play: "M6 4.5l9 5.5-9 5.5z",
  trash: "M3.5 5.5h13M7.5 5.5V3.5h5v2M5.5 5.5l1 11h7l1-11"
};

function iconSvg(pathData, size = 15) {
  return `<svg viewBox="0 0 20 20" width="${size}" height="${size}" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${pathData}"/></svg>`;
}

const MARKUP = `
  <section class="cm-page settings-page-body" data-state="loading" aria-busy="true">
    <div class="cm-error-bar" data-error-bar hidden>
      <p class="cm-error" data-error role="alert" aria-live="assertive" hidden></p>
      <button type="button" class="cm-btn cm-btn-quiet" data-error-retry>重新加载</button>
    </div>

    <header class="memory-head">
      <p class="cm-lead">关于你的记录，仅保存在本机；可随时纠正、停用或删除。</p>
      <div class="cm-head-controls">
        <span class="cm-state-pill" data-memory-state-pill data-tone="muted">
          <span class="cm-state-dot" aria-hidden="true"></span>
          <span data-memory-state-text>读取中</span>
        </span>
        <button type="button" class="cm-btn cm-btn-quiet" data-refresh>
          ${iconSvg(ICONS.refresh, 14)}
          <span>${t("memory.refresh")}</span>
        </button>
        <button type="button" class="cm-btn cm-btn-quiet" data-memory-settings aria-expanded="false">
          ${iconSvg(ICONS.settings, 14)}
          <span>记忆设置</span>
        </button>
      </div>
    </header>

    <section class="memory-settings" data-memory-settings-panel hidden aria-label="记忆设置">
      <div class="cm-settings-header">
        <span class="cm-settings-title">记忆行为与数据边界</span>
        <span class="cm-chip">${t("memory.instant")}</span>
      </div>
      <div class="cm-switch-list">
        <label class="cm-switch-row settings-row" for="cm-enabled">
          <span class="cm-switch-copy settings-row-copy">
            <span class="settings-label">${t("memory.enabled")}</span>
            <span class="settings-help">${t("memory.enabledHint")}</span>
          </span>
          <span class="cm-switch">
            <input type="checkbox" role="switch" id="cm-enabled" data-field="memoryEnabled" />
            <span class="cm-switch-track" aria-hidden="true"><span class="cm-switch-thumb"></span></span>
          </span>
        </label>
        <label class="cm-switch-row settings-row" for="cm-auto-record">
          <span class="cm-switch-copy settings-row-copy">
            <span class="settings-label">自动记录重要经历</span>
            <span class="settings-help">允许自动保存有原话支持的低风险经历；稳定个人事实、敏感内容、偏好和更正仍待你确认。</span>
          </span>
          <span class="cm-switch">
            <input type="checkbox" role="switch" id="cm-auto-record" />
            <span class="cm-switch-track" aria-hidden="true"><span class="cm-switch-thumb"></span></span>
          </span>
        </label>
      </div>
      <details class="settings-advanced cm-maintenance">
        <summary class="cm-advanced-summary">${t("memory.maintenance")}</summary>
        <section class="cm-card cm-danger-box" aria-label="${t("memory.maintenance")}">
          <div class="cm-danger-copy">
            <strong>清空所有用户数据</strong>
            <span>删除本地全部记忆与个人偏好记录（不包含专注记录与羁绊历史），清空前需再次确认。</span>
          </div>
          <div class="cm-actions settings-actions">
            <button type="button" class="cm-button cm-danger settings-secondary settings-danger" data-delete-all>${t("memory.deleteAll")}</button>
          </div>
          <div class="cm-confirm cm-confirm-danger" data-delete-confirm hidden role="group" aria-label="${t("memory.deleteGroup")}">
            <p>${t("memory.deletePrompt")}</p>
            <div class="cm-actions settings-actions">
              <button type="button" class="cm-button cm-danger cm-danger-solid settings-secondary settings-danger" data-delete-confirm-btn>${t("memory.confirmDelete")}</button>
              <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-delete-cancel>${t("memory.cancel")}</button>
            </div>
          </div>
        </section>
      </details>
    </section>

    <div class="cm-banner cm-banner-draft" data-edit-status role="status" aria-live="polite" hidden>
      切换页面时会保留未保存的修改草稿，需点击对应条目的「保存修改」后才会生效。
    </div>

    <div class="cm-confirm cm-banner cm-banner-warn" data-stale-draft hidden role="status">
      <div class="cm-warn-copy">
        <strong>后台版本已更新，当前草稿暂未提交</strong>
        <p data-current-text></p>
      </div>
      <button type="button" class="cm-btn cm-btn-quiet settings-secondary" data-rebase-draft>核对后保留草稿，使用当前版本</button>
    </div>

    <div class="cm-no-role" data-no-role hidden>
      <div class="cm-no-role-icon" aria-hidden="true">${iconSvg(ICONS.book, 18)}</div>
      <div class="cm-no-role-copy">
        <strong>还没有选中或开启桌宠角色</strong>
        <p>请先在桌宠界面唤醒或切换角色，之后这里会列出她记得的事项与待审核候选；上方「记忆设置」现在就可以提前调整。</p>
      </div>
    </div>

    <nav class="cm-tabs" aria-label="记忆视图" data-tabs-nav>
      <button type="button" class="memory-attention" data-memory-view="candidates" aria-pressed="false" hidden>
        <span class="cm-attention-icon" aria-hidden="true">${iconSvg(ICONS.inbox, 16)}</span>
        <span class="cm-attention-copy">
          <strong><span data-pending-count>0</span> 条记忆等你确认</strong>
          <small>逐条核对或改写后，才会正式加入已保存列表</small>
        </span>
        <span class="cm-attention-cta">逐条查看 ›</span>
      </button>
    </nav>

    <div class="cm-columns">
      <section class="cm-card settings-section cm-candidate-workspace" data-memory-pane="candidates" aria-label="${t("memory.review")}" hidden>
        <header class="cm-review-header">
          <button type="button" class="cm-btn cm-btn-quiet settings-secondary" data-memory-view="confirmed" aria-pressed="true" hidden>‹ 返回已保存记忆</button>
          <div class="cm-review-title-wrap">
            <h2 class="settings-section-heading">${t("memory.review")}</h2>
          </div>
          <div class="cm-candidate-pager">
            <button type="button" class="cm-pager-btn settings-secondary" data-candidate-prev aria-label="上一条候选">‹</button>
            <span class="cm-pager-count" data-candidate-progress></span>
            <button type="button" class="cm-pager-btn settings-secondary" data-candidate-next aria-label="下一条候选">›</button>
          </div>
        </header>
        <p class="cm-inline-note" data-candidates-status role="status" aria-live="polite"></p>
        <ul class="cm-list cm-candidate-quote-list" data-candidates role="listbox" aria-label="${t("memory.candidates")}"></ul>
        <div class="cm-detail cm-candidate-detail" data-candidate-editor hidden>
          <div class="cm-source-box">
            <span class="cm-source-label">来源与记录范围</span>
            <p class="cm-detail-text" data-candidate-details></p>
          </div>
          <p class="cm-review-hint">这是待确认的候选内容，尚未加入已保存记忆。请核对原意后决定是否记住。</p>
          <details class="cm-candidate-options">
            <summary>修改候选或更正已有记忆</summary>
            <div class="cm-candidate-options-body">
              <label class="cm-label settings-label" for="cm-candidate-edit">${t("memory.editCandidate")}</label>
              <textarea id="cm-candidate-edit" class="cm-input cm-textarea settings-input" data-candidate-edit rows="3"></textarea>
              <p class="settings-help cm-replacement-note" data-replacement-note></p>
              <div class="cm-actions settings-actions">
                <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-edit-candidate>${t("memory.save")}</button>
                <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-pick-replacement>${t("memory.chooseReplacement")}</button>
                <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-select-replacement>${t("memory.replace")}</button>
              </div>
            </div>
          </details>
          <div class="cm-actions settings-actions cm-decision-bar">
            <button type="button" class="cm-button cm-primary settings-secondary settings-primary" data-approve-candidate>${t("memory.approve")}</button>
            <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-reject-candidate>${t("memory.reject")}</button>
            <button type="button" class="cm-button cm-btn-ghost settings-secondary" data-candidate-later>稍后再看</button>
          </div>
        </div>
      </section>

      <section class="cm-card settings-section cm-saved-workspace" data-memory-pane="confirmed" aria-label="${t("memory.confirmed")}">
        <div class="cm-card-heading settings-section-copy">
          <div class="cm-section-bar">
            <h3 class="settings-section-heading">已保存的记忆 <span class="cm-count-pill" data-saved-count>0</span></h3>
            <span class="cm-section-submeta" data-saved-summary></span>
          </div>
          <p class="cm-inline-note" data-memories-status role="status" aria-live="polite"></p>
        </div>
        <ul class="cm-list" data-memories role="listbox" aria-label="${t("memory.confirmed")}"></ul>
        <div class="cm-detail cm-memory-editor" data-memory-editor hidden>
          <div class="cm-source-box">
            <div class="cm-source-head">
              <span class="cm-source-label">来源与版本</span>
              <button type="button" class="cm-btn cm-btn-ghost cm-btn-xs" data-close-memory-editor>收起</button>
            </div>
            <p class="cm-detail-text" data-memory-details></p>
          </div>
          <div class="cm-recorded-callout" data-recorded-callout hidden>
            <span>该条为低风险自动记录，尚未人工确认；需先确认后才可直接编辑正文。</span>
            <button type="button" class="cm-button cm-btn-accent-soft settings-secondary" data-confirm-recorded>确认这条记录</button>
          </div>
          <div class="cm-field-group">
            <label class="cm-label settings-label" for="cm-memory-edit">${t("memory.editMemory")}</label>
            <textarea id="cm-memory-edit" class="cm-input cm-textarea settings-input" data-memory-edit rows="3"></textarea>
          </div>
          <div class="cm-actions settings-actions cm-editor-actions">
            <button type="button" class="cm-button cm-btn-save settings-secondary" data-edit-memory>${t("memory.save")}</button>
            <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-disable-memory>${t("memory.disable")}</button>
            <button type="button" class="cm-button cm-btn-quiet settings-secondary" data-enable-memory hidden>${t("memory.enable")}</button>
            <button type="button" class="cm-button cm-btn-accent-soft settings-secondary" data-use-replacement hidden>${t("memory.useReplacement")}</button>
            <button type="button" class="cm-button cm-danger settings-secondary settings-danger cm-action-end" data-delete-memory>${t("memory.delete")}</button>
          </div>
        </div>
      </section>
    </div>

    <details class="memory-help">
      <summary>记忆与「她的想法」有什么不同？</summary>
      <div class="memory-help-grid">
        <div class="memory-help-item">
          <strong>她记得的（记忆）</strong>
          <p>保存关于你的具体事实与经历，可能出现偏差或过时，支持逐条核对、改写、停用与删除。</p>
        </div>
        <div class="memory-help-item">
          <strong>她的想法（理解）</strong>
          <p>结合对话与经历逐步形成的判断与关注点，独立管理，不会因为切换页面而互相转存。</p>
        </div>
      </div>
    </details>

    <p class="cm-status settings-status" data-status role="status" aria-live="polite"></p>
  </section>
`;

function isSnapshot(candidate) {
  return candidate !== null && typeof candidate === "object"
    && typeof candidate.memoryEnabled === "boolean"
    && Array.isArray(candidate.candidates) && Array.isArray(candidate.storedMemories)
    && typeof candidate.statusText === "string";
}

function normalizeSnapshot(candidate) {
  if (!isSnapshot(candidate)) return null;
  const hasActiveServant = typeof candidate.hasActiveServant === "boolean"
    ? candidate.hasActiveServant
    : candidate.statusText !== "请先选择角色。";
  return {
    memoryEnabled: candidate.memoryEnabled,
    autoRecordEpisodic: candidate.autoRecordEpisodic === true,
    hasActiveServant,
    scope: String(candidate.activeServantId ?? ""),
    candidates: candidate.candidates.map(item => ({
      id: String(item?.id ?? ""),
      text: String(item?.text ?? ""),
      hasReplacement: item?.hasReplacement === true,
    })),
    selectedCandidateId: typeof candidate.selectedCandidateId === "string" ? candidate.selectedCandidateId : "",
    candidateEditText: typeof candidate.candidateEditText === "string" ? candidate.candidateEditText : "",
    candidateDetails: typeof candidate.candidateDetails === "string" ? candidate.candidateDetails : "",
    storedMemories: candidate.storedMemories.map(item => ({
      id: String(item?.id ?? ""),
      text: String(item?.text ?? ""),
      isEnabled: item?.isEnabled === true,
      version: Number(item?.version ?? 1),
      recorded: item?.verification === "Recorded",
    })),
    selectedMemoryId: typeof candidate.selectedMemoryId === "string" ? candidate.selectedMemoryId : "",
    memoryEditText: typeof candidate.memoryEditText === "string" ? candidate.memoryEditText : "",
    memoryDetails: typeof candidate.memoryDetails === "string" ? candidate.memoryDetails : "",
    statusText: candidate.statusText,
    candidatesStatusText: typeof candidate.candidatesStatusText === "string" ? candidate.candidatesStatusText : "",
    storedMemoriesStatusText: typeof candidate.storedMemoriesStatusText === "string" ? candidate.storedMemoriesStatusText : "",
    isBusy: candidate.isBusy === true,
  };
}

export async function mount(container, context) {
  container.innerHTML = MARKUP;
  const page = container.querySelector(".cm-page");
  const link = document.createElement("link");
  link.rel = "stylesheet";
  link.href = new URL("./conversation-memory.css", import.meta.url).href;
  link.dataset.settingsOwner = OWNER;
  document.head.append(link);

  const errorBar = page.querySelector("[data-error-bar]");
  const errorEl = page.querySelector("[data-error]");
  const statusEl = page.querySelector("[data-status]");
  const enabledInput = page.querySelector("#cm-enabled");
  const autoRecordInput = page.querySelector("#cm-auto-record");
  const confirmRecorded = page.querySelector("[data-confirm-recorded]");
  const recordedCallout = page.querySelector("[data-recorded-callout]");
  const candidatesList = page.querySelector("[data-candidates]");
  const memoriesList = page.querySelector("[data-memories]");
  const candidatesStatus = page.querySelector("[data-candidates-status]");
  const memoriesStatus = page.querySelector("[data-memories-status]");
  const savedSummaryEl = page.querySelector("[data-saved-summary]");
  const candidateDetails = page.querySelector("[data-candidate-details]");
  const memoryDetails = page.querySelector("[data-memory-details]");
  const candidateEdit = page.querySelector("[data-candidate-edit]");
  const memoryEdit = page.querySelector("[data-memory-edit]");
  const confirmBox = page.querySelector("[data-delete-confirm]");
  const settingsBtn = page.querySelector("[data-memory-settings]");
  const settingsPanel = page.querySelector("[data-memory-settings-panel]");
  const noRoleCard = page.querySelector("[data-no-role]");
  const statePill = page.querySelector("[data-memory-state-pill]");
  const statePillText = page.querySelector("[data-memory-state-text]");
  const tabsNav = page.querySelector("[data-tabs-nav]");
  const disableMemBtn = page.querySelector("[data-disable-memory]");
  const enableMemBtn = page.querySelector("[data-enable-memory]");
  const saveMemBtn = page.querySelector("[data-edit-memory]");

  const initialSettingsOpen = context.state?.settingsOpen === true;
  settingsPanel.hidden = !initialSettingsOpen;
  settingsBtn.setAttribute("aria-expanded", String(initialSettingsOpen));

  let snapshot = null;
  let disposed = false;
  let unsubscribeTheme = null;
  let lastDirty;
  let view = context.state?.view === "candidates" ? "candidates" : "confirmed";
  let draftScope = context.state?.scope;
  let memoryEditorId = context.state?.memoryEditorId || "";
  const editDrafts = new Map();
  const editBases = new Map(Array.isArray(context.state?.editBases) ? context.state.editBases : []);
  for (const entry of Array.isArray(context.state?.edits) ? context.state.edits : []) {
    if (Array.isArray(entry) && typeof entry[0] === "string" && typeof entry[1] === "string") {
      editDrafts.set(entry[0], entry[1]);
    }
  }

  function renderView() {
    const emptyWithoutRole = snapshot !== null && !snapshot.hasActiveServant
      && snapshot.storedMemories.length === 0 && snapshot.candidates.length === 0;
    const hasPendingCandidates = (snapshot?.candidates.length ?? 0) > 0;
    for (const button of page.querySelectorAll("[data-memory-view]")) {
      const targetView = button.dataset.memoryView;
      button.setAttribute("aria-pressed", String(targetView === view));
      button.hidden = targetView === "confirmed"
        ? view === "confirmed"
        : view === "candidates" || !hasPendingCandidates;
    }
    tabsNav.hidden = snapshot === null || emptyWithoutRole || view === "candidates" || !hasPendingCandidates;
    for (const panel of page.querySelectorAll("[data-memory-pane]")) {
      panel.hidden = snapshot === null || emptyWithoutRole || panel.dataset.memoryPane !== view;
    }
    page.querySelector("[data-edit-status]").hidden = editDrafts.size === 0;
    const dirty = editDrafts.size > 0;
    if (dirty !== lastDirty) {
      lastDirty = dirty;
      context.onDirtyChanged?.(dirty);
    }
  }

  for (const button of page.querySelectorAll("[data-memory-view]")) {
    button.addEventListener("click", async () => {
      if (disposed || page.getAttribute("aria-busy") === "true") return;
      view = button.dataset.memoryView;
      renderView();
      if (view === "candidates" && snapshot?.candidates.length && !snapshot.selectedCandidateId) {
        await send("memory.selectCandidate", { candidateId: snapshot.candidates[0].id });
      }
    });
  }

  for (const [selector, step] of [["[data-candidate-prev]", -1], ["[data-candidate-next]", 1]]) {
    page.querySelector(selector).addEventListener("click", () => {
      if (!snapshot?.candidates.length) return;
      const index = Math.max(0, snapshot.candidates.findIndex(item => item.id === snapshot.selectedCandidateId));
      const next = (index + step + snapshot.candidates.length) % snapshot.candidates.length;
      void send("memory.selectCandidate", { candidateId: snapshot.candidates[next].id });
    });
  }

  function preserveEdit(kind, input, id) {
    if (disposed || !id) return;
    const items = kind === "candidate" ? snapshot.candidates : snapshot.storedMemories;
    const saved = items.find(item => item.id === id)?.text;
    const key = `${kind}:${id}`;
    if (input.value.trim() === saved) {
      editDrafts.delete(key);
      editBases.delete(key);
    } else {
      if (!editBases.has(key)) {
        const item = items.find(entry => entry.id === id);
        editBases.set(key, kind === "memory" ? item?.version : item?.text);
      }
      editDrafts.set(key, input.value);
    }
    renderView();
    syncDisabled();
  }

  candidateEdit.addEventListener("input", () => preserveEdit("candidate", candidateEdit, snapshot?.selectedCandidateId));
  memoryEdit.addEventListener("input", () => preserveEdit("memory", memoryEdit, snapshot?.selectedMemoryId));

  function renderEdit(kind, input, id, text) {
    const key = `${kind}:${id}`;
    input.value = editDrafts.has(key) ? editDrafts.get(key) : text;
  }

  function presentFailure(errorText) {
    errorEl.textContent = typeof errorText === "string" && errorText.length > 0
      ? errorText
      : t("memory.unavailable");
    errorEl.hidden = false;
    errorBar.hidden = false;
    page.dataset.state = "error";
    renderStatePill();
    renderView();
    setBusy(false);
  }

  // 禁用态的唯一出口：busy 优先，其次按当前选中项裁决。
  function syncDisabled() {
    const busy = page.getAttribute("aria-busy") === "true";
    for (const control of page.querySelectorAll("button, input, textarea")) control.disabled = busy;
    enabledInput.disabled = busy || snapshot === null;
    autoRecordInput.disabled = busy || !snapshot || (!snapshot.memoryEnabled && !snapshot.autoRecordEpisodic);
    if (busy || snapshot === null) return;

    const hasCandidate = snapshot.selectedCandidateId.length > 0;
    for (const button of page.querySelectorAll(
      "[data-edit-candidate],[data-approve-candidate],[data-reject-candidate],[data-pick-replacement]")) {
      button.disabled = !hasCandidate;
    }
    const candidateCount = snapshot.candidates.length;
    page.querySelector("[data-candidate-prev]").disabled = candidateCount <= 1;
    page.querySelector("[data-candidate-next]").disabled = candidateCount <= 1;

    const hasMemory = snapshot.selectedMemoryId.length > 0;
    page.querySelector("[data-select-replacement]").disabled = !hasCandidate || !hasMemory;
    page.querySelector("[data-use-replacement]").disabled = !hasCandidate || !hasMemory;
    for (const button of page.querySelectorAll(
      "[data-edit-memory],[data-enable-memory],[data-disable-memory],[data-delete-memory]")) {
      button.disabled = !hasMemory;
    }

    for (const [kind, id, items] of [["candidate", snapshot.selectedCandidateId, snapshot.candidates], ["memory", snapshot.selectedMemoryId, snapshot.storedMemories]]) {
      const key = `${kind}:${id}`;
      const item = items.find(entry => entry.id === id);
      const stale = editDrafts.has(key) && editBases.get(key) !== (kind === "memory" ? item?.version : item?.text);
      const editBtn = page.querySelector(kind === "memory" ? "[data-edit-memory]" : "[data-edit-candidate]");
      editBtn.disabled = !id || stale || item?.recorded === true;
      if (kind === "memory") {
        editBtn.classList.toggle("is-dirty", editDrafts.has(key) && !stale && item?.recorded !== true);
      }
    }
    memoryEdit.disabled = snapshot.storedMemories.some(item => item.id === snapshot.selectedMemoryId && item.recorded);
  }

  function setBusy(busy) {
    page.setAttribute("aria-busy", busy ? "true" : "false");
    syncDisabled();
  }

  function badge(text, extra) {
    const span = document.createElement("span");
    span.className = "cm-badge" + extra;
    span.textContent = text;
    return span;
  }

  // 列表项正文一律使用 textContent：记忆与候选内容属于不可信用户输入，严禁走 innerHTML。
  function renderList(list, items, selectedId, onActivate) {
    list.replaceChildren();
    if (items.length === 0) {
      const empty = document.createElement("li");
      empty.className = "cm-empty settings-empty";
      empty.textContent = t("memory.empty");
      list.append(empty);
      return;
    }
    const visible = list === candidatesList
      ? items.filter(item => item.id === (snapshot.selectedCandidateId || items[0]?.id))
      : items;
    for (const item of visible) {
      const row = document.createElement("li");
      row.className = "cm-list-item"
        + (item.id === selectedId ? " is-selected" : "")
        + (list === memoriesList && item.isEnabled === false ? " is-paused" : "");
      row.setAttribute("role", "option");
      row.setAttribute("aria-selected", item.id === selectedId ? "true" : "false");

      const button = document.createElement("button");
      button.type = "button";
      button.className = "cm-list-button";

      const textLine = document.createElement("span");
      textLine.className = "cm-item-text";
      textLine.textContent = item.text;
      button.append(textLine);

      const hasBadges = item.hasReplacement === true || item.isEnabled === false || Number.isFinite(item.version);
      if (hasBadges) {
        const badgeRow = document.createElement("span");
        badgeRow.className = "cm-badge-row";
        if (item.hasReplacement === true) badgeRow.append(badge(t("memory.replacement"), " cm-badge-accent"));
        if (item.isEnabled === false) badgeRow.append(badge(t("memory.disabled"), " cm-badge-muted"));
        if (Number.isFinite(item.version)) {
          badgeRow.append(badge(item.recorded ? "自动记录 · 待确认" : "已确认", item.recorded ? " cm-badge-warn" : " cm-badge-ok"));
          badgeRow.append(badge(`第 ${item.version} 版`, " cm-badge-quiet"));
        }
        button.append(badgeRow);
      }

      button.addEventListener("click", () => onActivate(item.id));
      row.append(button);

      if (list === memoriesList) {
        const symbol = document.createElement("span");
        symbol.className = "cm-memory-symbol";
        symbol.setAttribute("aria-hidden", "true");
        symbol.innerHTML = iconSvg(ICONS.book, 15);
        row.prepend(symbol);

        const actions = document.createElement("div");
        actions.className = "cm-row-actions";
        const specs = [
          ["edit", "修改", ICONS.edit],
          ["toggle", item.isEnabled ? "暂不用于聊天" : "用于聊天", item.isEnabled ? ICONS.pause : ICONS.play],
          ["del", "删除", ICONS.trash]
        ];
        for (const [action, label, icon] of specs) {
          const control = document.createElement("button");
          control.type = "button";
          control.className = action === "del" ? "cm-row-danger" : "";
          control.setAttribute("aria-label", label);
          control.title = label;
          control.innerHTML = iconSvg(icon, 15);
          control.onclick = async () => {
            if (action === "toggle") {
              await send(item.isEnabled ? "memory.disableMemory" : "memory.enableMemory", { memoryId: item.id });
              return;
            }
            memoryEditorId = item.id;
            const next = await send("memory.selectMemory", { memoryId: item.id });
            if (!next) return;
            if (action === "del") page.querySelector("[data-delete-memory]").click();
            else memoryEdit.focus();
          };
          actions.append(control);
        }
        row.append(actions);
      }
      list.append(row);
    }
  }

  function renderStatePill() {
    if (snapshot === null) {
      if (page.dataset.state === "error") {
        statePill.dataset.tone = "danger";
        statePillText.textContent = "读取失败";
      } else {
        statePill.dataset.tone = "muted";
        statePillText.textContent = "读取中";
      }
      return;
    }
    if (!snapshot.hasActiveServant) {
      statePill.dataset.tone = "muted";
      statePillText.textContent = "未选择角色";
      return;
    }
    if (!snapshot.memoryEnabled) {
      statePill.dataset.tone = "muted";
      statePillText.textContent = "记忆已停用";
      return;
    }
    if (snapshot.autoRecordEpisodic) {
      statePill.dataset.tone = "accent";
      statePillText.textContent = "记忆已开启 · 自动记录";
      return;
    }
    statePill.dataset.tone = "ok";
    statePillText.textContent = "记忆已开启";
  }

  function render() {
    if (snapshot === null) return;
    if (draftScope !== snapshot.scope) {
      editDrafts.clear();
      editBases.clear();
      memoryEditorId = "";
      page.querySelector("[data-single-delete]")?.remove();
    }
    draftScope = snapshot.scope;
    page.querySelector("[data-pending-count]").textContent = String(snapshot.candidates.length);
    page.querySelector("[data-saved-count]").textContent = String(snapshot.storedMemories.length);

    const availableDrafts = new Set([
      ...snapshot.candidates.map(item => `candidate:${item.id}`),
      ...snapshot.storedMemories.map(item => `memory:${item.id}`),
    ]);
    for (const key of editDrafts.keys()) {
      if (!availableDrafts.has(key)) {
        editDrafts.delete(key);
        editBases.delete(key);
      }
    }
    for (const [kind, items] of [["candidate", snapshot.candidates], ["memory", snapshot.storedMemories]]) {
      for (const item of items) {
        const key = `${kind}:${item.id}`;
        if (editDrafts.get(key)?.trim() === item.text) {
          editDrafts.delete(key);
          editBases.delete(key);
        }
      }
    }

    enabledInput.checked = snapshot.memoryEnabled;
    autoRecordInput.checked = snapshot.autoRecordEpisodic;
    renderStatePill();

    noRoleCard.hidden = snapshot.hasActiveServant;
    const emptyWithoutRole = !snapshot.hasActiveServant && snapshot.storedMemories.length === 0;
    const pausedCount = snapshot.storedMemories.filter(item => !item.isEnabled).length;
    const recordedCount = snapshot.storedMemories.filter(item => item.recorded).length;
    const summaryParts = [];
    if (pausedCount > 0) summaryParts.push(`${pausedCount} 条暂未用于聊天`);
    if (recordedCount > 0) summaryParts.push(`${recordedCount} 条待确认`);
    savedSummaryEl.textContent = summaryParts.join(" · ");

    const index = Math.max(0, snapshot.candidates.findIndex(item => item.id === snapshot.selectedCandidateId));
    page.querySelector("[data-candidate-progress]").textContent = snapshot.candidates.length
      ? `${index + 1} / ${snapshot.candidates.length}`
      : "没有待确认的候选";

    candidatesStatus.hidden = !snapshot.candidatesStatusText
      || /^候选 \d+ 条$/.test(snapshot.candidatesStatusText)
      || snapshot.candidatesStatusText === "当前角色暂无待审核候选。"
      || (emptyWithoutRole && snapshot.candidatesStatusText === "请先选择角色。");

    memoriesStatus.hidden = !snapshot.storedMemoriesStatusText
      || /^已保存记忆 \d+ 条$/.test(snapshot.storedMemoriesStatusText)
      || snapshot.storedMemoriesStatusText === "当前角色暂无已保存记忆。"
      || (emptyWithoutRole && snapshot.storedMemoriesStatusText === "请先选择角色。");

    statusEl.hidden = !snapshot.statusText
      || (snapshot.statusText === `${snapshot.candidatesStatusText} · ${snapshot.storedMemoriesStatusText}` && !/失败/.test(snapshot.statusText))
      || (emptyWithoutRole && snapshot.statusText === "请先选择角色。");

    candidatesStatus.textContent = snapshot.candidatesStatusText;
    memoriesStatus.textContent = snapshot.storedMemoriesStatusText;
    statusEl.textContent = snapshot.statusText;
    statusEl.classList.toggle("is-error", /失败|不可用|不能为空|超过|无法|未完成|未保存/.test(snapshot.statusText));

    candidateDetails.textContent = snapshot.candidateDetails;
    memoryDetails.textContent = snapshot.memoryDetails;
    renderEdit("candidate", candidateEdit, snapshot.selectedCandidateId, snapshot.candidateEditText);
    renderEdit("memory", memoryEdit, snapshot.selectedMemoryId, snapshot.memoryEditText);

    page.querySelector("[data-candidate-editor]").hidden = !snapshot.selectedCandidateId;
    page.querySelector("[data-memory-editor]").hidden = !snapshot.selectedMemoryId || memoryEditorId !== snapshot.selectedMemoryId;
    page.querySelector("[data-use-replacement]").hidden = !snapshot.selectedCandidateId;

    const selectedMemory = snapshot.storedMemories.find(item => item.id === snapshot.selectedMemoryId);
    recordedCallout.hidden = !selectedMemory?.recorded;
    confirmRecorded.hidden = !selectedMemory?.recorded;
    disableMemBtn.hidden = selectedMemory ? !selectedMemory.isEnabled : false;
    enableMemBtn.hidden = selectedMemory ? selectedMemory.isEnabled : true;

    const candidate = snapshot.candidates.find(item => item.id === snapshot.selectedCandidateId);
    page.querySelector("[data-replacement-note]").textContent = candidate?.hasReplacement
      ? "此候选附有更正对象。确认前，请核对上方来源中的原记录与新内容。"
      : selectedMemory
      ? `已选定更正对象：${selectedMemory.text}`
      : "如需用此候选替换已有记忆，请先点「选择要更正的记忆」并在已保存列表选中一条记录；候选仍会保持选中。";

    renderList(candidatesList, snapshot.candidates, snapshot.selectedCandidateId, id =>
      send("memory.selectCandidate", { candidateId: id }));
    renderList(memoriesList, snapshot.storedMemories, snapshot.selectedMemoryId, id => {
      memoryEditorId = id;
      return send("memory.selectMemory", { memoryId: id });
    });

    const stale = [...editDrafts.keys()].find(key => {
      const [kind, id] = key.split(":");
      const item = (kind === "memory" ? snapshot.storedMemories : snapshot.candidates).find(entry => entry.id === id);
      return item && editBases.get(key) !== (kind === "memory" ? item.version : item.text);
    });
    page.querySelector("[data-stale-draft]").hidden = !stale;
    if (stale) {
      const [kind, id] = stale.split(":");
      const item = (kind === "memory" ? snapshot.storedMemories : snapshot.candidates).find(entry => entry.id === id);
      page.querySelector("[data-current-text]").textContent = `最新内容：${item.text}`;
      page.querySelector("[data-rebase-draft]").onclick = () => {
        editBases.set(stale, kind === "memory" ? item.version : item.text);
        render();
      };
    }

    renderView();
    syncDisabled();
  }

  // 失败后回读权威快照：不向前端暴露后端异常堆栈或内部错误码。
  async function reload() {
    try {
      const next = normalizeSnapshot(await context.request("memory.get", {}));
      if (!disposed && next !== null) {
        snapshot = next;
        render();
      }
    } catch { /* 回读失败时保留最后快照并显示顶部安全错误提示 */ }
  }

  async function send(type, payload = {}, failureText = t("memory.failed")) {
    if (disposed || (page.getAttribute("aria-busy") === "true" && snapshot !== null)) return null;
    if (snapshot === null) {
      page.dataset.state = "loading";
      renderStatePill();
    }
    setBusy(true);
    try {
      const next = normalizeSnapshot(await context.request(type, payload));
      if (disposed) return null;
      if (next === null) {
        presentFailure(failureText);
        return null;
      }
      snapshot = next;
      errorEl.hidden = true;
      errorBar.hidden = true;
      page.dataset.state = "ready";
      render();
      return snapshot;
    } catch {
      if (disposed) return null;
      await reload();
      presentFailure(failureText);
      return null;
    } finally {
      if (!disposed) setBusy(false);
    }
  }

  settingsBtn.addEventListener("click", () => {
    settingsPanel.hidden = !settingsPanel.hidden;
    settingsBtn.setAttribute("aria-expanded", String(!settingsPanel.hidden));
  });
  enabledInput.addEventListener("change", () => {
    void send("memory.setEnabled", { value: enabledInput.checked });
  });
  autoRecordInput.addEventListener("change", () => {
    void send("memory.setAutoRecord", { value: autoRecordInput.checked });
  });
  confirmRecorded.addEventListener("click", () => {
    const item = snapshot?.storedMemories.find(memory => memory.id === snapshot.selectedMemoryId);
    if (item?.recorded) void send("memory.confirmRecorded", { memoryId: item.id, version: item.version });
  });

  page.querySelector("[data-refresh]").addEventListener("click", () => { void send("memory.refresh"); });
  page.querySelector("[data-error-retry]").addEventListener("click", () => { void send("memory.refresh", {}, t("memory.unavailable")); });

  page.querySelector("[data-approve-candidate]").addEventListener("click", () => {
    if (snapshot?.selectedCandidateId) void send("memory.approveCandidate", { candidateId: snapshot.selectedCandidateId });
  });
  page.querySelector("[data-reject-candidate]").addEventListener("click", () => {
    if (snapshot?.selectedCandidateId) void send("memory.rejectCandidate", { candidateId: snapshot.selectedCandidateId });
  });
  page.querySelector("[data-candidate-later]").addEventListener("click", () => {
    view = "confirmed";
    renderView();
  });
  page.querySelector("[data-edit-candidate]").addEventListener("click", () => {
    if (snapshot?.selectedCandidateId) {
      void send("memory.editCandidate", { candidateId: snapshot.selectedCandidateId, text: candidateEdit.value });
    }
  });
  page.querySelector("[data-select-replacement]").addEventListener("click", () => {
    if (snapshot?.selectedCandidateId) {
      void send("memory.selectReplacement", { candidateId: snapshot.selectedCandidateId });
    }
  });
  page.querySelector("[data-pick-replacement]").addEventListener("click", () => {
    if (disposed || !snapshot?.selectedCandidateId) return;
    view = "confirmed";
    renderView();
    memoriesList.querySelector("button")?.focus();
  });
  page.querySelector("[data-use-replacement]").addEventListener("click", async () => {
    if (!snapshot?.selectedCandidateId || !snapshot?.selectedMemoryId) return;
    const next = await send("memory.selectReplacement", { candidateId: snapshot.selectedCandidateId });
    if (disposed || !next) return;
    view = "candidates";
    renderView();
    page.querySelector("[data-approve-candidate]").focus();
  });

  page.querySelector("[data-edit-memory]").addEventListener("click", () => {
    if (snapshot?.selectedMemoryId) {
      void send("memory.editMemory", { memoryId: snapshot.selectedMemoryId, text: memoryEdit.value });
    }
  });
  page.querySelector("[data-close-memory-editor]").addEventListener("click", () => {
    memoryEditorId = "";
    render();
  });
  page.querySelector("[data-enable-memory]").addEventListener("click", () => {
    if (snapshot?.selectedMemoryId) void send("memory.enableMemory", { memoryId: snapshot.selectedMemoryId });
  });
  page.querySelector("[data-disable-memory]").addEventListener("click", () => {
    if (snapshot?.selectedMemoryId) void send("memory.disableMemory", { memoryId: snapshot.selectedMemoryId });
  });
  page.querySelector("[data-delete-memory]").addEventListener("click", () => {
    if (!snapshot?.selectedMemoryId || page.querySelector("[data-single-delete]")) return;
    const memoryId = snapshot.selectedMemoryId;
    const scope = snapshot.scope;
    const box = document.createElement("div");
    box.className = "cm-confirm cm-confirm-danger";
    box.dataset.singleDelete = "";
    const text = document.createElement("p");
    text.textContent = "确定删除这条记忆？此操作无法撤销，原聊天记录会继续保留。";
    const row = document.createElement("div");
    row.className = "cm-actions settings-actions";
    // 保持 first-of-type 为确认删除、last-child 为取消，兼容现有无障碍及测试顺序。
    const yes = document.createElement("button");
    yes.type = "button";
    yes.className = "cm-button cm-danger cm-danger-solid settings-secondary settings-danger";
    yes.textContent = "确认删除";
    const no = document.createElement("button");
    no.type = "button";
    no.className = "cm-button cm-btn-quiet settings-secondary";
    no.textContent = "取消";
    yes.onclick = () => {
      box.remove();
      if (snapshot?.scope === scope) void send("memory.deleteMemory", { memoryId });
    };
    no.onclick = () => box.remove();
    row.append(yes, no);
    box.append(text, row);
    page.querySelector("[data-memory-editor]").append(box);
    no.focus();
  });

  page.querySelector("[data-delete-all]").addEventListener("click", () => {
    confirmBox.hidden = false;
    page.querySelector("[data-delete-confirm-btn]").focus();
  });
  page.querySelector("[data-delete-cancel]").addEventListener("click", () => {
    confirmBox.hidden = true;
  });
  page.querySelector("[data-delete-confirm-btn]").addEventListener("click", () => {
    confirmBox.hidden = true;
    void send("memory.deleteAll");
  });

  if (typeof context.onThemeChanged === "function") {
    unsubscribeTheme = context.onThemeChanged(() => { /* palette comes from shell CSS variables */ });
  }

  context.signal.addEventListener("abort", dispose, { once: true });

  function dispose() {
    if (disposed) return;
    disposed = true;
    if (typeof unsubscribeTheme === "function") unsubscribeTheme();
    link.remove();
    for (const control of page.querySelectorAll("button, input, textarea")) control.disabled = true;
    page.dataset.state = "disposed";
  }

  dispose.getState = () => ({
    view,
    settingsOpen: !settingsPanel.hidden,
    scope: draftScope,
    memoryEditorId,
    selectedCandidateId: snapshot?.selectedCandidateId,
    edits: [...editDrafts],
    editBases: [...editBases],
    dirty: editDrafts.size > 0
  });

  renderView();
  const fresh = await send("memory.refresh", {}, t("memory.unavailable"));
  if (!disposed && fresh && view === "candidates" && fresh.candidates.length && !fresh.selectedCandidateId) {
    const previous = fresh.scope === context.state?.scope && fresh.candidates.find(item => item.id === context.state.selectedCandidateId);
    await send("memory.selectCandidate", { candidateId: previous?.id ?? fresh.candidates[0].id });
  } else if (!disposed && fresh && fresh.scope === context.state?.scope && memoryEditorId && !fresh.selectedMemoryId
    && fresh.storedMemories.some(item => item.id === memoryEditorId)) {
    await send("memory.selectMemory", { memoryId: memoryEditorId });
  }
  return dispose;
}
