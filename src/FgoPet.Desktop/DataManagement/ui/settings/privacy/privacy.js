const zhCN = {
  "data.export": "导出用户数据",
  "data.exportHint": "导出对话记录、摘要、记忆候选、已确认记忆及脱敏内容元数据。不会包含 API Key、完整提示词、原始剧情文本和角色包资产。",
  "data.exportTo": "选择文件导出…",
  "data.backup": "私有备份与恢复",
  "data.backupHint": "生成包含可恢复应用数据、非敏感设置与角色包引用的 .fgopetbackup 私有包；不会包含 API Key、Agent 凭据、原始角色包资产和提示词。",
  "data.createBackup": "创建私有备份…",
  "data.restoreBackup": "从私有备份恢复…",
  "data.restoreGroup": "确认恢复私有备份",
  "data.restorePrompt": "校验备份包后应用将自动关闭，重新打开即可完成恢复。恢复会覆盖当前应用数据；API Key 与 Agent 凭据不会被恢复，进行中的 Agent 任务需人工复核且不会自动重派。",
  "data.confirmRestore": "确认恢复并退出",
  "data.cancel": "取消",
  "data.dangerSummary": "危险操作：清理全部用户数据",
  "data.deleteAll": "删除所有用户数据",
  "data.deleteHint": "永久删除全部对话、记忆、称呼偏好与模型连接元数据，操作不可撤销。专注与羁绊历史不受影响。",
  "data.deleteGroup": "确认删除所有用户数据",
  "data.deletePrompt": "确定要删除所有对话、记忆、称呼偏好和模型连接吗？此操作无法撤销。",
  "data.confirmDelete": "确认彻底删除",
  "data.unavailable": "此页面暂时不可用。",
  "data.failed": "操作未能完成，已重新读取当前状态；请重试。",
  "data.retry": "重试",
};
const t = key => zhCN[key] || key;

// 统一 Web 设置：本地数据与备份页（Privacy）。
// 命令（经 context.request 调用，pageId 由 root 自动注入）：
//   privacy.get / privacy.export / privacy.createBackup / privacy.restoreBackup / privacy.deleteAll
// 本页是最高危路径：删除与恢复都必须在页面内联二段式确认；文件位置一律由宿主原生 picker 决定，
// 页面不出现、也不传递任何本机路径。
const OWNER = "privacy";

const ICON_EXPORT = `<svg class="pp-icon" viewBox="0 0 20 20" fill="none" aria-hidden="true"><path d="M10 3.25v8.5m0 0-3.25-3.25M10 11.75l3.25-3.25M4.25 13.75v1.5a1.5 1.5 0 0 0 1.5 1.5h8.5a1.5 1.5 0 0 0 1.5-1.5v-1.5" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
const ICON_BACKUP = `<svg class="pp-icon" viewBox="0 0 20 20" fill="none" aria-hidden="true"><path d="M10 2.75 15.75 5v4.6c0 3.55-2.42 6.53-5.75 7.65-3.33-1.12-5.75-4.1-5.75-7.65V5L10 2.75Z" stroke="currentColor" stroke-width="1.65" stroke-linejoin="round"/><path d="M7.6 10.1 9.3 11.8l3.25-3.4" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
const ICON_TRASH = `<svg class="pp-icon" viewBox="0 0 20 20" fill="none" aria-hidden="true"><path d="M4.25 5.75h11.5M8 3.5h4M6.25 5.75l.65 9.6a1.5 1.5 0 0 0 1.5 1.4h3.2a1.5 1.5 0 0 0 1.5-1.4l.65-9.6" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
const ICON_WARN = `<svg class="pp-inline-icon" viewBox="0 0 16 16" fill="none" aria-hidden="true"><path d="M8 2.4 13.85 12.6a.9.9 0 0 1-.78 1.35H2.93a.9.9 0 0 1-.78-1.35L8 2.4Z" stroke="currentColor" stroke-width="1.45" stroke-linejoin="round"/><path d="M8 6.2v3.1m0 2.15h.01" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/></svg>`;
const ICON_CHEVRON = `<svg class="pp-chevron" viewBox="0 0 16 16" fill="none" aria-hidden="true"><path d="m6 4 4 4-4 4" stroke="currentColor" stroke-width="1.65" stroke-linecap="round" stroke-linejoin="round"/></svg>`;

const MARKUP = `
  <section class="pp-page settings-page-body" data-state="loading" aria-busy="true">
    <div class="pp-error-banner" data-error-banner hidden>
      <p class="pp-error" data-error role="alert" aria-live="assertive" hidden></p>
      <button type="button" class="pp-button pp-retry" data-retry>${t("data.retry")}</button>
    </div>

    <section class="pp-card" aria-label="${t("data.export")}">
      <div class="pp-card-head">
        <span class="pp-icon-bed pp-bed-sky" aria-hidden="true">${ICON_EXPORT}</span>
        <div class="pp-card-copy">
          <h2 class="pp-card-title">${t("data.export")}</h2>
          <p class="pp-note">${t("data.exportHint")}</p>
        </div>
      </div>
      <div class="pp-actions">
        <button type="button" class="pp-button pp-primary" data-export>${t("data.exportTo")}</button>
      </div>
      <p class="pp-status" data-export-status role="status" aria-live="polite"></p>
    </section>

    <section class="pp-card" aria-label="${t("data.backup")}">
      <div class="pp-card-head">
        <span class="pp-icon-bed pp-bed-sakura" aria-hidden="true">${ICON_BACKUP}</span>
        <div class="pp-card-copy">
          <h2 class="pp-card-title">${t("data.backup")}</h2>
          <p class="pp-note">${t("data.backupHint")}</p>
        </div>
      </div>
      <div class="pp-actions">
        <button type="button" class="pp-button pp-primary" data-create-backup>${t("data.createBackup")}</button>
        <button type="button" class="pp-button pp-soft-danger" data-restore-backup>${t("data.restoreBackup")}</button>
      </div>
      <p class="pp-status" data-backup-status role="status" aria-live="polite"></p>

      <div class="pp-confirm pp-confirm-warn" data-restore-confirm hidden role="group" aria-label="${t("data.restoreGroup")}">
        <div class="pp-confirm-head">${ICON_WARN}<span>${t("data.restoreGroup")}</span></div>
        <p>${t("data.restorePrompt")}</p>
        <div class="pp-actions">
          <button type="button" class="pp-button pp-danger-solid" data-restore-confirm-btn>${t("data.confirmRestore")}</button>
          <button type="button" class="pp-button pp-ghost" data-restore-cancel>${t("data.cancel")}</button>
        </div>
      </div>
    </section>

    <details class="pp-maintenance">
      <summary class="pp-maintenance-summary">
        <span class="pp-summary-main">
          <span class="pp-summary-dot" aria-hidden="true"></span>
          <span>${t("data.dangerSummary")}</span>
        </span>
        ${ICON_CHEVRON}
      </summary>
      <section class="pp-card pp-card-danger" aria-label="${t("data.deleteAll")}">
        <div class="pp-card-head">
          <span class="pp-icon-bed pp-bed-danger" aria-hidden="true">${ICON_TRASH}</span>
          <div class="pp-card-copy">
            <h2 class="pp-danger-title">${t("data.deleteAll")}</h2>
            <p class="pp-note">${t("data.deleteHint")}</p>
          </div>
        </div>
        <div class="pp-actions">
          <button type="button" class="pp-button pp-danger" data-delete-all>${ICON_TRASH}<span>${t("data.deleteAll")}</span></button>
        </div>
        <p class="pp-status" data-delete-status role="status" aria-live="polite"></p>

        <div class="pp-confirm pp-confirm-danger" data-delete-confirm hidden role="group" aria-label="${t("data.deleteGroup")}">
          <div class="pp-confirm-head">${ICON_WARN}<span>${t("data.deleteGroup")}</span></div>
          <p>${t("data.deletePrompt")}</p>
          <div class="pp-actions">
            <button type="button" class="pp-button pp-danger-solid" data-delete-confirm-btn>${t("data.confirmDelete")}</button>
            <button type="button" class="pp-button pp-ghost" data-delete-cancel>${t("data.cancel")}</button>
          </div>
        </div>
      </section>
    </details>
  </section>
`;

function isSnapshot(candidate) {
  return candidate !== null && typeof candidate === "object"
    && typeof candidate.exportStatusText === "string"
    && typeof candidate.backupStatusText === "string"
    && typeof candidate.deleteStatusText === "string"
    && typeof candidate.canExport === "boolean"
    && typeof candidate.canCreateBackup === "boolean"
    && typeof candidate.canRestoreBackup === "boolean";
}

function normalizeSnapshot(candidate) {
  if (!isSnapshot(candidate)) return null;
  return {
    exportStatusText: candidate.exportStatusText,
    backupStatusText: candidate.backupStatusText,
    deleteStatusText: candidate.deleteStatusText,
    canExport: candidate.canExport,
    canCreateBackup: candidate.canCreateBackup,
    canRestoreBackup: candidate.canRestoreBackup,
    isBusy: candidate.isBusy === true,
  };
}

export async function mount(container, context) {
  container.innerHTML = MARKUP;
  const page = container.querySelector(".pp-page");
  const link = document.createElement("link");
  link.rel = "stylesheet";
  link.href = new URL("./privacy.css", import.meta.url).href;
  link.dataset.settingsOwner = OWNER;
  document.head.append(link);

  const errorBanner = page.querySelector("[data-error-banner]");
  const errorEl = page.querySelector("[data-error]");
  const retryButton = page.querySelector("[data-retry]");
  const exportStatus = page.querySelector("[data-export-status]");
  const backupStatus = page.querySelector("[data-backup-status]");
  const deleteStatus = page.querySelector("[data-delete-status]");
  const exportButton = page.querySelector("[data-export]");
  const createBackupButton = page.querySelector("[data-create-backup]");
  const restoreButton = page.querySelector("[data-restore-backup]");
  const deleteAllButton = page.querySelector("[data-delete-all]");
  const restoreConfirm = page.querySelector("[data-restore-confirm]");
  const deleteConfirm = page.querySelector("[data-delete-confirm]");

  let snapshot = null;
  let disposed = false;
  let unsubscribeTheme = null;

  // 禁用态的唯一出口：busy 优先，其次服务可用性。未成功读到快照时仅允许重试。
  function syncDisabled() {
    const busy = page.getAttribute("aria-busy") === "true";
    for (const control of page.querySelectorAll("button")) control.disabled = busy;
    if (busy) return;
    if (snapshot === null) {
      exportButton.disabled = true;
      createBackupButton.disabled = true;
      restoreButton.disabled = true;
      deleteAllButton.disabled = true;
      retryButton.disabled = false;
      return;
    }
    exportButton.disabled = !snapshot.canExport;
    createBackupButton.disabled = !snapshot.canCreateBackup;
    restoreButton.disabled = !snapshot.canRestoreBackup;
  }

  function setBusy(busy) {
    page.setAttribute("aria-busy", busy ? "true" : "false");
    syncDisabled();
  }

  function presentFailure(errorText) {
    errorEl.textContent = typeof errorText === "string" && errorText.length > 0
      ? errorText : t("data.unavailable");
    errorEl.hidden = false;
    errorBanner.hidden = false;
    page.dataset.state = "error";
    setBusy(false);
  }

  function render() {
    if (snapshot === null) return;
    // 状态文案来自后端（VM / 服务），一律用 textContent，绝不注入为 HTML。
    exportStatus.textContent = snapshot.exportStatusText;
    backupStatus.textContent = snapshot.backupStatusText;
    deleteStatus.textContent = snapshot.deleteStatusText;
    syncDisabled();
  }

  // 失败后回读权威快照：错误码（error.message）是给日志的，不能直接呈现给用户，
  // 页面只给可读的一句话，并用最新快照覆盖本地状态。
  async function reload() {
    try {
      const next = normalizeSnapshot(await context.request("privacy.get", {}));
      if (!disposed && next !== null) { snapshot = next; render(); }
    } catch { /* 回读失败时保留上一次快照；错误横幅已经给出提示。 */ }
  }

  async function send(type, failureText = t("data.failed")) {
    if (disposed) return null;
    setBusy(true);
    try {
      const next = normalizeSnapshot(await context.request(type, {}));
      if (disposed || next === null) return null;
      snapshot = next;
      errorEl.textContent = "";
      errorEl.hidden = true;
      errorBanner.hidden = true;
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

  retryButton.addEventListener("click", () => { void send("privacy.get", t("data.unavailable")); });
  exportButton.addEventListener("click", () => { void send("privacy.export"); });
  createBackupButton.addEventListener("click", () => { void send("privacy.createBackup"); });

  // 恢复与删除全部都是最高危操作：一律页面内联二段式确认，不用 window.confirm。
  restoreButton.addEventListener("click", () => {
    restoreConfirm.hidden = false;
    page.querySelector("[data-restore-confirm-btn]").focus();
  });
  page.querySelector("[data-restore-cancel]").addEventListener("click", () => { restoreConfirm.hidden = true; });
  page.querySelector("[data-restore-confirm-btn]").addEventListener("click", () => {
    restoreConfirm.hidden = true;
    void send("privacy.restoreBackup");
  });

  deleteAllButton.addEventListener("click", () => {
    deleteConfirm.hidden = false;
    page.querySelector("[data-delete-confirm-btn]").focus();
  });
  page.querySelector("[data-delete-cancel]").addEventListener("click", () => { deleteConfirm.hidden = true; });
  page.querySelector("[data-delete-confirm-btn]").addEventListener("click", () => {
    deleteConfirm.hidden = true;
    void send("privacy.deleteAll");
  });

  if (typeof context.onThemeChanged === "function") {
    unsubscribeTheme = context.onThemeChanged(() => { /* palette comes from root.css and light-dark() tokens */ });
  }

  context.signal.addEventListener("abort", dispose, { once: true });

  function dispose() {
    if (disposed) return;
    disposed = true;
    if (typeof unsubscribeTheme === "function") unsubscribeTheme();
    link.remove();
    for (const control of page.querySelectorAll("button")) control.disabled = true;
    page.dataset.state = "disposed";
  }

  await send("privacy.get", t("data.unavailable"));
  return dispose;
}
