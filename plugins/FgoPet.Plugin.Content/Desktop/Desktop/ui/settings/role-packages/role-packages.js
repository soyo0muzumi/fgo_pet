const ICONS = {
  search: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="11" cy="11" r="7"/><path d="m20 20-3.5-3.5"/></svg>`,
  clear: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M18 6 6 18"/><path d="m6 6 12 12"/></svg>`,
  refresh: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M21 12a9 9 0 0 0-9-9 9.75 9.75 0 0 0-6.74 2.74L3 8"/><path d="M3 3v5h5"/><path d="M3 12a9 9 0 0 0 9 9 9.75 9.75 0 0 0 6.74-2.74L21 16"/><path d="M16 16h5v5"/></svg>`,
  folderOpen: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m6 14 1.5-2.9A2 2 0 0 1 9.24 10H20a2 2 0 0 1 1.94 2.5l-1.54 6a2 2 0 0 1-1.95 1.5H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h3.9a2 2 0 0 1 1.69.9l.81 1.2a2 2 0 0 0 1.67.9H18a2 2 0 0 1 2 2v2"/></svg>`,
  packagePlus: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M16 16h6"/><path d="M19 13v6"/><path d="M21 10V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l2-1.14"/><path d="m7.5 4.27 9 5.15"/><polyline points="3.29 7 12 12 20.71 7"/><line x1="12" y1="22" x2="12" y2="12"/></svg>`,
  shieldCheck: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z"/><path d="m9 12 2 2 4-4"/></svg>`,
  userRound: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="8" r="4.2"/><path d="M4.5 20a7.5 7.5 0 0 1 15 0"/></svg>`,
  chevronRight: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m9 18 6-6-6-6"/></svg>`,
  arrowRight: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5 12h14"/><path d="m13 6 6 6-6 6"/></svg>`,
  sparkles: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M11.017 2.814a1 1 0 0 1 1.966 0l1.051 5.558a2 2 0 0 0 1.594 1.594l5.558 1.051a1 1 0 0 1 0 1.966l-5.558 1.051a2 2 0 0 0-1.594 1.594l-1.051 5.558a1 1 0 0 1-1.966 0l-1.051-5.558a2 2 0 0 0-1.594-1.594l-5.558-1.051a1 1 0 0 1 0-1.966l5.558-1.051a2 2 0 0 0 1.594-1.594z"/></svg>`,
  trash: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 6h18"/><path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6"/><path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"/></svg>`,
  rotateCcw: `<svg class="rp-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5"/></svg>`,
};

const zhCN = {
  "characters.lead": "管理已安装的桌面陪伴角色、切换立绘造型与专属称呼，或导入本地纯数据角色包。",
  "characters.pureData": "纯数据格式",
  "characters.busy": "处理中…",
  "characters.reload": "重新加载",
  "characters.catalog": "角色包列表",
  "characters.search": "搜索角色或包 ID",
  "characters.searchHint": "搜索角色名称或包 ID…",
  "characters.clearSearch": "清空搜索",
  "characters.importTitle": "导入本地角色包",
  "characters.chooseFile": "选择本地文件",
  "characters.noFile": "尚未选择 .fgopetpack 文件",
  "characters.install": "校验并安装",
  "characters.scan": "重新扫描",
  "characters.empty": "没有找到匹配的角色包",
  "characters.emptyHint": "尝试清空搜索关键词，或从上方选择一个本地 .fgopetpack 文件安装。",
  "characters.safety": "仅校验并安装所选本地 .fgopetpack 纯数据文件，不执行包内代码，内容亦不会自动上传；「来源未验证」不代表官方或商店认证。",
  "characters.companionLinkTitle": "桌宠外观与展示设置",
  "characters.companionLinkDesc": "前往调整当前立绘缩放比例、置顶显示与闲置收起",
  "characters.detail": "角色包详情",
  "characters.backAria": "返回角色包列表",
  "characters.back": "返回角色列表",
  "characters.preview": "暂无立绘",
  "characters.removed": "该角色包当前不可用，请返回列表重新扫描。",
  "characters.sections": "角色详情分组",
  "characters.looks": "外观与切换",
  "characters.addressSettings": "专属称呼",
  "characters.info": "信息与设置",
  "characters.availableLooks": "可用外观",
  "characters.folder": "打开目录",
  "characters.folderDetail": "打开所在文件夹",
  "characters.useLook": "设为当前角色",
  "characters.uninstall": "卸载此版本",
  "characters.address": "对你的专属称呼",
  "characters.addressHint": "设置此角色在桌面互动与对话中对你的称呼，独立于全局「你的称呼」。",
  "characters.addressSource": "称呼方式",
  "characters.packageDefault": "沿用角色包默认",
  "characters.packageDefaultDesc": "跟随下方角色包声明的默认称呼",
  "characters.customAddress": "输入自定义称呼",
  "characters.custom": "自定义专属称呼",
  "characters.customDesc": "仅针对当前角色覆盖对你的称呼",
  "characters.customPlaceholder": "例如：御主 / 前辈 / 昵称",
  "characters.saveAddress": "保存称呼",
  "characters.saveAddressHint": "修改后需点击「保存称呼」才会写入本机配置。",
  "characters.metadataTitle": "角色包元数据",
  "characters.id": "角色包 ID",
  "characters.version": "版本",
  "characters.source": "来源声明",
  "characters.compat": "兼容要求",
  "characters.state": "当前状态",
  "characters.settings": "包内扩展设置",
  "characters.settingsHint": "由当前角色包声明，修改后点击「保存包内设置」写入本机配置。",
  "characters.noSettings": "此角色包未声明可配置选项。",
  "characters.saveSettings": "保存包内设置",
  "characters.failed": "操作未能完成，请重试。",
  "characters.unnamed": "未命名角色",
  "characters.unknownVersion": "未知版本",
  "characters.active": "陪伴中",
  "characters.embedded": "内置角色",
  "characters.installed": "已安装",
  "characters.details": "管理角色",
  "characters.look": "外观",
  "characters.selected": "当前使用中",
  "characters.unavailable": "角色包不可用",
  "characters.activePackage": "当前已设为桌面陪伴角色",
  "characters.inactivePackage": "当前未在桌面展示",
  "characters.activeBadge": "陪伴中",
  "characters.inactiveBadge": "未启用",
  "characters.available": "文件完整，可正常使用",
  "characters.unavailableNow": "当前不可用",
  "characters.unspecified": "未声明",
  "characters.notice": "角色包提示",
  "characters.actionFailed": "操作未生效，请检查当前状态后重试。",
  "characters.refreshed": "操作未能完成，已重新同步最新角色包列表。",
  "characters.refreshFailed": "操作未能完成，且无法确认最新状态，请点击重新加载。",
  "characters.pendingRefreshed": "先前的草稿修改未提交，已重新同步当前状态。",
  "characters.pendingFailed": "无法提交先前的更改且刷新失败，请点击重新加载。",
  "characters.stateFailed": "无法读取角色包状态，请重试。",
  "characters.styleFailed": "页面样式加载失败，请重新打开设置页面。",
  "characters.catalogFailed": "角色包列表加载失败，请重试。",
  "characters.character": "角色",
  "characters.thisPackage": "该角色包",
  "characters.meta": "版本 {version} · {count} 个外观",
  "characters.versionValue": "版本 {version}",
  "characters.previewName": "{name} 预览图",
  "characters.defaultAddress": "角色包声明：{name}",
  "characters.uninstallPrompt": "确认卸载「{name}」（版本 {version}）？\n卸载后会移除该版本包文件，可在需要时重新导入。",
  "characters.uninstallEmbeddedHint": "内置角色随应用提供，不支持卸载",
};

const t = (key, values = {}) => (zhCN[key] || key).replace(/\{(\w+)\}/g, (match, name) => (values[name] === undefined ? match : String(values[name])));

const PAGE_ID = "RolePackages";
const MAX_PREVIEW_LENGTH = 2_000_000;

function buildMarkup(canPersonalization) {
  return `
    <div class="rp-page settings-page-body" data-role-packages-page data-state="loading">
      <div class="rp-feedback" aria-live="polite" aria-atomic="true">
        <p class="settings-status" data-status role="status" hidden></p>
        <div class="rp-error-banner" data-error-banner hidden>
          <p class="settings-status is-error" data-error role="alert" aria-live="assertive" hidden></p>
          <button class="rp-button rp-btn-sm settings-secondary" type="button" data-retry hidden>${ICONS.rotateCcw}<span>${t("characters.reload")}</span></button>
        </div>
        <div class="rp-diagnostic" data-diagnostic hidden>
          <strong data-diagnostic-heading></strong>
          <p data-diagnostic-text></p>
        </div>
      </div>

      <section class="rp-catalog" data-route="catalog" aria-label="${t("characters.catalog")}">
        <header class="rp-header">
          <p class="rp-lead">${t("characters.lead")}</p>
          <div class="rp-header-meta">
            <span class="rp-pill rp-pill--accent" data-busy hidden>${t("characters.busy")}</span>
            <span class="rp-pill rp-pill--ok" data-scan-status></span>
            <span class="rp-pill">${ICONS.shieldCheck}<span>${t("characters.pureData")}</span></span>
          </div>
        </header>

        <section class="rp-panel rp-toolbar settings-toolbar" aria-label="${t("characters.importTitle")}">
          <div class="rp-search-row">
            <label class="rp-search-box settings-field">
              <span class="rp-search-icon" aria-hidden="true">${ICONS.search}</span>
              <span class="rp-visually-hidden">${t("characters.search")}</span>
              <input class="rp-search-input settings-input" type="search" data-catalog-search maxlength="256" autocomplete="off" placeholder="${t("characters.searchHint")}">
              <button class="rp-clear-btn" type="button" data-clear-search aria-label="${t("characters.clearSearch")}" hidden>${ICONS.clear}</button>
            </label>
            <button class="rp-button rp-btn-ghost settings-secondary" type="button" data-rescan>${ICONS.refresh}<span>${t("characters.scan")}</span></button>
          </div>

          <div class="rp-import-strip">
            <div class="rp-import-info">
              <span class="rp-import-label">${ICONS.packagePlus}<span>${t("characters.importTitle")}</span></span>
              <span class="rp-file-name settings-help" data-selected-file-name data-has-file="false">${t("characters.noFile")}</span>
            </div>
            <div class="rp-import-actions settings-actions">
              <button class="rp-button rp-file-picker rp-btn-soft settings-secondary" type="button" data-select-file>${t("characters.chooseFile")}</button>
              <button class="rp-button rp-primary settings-primary" type="button" data-install-package disabled>${t("characters.install")}</button>
            </div>
          </div>

          <p class="rp-safety-note">${t("characters.safety")}</p>
        </section>

        <div class="rp-package-grid" data-package-list></div>

        <div class="rp-empty-card settings-empty" data-catalog-empty hidden>
          <p class="rp-empty-title">${t("characters.empty")}</p>
          <p class="rp-empty-desc">${t("characters.emptyHint")}</p>
        </div>

        <button class="rp-crosslink settings-secondary" type="button" data-back-to-personalization ${canPersonalization ? "" : "hidden"}>
          <span class="rp-crosslink-copy">
            <strong>${t("characters.companionLinkTitle")}</strong>
            <small>${t("characters.companionLinkDesc")}</small>
          </span>
          <span class="rp-crosslink-arrow">${ICONS.chevronRight}</span>
        </button>
      </section>

      <section class="rp-detail" data-route="detail" aria-label="${t("characters.detail")}" hidden>
        <div class="rp-detail-topbar">
          <button class="rp-back-button settings-secondary" type="button" data-back-to-catalog aria-label="${t("characters.backAria")}">‹ ${t("characters.back")}</button>
          <span class="rp-pill rp-pill--accent" data-detail-busy hidden>${t("characters.busy")}</span>
        </div>

        <header class="rp-panel rp-detail-header" data-detail-header>
          <div class="rp-detail-art">
            <img class="rp-detail-preview" data-detail-preview alt="${t("characters.preview")}" hidden>
            <div class="rp-detail-fallback" data-detail-fallback>
              ${ICONS.userRound}
              <span>${t("characters.preview")}</span>
            </div>
          </div>
          <div class="rp-detail-copy">
            <div class="rp-detail-name-row">
              <h2 data-detail-name></h2>
              <span class="rp-pill rp-pill--sm" data-detail-active-pill></span>
            </div>
            <div class="rp-detail-badges">
              <span class="rp-detail-ver" data-detail-version></span>
              <span class="rp-badge" data-detail-source></span>
            </div>
            <p class="rp-detail-summary" data-detail-summary></p>
            <p class="rp-detail-unavailable" data-detail-unavailable hidden>${t("characters.removed")}</p>
          </div>
        </header>

        <nav class="rp-tabs" aria-label="${t("characters.sections")}">
          <button class="rp-tab-btn settings-secondary" type="button" data-section="appearance">${t("characters.looks")}</button>
          <button class="rp-tab-btn settings-secondary" type="button" data-section="address">${t("characters.addressSettings")}</button>
          <button class="rp-tab-btn settings-secondary" type="button" data-section="packageInfo">${t("characters.info")}</button>
        </nav>

        <div class="rp-section-panel" data-section-panel="appearance">
          <section class="rp-panel rp-card settings-section">
            <div class="rp-card-heading settings-section-copy">
              <div>
                <h3 class="settings-section-heading">${t("characters.availableLooks")}</h3>
                <p data-active-status></p>
              </div>
              <button class="rp-button rp-btn-soft rp-btn-sm settings-secondary" type="button" data-open-detail-folder>${ICONS.folderOpen}<span>${t("characters.folder")}</span></button>
            </div>
            <div class="rp-appearance-list" data-appearance-list></div>
            <div class="rp-action-row settings-actions">
              <button class="rp-button rp-primary settings-secondary settings-primary" type="button" data-activate-appearance>${ICONS.sparkles}<span>${t("characters.useLook")}</span></button>
              <button class="rp-button rp-danger settings-secondary settings-danger" type="button" data-uninstall-package>${ICONS.trash}<span>${t("characters.uninstall")}</span></button>
            </div>
          </section>
        </div>

        <div class="rp-section-panel" data-section-panel="address" hidden>
          <section class="rp-panel rp-card settings-section">
            <div class="rp-card-heading settings-section-copy">
              <div>
                <h3 class="settings-section-heading">${t("characters.address")}</h3>
                <p>${t("characters.addressHint")}</p>
              </div>
            </div>
            <p class="rp-default-address" data-address-default></p>
            <fieldset class="rp-address-modes settings-field">
              <legend>${t("characters.addressSource")}</legend>
              <label class="rp-mode-option">
                <input type="radio" name="rp-address-mode" value="packageDefault" data-address-mode="packageDefault">
                <span class="rp-mode-copy">
                  <strong>${t("characters.packageDefault")}</strong>
                  <small>${t("characters.packageDefaultDesc")}</small>
                </span>
              </label>
              <label class="rp-mode-option">
                <input type="radio" name="rp-address-mode" value="custom" data-address-mode="custom">
                <span class="rp-mode-copy">
                  <strong>${t("characters.custom")}</strong>
                  <small>${t("characters.customDesc")}</small>
                </span>
              </label>
            </fieldset>
            <label class="rp-field-label settings-field">
              <span class="settings-label">${t("characters.customAddress")}</span>
              <input class="rp-input settings-input" type="text" data-custom-address maxlength="256" autocomplete="off" placeholder="${t("characters.customPlaceholder")}">
            </label>
            <div class="rp-card-footer">
              <div class="rp-footer-status">
                <span class="rp-save-hint">${t("characters.saveAddressHint")}</span>
                <p class="rp-inline-status" data-address-status role="status"></p>
              </div>
              <button class="rp-button rp-primary settings-secondary settings-primary" type="button" data-save-address>${t("characters.saveAddress")}</button>
            </div>
          </section>
        </div>

        <div class="rp-section-panel" data-section-panel="packageInfo" hidden>
          <section class="rp-panel rp-card settings-section">
            <div class="rp-card-heading settings-section-copy">
              <div>
                <h3 class="settings-section-heading">${t("characters.metadataTitle")}</h3>
                <p data-package-summary></p>
              </div>
              <button class="rp-button rp-btn-soft rp-btn-sm settings-secondary" type="button" data-open-package-folder>${ICONS.folderOpen}<span>${t("characters.folderDetail")}</span></button>
            </div>
            <dl class="rp-info-list settings-list">
              <div><dt>${t("characters.id")}</dt><dd data-package-id></dd></div>
              <div><dt>${t("characters.version")}</dt><dd data-info-version></dd></div>
              <div><dt>${t("characters.source")}</dt><dd data-info-source></dd></div>
              <div><dt>${t("characters.compat")}</dt><dd data-compatibility></dd></div>
              <div><dt>${t("characters.state")}</dt><dd><span class="rp-availability" data-availability></span></dd></div>
            </dl>
          </section>

          <p class="rp-notice" data-migration-notice hidden></p>

          <section class="rp-panel rp-card settings-section">
            <div class="rp-card-heading settings-section-copy">
              <div>
                <h3 class="settings-section-heading">${t("characters.settings")}</h3>
                <p>${t("characters.settingsHint")}</p>
              </div>
            </div>
            <div class="rp-settings-list" data-package-settings></div>
            <p class="rp-empty-inline settings-empty" data-package-settings-empty hidden>${t("characters.noSettings")}</p>
            <div class="rp-card-footer">
              <p class="rp-inline-status" data-package-settings-status role="status"></p>
              <button class="rp-button rp-primary settings-secondary" type="button" data-save-package-settings>${t("characters.saveSettings")}</button>
            </div>
          </section>
        </div>
      </section>
    </div>`;
}

function record(value) { return value !== null && typeof value === "object" && !Array.isArray(value); }

function safePng(value) {
  return typeof value === "string" && value.length <= MAX_PREVIEW_LENGTH
    && /^data:image\/png;base64,[A-Za-z0-9+/]+={0,2}$/.test(value);
}

function text(node, value) { node.textContent = typeof value === "string" ? value : ""; }

function make(tag, className, content) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (tag === "button") node.classList.add(node.classList.contains("rp-primary") ? "settings-primary" : "settings-secondary");
  if (className.includes("rp-package-card")) node.classList.add("settings-item");
  if (className === "rp-setting") node.classList.add("settings-field");
  if (content !== undefined) text(node, content);
  return node;
}

function unwrap(value) { return record(value) && record(value.snapshot) ? value.snapshot : value; }

function cleanSnapshot(value) {
  const candidate = unwrap(value);
  if (!record(candidate) || !["catalog", "detail"].includes(candidate.route)
      || typeof candidate.isBusy !== "boolean" || !(candidate.diagnostic === null || record(candidate.diagnostic))) return null;
  if (candidate.route === "catalog") {
    if (!record(candidate.catalog) || !Array.isArray(candidate.catalog.packages)
        || typeof candidate.catalog.searchText !== "string" || !(candidate.catalog.selectedArchiveName === null || typeof candidate.catalog.selectedArchiveName === "string")) return null;
  } else if (!(candidate.detail === null || record(candidate.detail))) return null;
  return candidate;
}

function createStaticIcon(markup) {
  const holder = document.createElement("span");
  holder.className = "rp-icon-slot";
  holder.innerHTML = markup;
  return holder;
}

function waitForStylesheet(link, signal) {
  return new Promise(resolve => {
    let settled = false;
    const finish = loaded => {
      if (settled) return;
      settled = true;
      window.clearTimeout(timer);
      link.removeEventListener("load", onLoad);
      link.removeEventListener("error", onError);
      signal?.removeEventListener("abort", onAbort);
      resolve(loaded);
    };
    const onLoad = () => finish(true);
    const onError = () => finish(false);
    const onAbort = () => finish(false);
    const timer = window.setTimeout(() => finish(Boolean(link.sheet)), 3000);
    link.addEventListener("load", onLoad, { once: true });
    link.addEventListener("error", onError, { once: true });
    signal?.addEventListener("abort", onAbort, { once: true });
    if (signal?.aborted) finish(false);
    else document.head.append(link);
    if (link.sheet) finish(true);
  });
}

export async function mount(container, context) {
  const signal = context?.signal;
  const canPersonalization = typeof context?.canNavigate === "function" ? context.canNavigate("Personalization") !== false : true;
  const stylesheet = document.createElement("link");
  stylesheet.rel = "stylesheet";
  stylesheet.href = new URL("./role-packages.css", import.meta.url).href;
  stylesheet.dataset.settingsOwner = "role-packages";
  container.innerHTML = buildMarkup(canPersonalization);

  let disposed = false;
  let snapshot = null;
  let busyCount = 0;
  let localError = "";
  let readFailure = false;
  let searchTimer = 0;
  let addressTimer = 0;
  const settingTimers = new Map();
  const draftSettings = new Map();
  const settingInFlight = new Map();
  let addressDraft = null;
  let addressInFlight = null;
  let searchDraft = "";
  let searchDirty = false;
  let searchInFlight = null;
  let routeTransition = false;
  let requestTail = Promise.resolve();

  const root = container.querySelector("[data-role-packages-page]");
  const search = container.querySelector("[data-catalog-search]");
  const clearSearchBtn = container.querySelector("[data-clear-search]");
  const busy = container.querySelector("[data-busy]");
  const detailBusy = container.querySelector("[data-detail-busy]");
  const errorBanner = container.querySelector("[data-error-banner]");
  const error = container.querySelector("[data-error]");
  const retry = container.querySelector("[data-retry]");
  const status = container.querySelector("[data-status]");
  const diagnostic = container.querySelector("[data-diagnostic]");
  const catalog = container.querySelector('[data-route="catalog"]');
  const detailRoute = container.querySelector('[data-route="detail"]');
  const packageList = container.querySelector("[data-package-list]");

  function currentDetail() { return snapshot?.route === "detail" ? snapshot.detail : null; }

  function setBusy() {
    const isBusy = busyCount > 0;
    busy.hidden = !isBusy;
    detailBusy.hidden = !isBusy;
    root.dataset.state = isBusy ? "busy" : readFailure ? "read-error" : snapshot ? "ready" : "loading";
    root.setAttribute("aria-busy", String(isBusy || !snapshot));
    for (const button of container.querySelectorAll("button")) {
      button.disabled = isBusy || (readFailure && !button.matches("[data-retry]")
        || !button.matches("[data-retry]") && button.dataset.businessDisabled === "true");
    }
    search.disabled = readFailure || routeTransition;
    clearSearchBtn.hidden = search.value.length === 0 || readFailure || routeTransition;
    const detail = currentDetail();
    const canEditDetail = Boolean(detail?.isAvailable) && !readFailure;
    const addressMode = addressDraft?.mode || detail?.address?.mode;
    for (const radio of container.querySelectorAll("[data-address-mode]")) radio.disabled = !canEditDetail;
    for (const input of container.querySelectorAll("[data-custom-address]")) input.disabled = !canEditDetail || addressMode !== "custom";
    for (const input of container.querySelectorAll("[data-setting-text], [data-setting-toggle], [data-setting-choice]")) input.disabled = !canEditDetail;
    for (const input of container.querySelectorAll("[data-appearance-select]")) input.disabled = !canEditDetail;
    retry.disabled = isBusy;
  }

  function businessDisabled(button, value) {
    button.dataset.businessDisabled = value ? "true" : "false";
    button.disabled = busyCount > 0 || readFailure || value;
  }

  function showError(message, isReadFailure = false) {
    localError = message || t("characters.failed");
    readFailure = Boolean(isReadFailure);
    text(error, localError);
    error.hidden = false;
    retry.hidden = false;
    errorBanner.hidden = false;
    setBusy();
  }

  function clearError() {
    localError = "";
    readFailure = false;
    text(error, "");
    error.hidden = true;
    retry.hidden = true;
    errorBanner.hidden = true;
  }

  function updateImage(image, fallback, value, alt) {
    if (safePng(value)) {
      image.src = value;
      image.alt = alt || t("characters.preview");
      image.hidden = false;
      if (fallback) fallback.hidden = true;
    } else {
      image.removeAttribute("src");
      image.hidden = true;
      if (fallback) fallback.hidden = false;
    }
  }

  function renderCatalog(value) {
    const state = value.catalog;
    if (!searchDirty && document.activeElement !== search) searchDraft = state.searchText;
    if (search.value !== searchDraft) search.value = searchDraft;
    clearSearchBtn.hidden = search.value.length === 0;

    const selectedFileEl = container.querySelector("[data-selected-file-name]");
    const hasFile = Boolean(state.selectedArchiveName);
    text(selectedFileEl, state.selectedArchiveName || t("characters.noFile"));
    selectedFileEl.dataset.hasFile = hasFile ? "true" : "false";
    businessDisabled(container.querySelector("[data-install-package]"), !hasFile);

    const scanPill = container.querySelector("[data-scan-status]");
    text(scanPill, state.scanStatus || "");
    scanPill.hidden = !state.scanStatus;

    packageList.replaceChildren();
    for (const item of state.packages) {
      if (!record(item) || typeof item.packageId !== "string") continue;
      const card = make("article", item.isActive ? "rp-package-card is-active" : "rp-package-card");
      card.dataset.packageCard = "";
      card.dataset.packageId = item.packageId;

      const previewWrap = make("div", "rp-package-art");
      previewWrap.dataset.packagePreview = "";
      const image = make("img", "rp-package-image");
      image.alt = "";
      const fallback = make("div", "rp-package-fallback");
      const iconWrap = document.createElement("span");
      iconWrap.className = "rp-fallback-glyph";
      iconWrap.innerHTML = ICONS.userRound;
      const fallbackText = make("span", "", t("characters.preview"));
      fallback.append(iconWrap, fallbackText);
      image.addEventListener("error", () => {
        image.hidden = true;
        fallback.hidden = false;
      }, { once: true });
      updateImage(image, fallback, item.previewDataUrl, "");
      previewWrap.append(image, fallback);

      const content = make("div", "rp-package-copy");
      const titleRow = make("div", "rp-card-title-row");
      const heading = make("h3", "rp-package-name", item.displayName || t("characters.unnamed"));
      const stateTag = make(
        "span",
        item.isActive ? "rp-pill rp-pill--sm rp-pill--ok" : "rp-pill rp-pill--sm",
        item.isActive ? t("characters.active") : item.isEmbedded ? t("characters.embedded") : t("characters.installed"));
      titleRow.append(heading, stateTag);
      if (item.sourceBadge) {
        titleRow.append(make("span", "rp-badge", item.sourceBadge));
      }

      const meta = make(
        "p",
        "rp-package-meta",
        t("characters.meta", {
          version: item.packageVersion || t("characters.unknownVersion"),
          count: Number.isFinite(item.appearanceCount) ? item.appearanceCount : 0,
        }));
      const pkgIdNote = make("p", "rp-package-id-line", item.packageId);
      content.append(titleRow, meta, pkgIdNote);

      const openWrap = make("div", "rp-card-actions");
      const open = make("button", item.isActive ? "rp-button rp-btn-soft" : "rp-button rp-primary", "");
      open.type = "button";
      open.dataset.openPackage = "";
      open.append(make("span", "", t("characters.details")), createStaticIcon(ICONS.arrowRight));
      openWrap.append(open);

      card.append(previewWrap, content, openWrap);
      packageList.append(card);
    }

    container.querySelector("[data-catalog-empty]").hidden = state.packages.length > 0;
    catalog.hidden = value.route !== "catalog";
    detailRoute.hidden = value.route !== "detail";
  }

  function renderAppearances(detail) {
    const list = container.querySelector("[data-appearance-list]");
    list.replaceChildren();
    for (const appearance of detail.appearances || []) {
      if (!record(appearance)) continue;
      const selected = detail.selectedAppearance;
      const checked = record(selected) && selected.appearanceId === appearance.appearanceId && selected.packageVersion === appearance.packageVersion;
      const label = make("label", checked ? "rp-appearance-choice is-selected" : "rp-appearance-choice");
      const radio = document.createElement("input");
      radio.type = "radio";
      radio.name = "rp-appearance";
      radio.dataset.appearanceSelect = "";
      radio.value = appearance.appearanceId || "";
      radio.dataset.appearanceId = appearance.appearanceId || "";
      radio.dataset.packageVersion = appearance.packageVersion || "";
      radio.checked = checked;
      const copy = make("span", "rp-appearance-copy");
      copy.append(make("strong", "", appearance.display || appearance.appearanceId || t("characters.look")));
      if (appearance.isCurrent) copy.append(make("small", "rp-current-tag", t("characters.selected")));
      label.append(radio, copy);
      list.append(label);
    }
  }

  function renderSettings(detail) {
    const list = container.querySelector("[data-package-settings]");
    if (list.contains(document.activeElement)) return;
    list.replaceChildren();
    for (const setting of detail.settings || []) {
      if (!record(setting) || typeof setting.key !== "string") continue;
      const settingValue = draftSettings.has(setting.key) ? draftSettings.get(setting.key) : setting.value;
      const group = make("label", setting.type === "toggle" ? "rp-setting rp-setting--toggle" : "rp-setting");
      group.dataset.packageSettingKey = setting.key;
      group.append(make("span", "rp-setting-label settings-label", setting.label || setting.key));

      let control;
      if (setting.type === "toggle") {
        control = document.createElement("input");
        control.type = "checkbox";
        control.setAttribute("role", "switch");
        control.className = "rp-switch";
        group.classList.add("settings-row");
        control.dataset.settingToggle = "";
        control.checked = settingValue === "true";
      } else if (setting.type === "choice") {
        control = document.createElement("select");
        control.dataset.settingChoice = "";
        for (const option of Array.isArray(setting.options) ? setting.options : []) {
          const item = document.createElement("option");
          item.value = typeof option === "string" ? option : "";
          text(item, typeof option === "string" ? option : "");
          control.append(item);
        }
        control.value = typeof settingValue === "string" ? settingValue : "";
      } else if (setting.type === "text") {
        control = document.createElement("input");
        control.type = "text";
        control.maxLength = 256;
        control.autocomplete = "off";
        control.dataset.settingText = "";
        control.value = typeof settingValue === "string" ? settingValue : "";
      } else continue;

      control.dataset.settingKey = setting.key;
      if (control.type !== "checkbox") control.classList.add("settings-input", "rp-input");
      group.append(control);
      list.append(group);
    }
  }

  function renderDetail(value) {
    const detail = value.detail;
    catalog.hidden = value.route !== "catalog";
    detailRoute.hidden = value.route !== "detail";
    const previewImg = container.querySelector("[data-detail-preview]");
    const previewFallback = container.querySelector("[data-detail-fallback]");

    if (!detail) {
      text(container.querySelector("[data-detail-name]"), t("characters.unavailable"));
      text(container.querySelector("[data-detail-version]"), "");
      text(container.querySelector("[data-detail-source]"), "");
      text(container.querySelector("[data-detail-summary]"), "");
      const activeBadge = container.querySelector("[data-detail-active-pill]");
      text(activeBadge, t("characters.unavailable"));
      activeBadge.dataset.tone = "danger";
      updateImage(previewImg, previewFallback, null, "");
      container.querySelector("[data-detail-unavailable]").hidden = false;
      for (const tab of container.querySelectorAll("[data-section]")) businessDisabled(tab, true);
      for (const pane of container.querySelectorAll("[data-section-panel]")) pane.hidden = true;
      for (const selector of ["[data-activate-appearance]", "[data-uninstall-package]", "[data-open-detail-folder]", "[data-open-package-folder]", "[data-save-address]", "[data-save-package-settings]"])
        businessDisabled(container.querySelector(selector), true);
      return;
    }

    container.querySelector("[data-detail-unavailable]").hidden = true;
    for (const tab of container.querySelectorAll("[data-section]")) businessDisabled(tab, false);

    text(container.querySelector("[data-detail-name]"), detail.displayName || t("characters.unnamed"));
    text(container.querySelector("[data-detail-version]"), detail.packageVersion ? t("characters.versionValue", { version: detail.packageVersion }) : "");
    const sourceBadge = container.querySelector("[data-detail-source]");
    text(sourceBadge, detail.sourceBadge || "");
    sourceBadge.hidden = !detail.sourceBadge;
    text(container.querySelector("[data-detail-summary]"), detail.packageSummary || "");

    const activePill = container.querySelector("[data-detail-active-pill]");
    text(activePill, detail.isActive ? t("characters.activeBadge") : t("characters.inactiveBadge"));
    activePill.dataset.tone = detail.isActive ? "ok" : "neutral";

    updateImage(previewImg, previewFallback, detail.previewDataUrl, t("characters.previewName", { name: detail.displayName || t("characters.character") }));

    text(container.querySelector("[data-active-status]"), detail.isActive ? t("characters.activePackage") : t("characters.inactivePackage"));
    renderAppearances(detail);

    const selected = record(detail.selectedAppearance) ? detail.selectedAppearance : null;
    businessDisabled(container.querySelector("[data-activate-appearance]"), !selected || !detail.isAvailable);
    const uninstallBtn = container.querySelector("[data-uninstall-package]");
    const cannotUninstall = Boolean(detail.isEmbedded) || !selected || !detail.isAvailable;
    businessDisabled(uninstallBtn, cannotUninstall);
    uninstallBtn.title = detail.isEmbedded ? t("characters.uninstallEmbeddedHint") : "";

    businessDisabled(container.querySelector("[data-open-detail-folder]"), !detail.isAvailable);
    businessDisabled(container.querySelector("[data-open-package-folder]"), !detail.isAvailable);

    text(container.querySelector("[data-package-summary]"), detail.packageSummary || "");
    text(container.querySelector("[data-compatibility]"), detail.compatibilityText || t("characters.unspecified"));
    text(container.querySelector("[data-section-panel=packageInfo] [data-package-id]"), detail.packageId || "");
    text(container.querySelector("[data-info-version]"), detail.packageVersion || "");
    text(container.querySelector("[data-info-source]"), detail.sourceBadge || t("characters.unspecified"));

    const availability = container.querySelector("[data-availability]");
    text(availability, detail.isAvailable ? t("characters.available") : detail.availabilityStatus || t("characters.unavailableNow"));
    availability.dataset.state = detail.isAvailable ? "available" : "unavailable";

    for (const tab of container.querySelectorAll("[data-section]")) {
      const active = tab.dataset.section === detail.section;
      tab.setAttribute("aria-current", active ? "page" : "false");
      tab.classList.toggle("is-selected", active);
    }
    for (const pane of container.querySelectorAll("[data-section-panel]")) pane.hidden = pane.dataset.sectionPanel !== detail.section;

    text(
      container.querySelector("[data-address-default]"),
      detail.address?.defaultText || t("characters.defaultAddress", { name: t("characters.unspecified") }));
    const mode = addressDraft?.mode || (detail.address?.mode === "custom" ? "custom" : "packageDefault");
    for (const radio of container.querySelectorAll("[data-address-mode]")) {
      const checked = radio.dataset.addressMode === mode;
      radio.checked = checked;
      radio.closest(".rp-mode-option")?.classList.toggle("is-selected", checked);
    }
    const addressInput = container.querySelector("[data-custom-address]");
    if (document.activeElement !== addressInput && !addressDraft) addressInput.value = detail.address?.customText || "";
    addressInput.disabled = mode !== "custom" || readFailure || !detail.isAvailable;
    text(container.querySelector("[data-address-status]"), detail.addressStatus || "");

    renderSettings(detail);
    const hasSettings = Array.isArray(detail.settings) && detail.settings.length > 0;
    container.querySelector("[data-package-settings-empty]").hidden = hasSettings;
    businessDisabled(container.querySelector("[data-save-package-settings]"), !hasSettings || !detail.isAvailable);
    businessDisabled(container.querySelector("[data-save-address]"), !detail.isAvailable);
    text(container.querySelector("[data-package-settings-status]"), detail.packageSettingsStatus || "");

    const migration = container.querySelector("[data-migration-notice]");
    text(migration, detail.migrationNotice || "");
    migration.hidden = !detail.migrationNotice;
  }

  let renderedRoute = null;

  function render(value = snapshot) {
    if (!value || disposed) return;
    text(status, "");
    status.hidden = true;
    if (record(value.diagnostic)) {
      diagnostic.hidden = false;
      text(container.querySelector("[data-diagnostic-heading]"), value.diagnostic.heading || t("characters.notice"));
      text(container.querySelector("[data-diagnostic-text]"), value.diagnostic.text || "");
    } else diagnostic.hidden = true;

    if (value.route === "catalog") renderCatalog(value);
    else renderDetail(value);

    if (renderedRoute !== value.route) {
      renderedRoute = value.route;
      context.onRouteChanged?.({ canGoBack: value.route === "detail" });
    }
    if (!localError) {
      retry.hidden = true;
      errorBanner.hidden = true;
    }
    setBusy();
  }

  function accept(value) {
    const next = cleanSnapshot(value);
    if (!next) throw new Error("SETTINGS_INVALID_SNAPSHOT");
    snapshot = next;
    render(next);
  }

  async function enqueue(type, payload) {
    if (disposed || signal?.aborted) throw new Error("SETTINGS_CANCELLED");
    busyCount++;
    setBusy();
    const run = async () => {
      if (disposed || signal?.aborted) throw new Error("SETTINGS_CANCELLED");
      const response = await context.request(type, { pageId: PAGE_ID, ...payload });
      if (disposed || signal?.aborted) throw new Error("SETTINGS_CANCELLED");
      const next = cleanSnapshot(response);
      if (!next) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      if (type === "rolePackages.search" && searchDraft === payload.query) searchDirty = false;
      if (type === "rolePackages.editAddress" && addressDraft
          && addressDraft.mode === payload.mode && addressDraft.value === payload.value) addressDraft = null;
      if (type === "rolePackages.setSetting" && draftSettings.get(payload.key) === payload.value)
        draftSettings.delete(payload.key);
      snapshot = next;
      clearError();
      render(next);
      return next;
    };
    const operation = requestTail.then(run, run);
    requestTail = operation.catch(() => {});
    try { return await operation; }
    catch (caught) {
      if (!disposed && !signal?.aborted) showError(t("characters.actionFailed"));
      throw caught;
    } finally {
      busyCount = Math.max(0, busyCount - 1);
      if (!disposed) { setBusy(); render(snapshot); }
    }
  }

  function safeAction(work) {
    void Promise.resolve().then(work).catch(() => {});
  }

  async function flushDrafts() {
    while (!disposed && !signal?.aborted) {
      if (searchTimer) { clearTimeout(searchTimer); searchTimer = 0; }
      if (addressTimer) { clearTimeout(addressTimer); addressTimer = 0; }
      for (const [key, timer] of settingTimers) { clearTimeout(timer); settingTimers.delete(key); }
      const detail = currentDetail();
      const tasks = [];
      if (snapshot?.route === "catalog" && searchDirty && searchDraft !== snapshot.catalog.searchText
          && searchInFlight !== searchDraft) {
        const query = searchDraft;
        searchInFlight = query;
        tasks.push(enqueue("rolePackages.search", { query }).finally(() => {
          if (searchInFlight === query) searchInFlight = null;
        }));
      }
      if (addressDraft && detail && addressInFlight !== addressDraft) tasks.push(queueAddressDraft(detail.packageId, addressDraft));
      if (detail) {
        for (const [key, value] of draftSettings) {
          if (settingInFlight.get(key) !== value) tasks.push(queueSettingDraft(detail.packageId, key, value));
        }
      } else draftSettings.clear();
      if (tasks.length === 0) {
        const pending = searchInFlight !== null || addressInFlight !== null || settingInFlight.size > 0;
        if (!pending) break;
        await requestTail;
        continue;
      }
      await Promise.all(tasks);
    }
    await requestTail;
  }

  async function perform(type, payload = {}) {
    try { return await enqueue(type, payload); }
    catch (caught) {
      if (disposed || signal?.aborted) throw caught;
      let refreshed = false;
      try {
        await enqueue("rolePackages.get");
        refreshed = true;
      } catch { /* Keep the last authoritative snapshot and expose retry. */ }
      showError(refreshed
        ? t("characters.refreshed")
        : t("characters.refreshFailed"), !refreshed);
      throw caught;
    }
  }

  async function action(type, payload = {}) {
    try { await flushDrafts(); }
    catch (caught) {
      if (!disposed && !signal?.aborted) {
        let refreshed = false;
        try { await enqueue("rolePackages.get"); refreshed = true; } catch { /* Retry remains available. */ }
        showError(refreshed ? t("characters.pendingRefreshed") : t("characters.pendingFailed"), !refreshed);
      }
      throw caught;
    }
    const isRouteTransition = type === "rolePackages.open" || type === "rolePackages.back";
    if (isRouteTransition) {
      if (searchTimer) { clearTimeout(searchTimer); searchTimer = 0; }
      routeTransition = true;
      setBusy();
    }
    try { return await perform(type, payload); }
    finally {
      if (isRouteTransition) {
        routeTransition = false;
        setBusy();
      }
    }
  }

  async function queueAddressDraft(packageId, draft) {
    addressInFlight = draft;
    try { return await perform("rolePackages.editAddress", { packageId, ...draft }); }
    finally { if (addressInFlight === draft) addressInFlight = null; }
  }

  async function queueSettingDraft(packageId, key, value) {
    settingInFlight.set(key, value);
    try { return await perform("rolePackages.setSetting", { packageId, key, value }); }
    finally { if (settingInFlight.get(key) === value) settingInFlight.delete(key); }
  }

  async function queueSearchDraft(query) {
    searchInFlight = query;
    try { return await perform("rolePackages.search", { query }); }
    finally { if (searchInFlight === query) searchInFlight = null; }
  }

  function scheduleSearch() {
    if (routeTransition || readFailure) return;
    searchDraft = search.value;
    searchDirty = true;
    clearSearchBtn.hidden = search.value.length === 0;
    if (searchTimer) clearTimeout(searchTimer);
    searchTimer = window.setTimeout(() => {
      searchTimer = 0;
      if (!routeTransition && !readFailure) safeAction(() => queueSearchDraft(searchDraft));
    }, 120);
  }

  function scheduleAddress(value) {
    addressDraft = value;
    if (addressTimer) clearTimeout(addressTimer);
    addressTimer = window.setTimeout(() => {
      addressTimer = 0;
      const draft = addressDraft;
      if (currentDetail()) safeAction(() => queueAddressDraft(currentDetail().packageId, draft));
    }, 180);
  }

  function scheduleSetting(key, value) {
    draftSettings.set(key, value);
    if (settingTimers.has(key)) clearTimeout(settingTimers.get(key));
    settingTimers.set(key, window.setTimeout(() => {
      settingTimers.delete(key);
      const latest = draftSettings.get(key);
      if (currentDetail()) safeAction(() => queueSettingDraft(currentDetail().packageId, key, latest));
    }, 180));
  }

  function selectedAppearancePayload(detail = currentDetail()) {
    if (!detail || !record(detail.selectedAppearance)) return null;
    return { packageId: detail.packageId, appearanceId: detail.selectedAppearance.appearanceId, packageVersion: detail.selectedAppearance.packageVersion };
  }

  container.addEventListener("input", event => {
    if (event.target === search) { if (!readFailure && !routeTransition) scheduleSearch(); }
    else if (event.target.matches?.("[data-custom-address]")) {
      if (!readFailure && currentDetail()?.isAvailable) scheduleAddress({ mode: "custom", value: event.target.value });
    } else if (event.target.matches?.("[data-setting-text]")) {
      if (!readFailure && currentDetail()?.isAvailable) scheduleSetting(event.target.dataset.settingKey, event.target.value);
    }
  });

  container.addEventListener("change", event => {
    if (readFailure || !currentDetail()?.isAvailable) return;
    const target = event.target;
    if (target.matches?.("[data-address-mode]")) {
      const mode = target.dataset.addressMode;
      const input = container.querySelector("[data-custom-address]");
      for (const option of container.querySelectorAll(".rp-mode-option")) {
        const optInput = option.querySelector("input");
        option.classList.toggle("is-selected", Boolean(optInput?.checked));
      }
      input.disabled = mode !== "custom" || busyCount > 0;
      if (mode === "custom") input.focus({ preventScroll: true });
      scheduleAddress({ mode, value: mode === "custom" ? input.value : "" });
    } else if (target.matches?.("[data-setting-toggle]")) {
      scheduleSetting(target.dataset.settingKey, target.checked ? "true" : "false");
    } else if (target.matches?.("[data-setting-choice]")) {
      scheduleSetting(target.dataset.settingKey, target.value);
    } else if (target.matches?.("[data-appearance-select]")) {
      const detail = currentDetail();
      if (detail) safeAction(() => action("rolePackages.selectAppearance", {
        packageId: detail.packageId, appearanceId: target.dataset.appearanceId, packageVersion: target.dataset.packageVersion,
      }));
    }
  });

  container.addEventListener("click", event => {
    const target = event.target.closest?.("button");
    if (!target || target.disabled || busyCount > 0) return;
    if (target.matches("[data-open-package]")) {
      const card = target.closest("[data-package-card]");
      if (card) safeAction(() => action("rolePackages.open", { packageId: card.dataset.packageId }));
    } else if (target.matches("[data-clear-search]")) {
      search.value = "";
      scheduleSearch();
      search.focus({ preventScroll: true });
    } else if (target.matches("[data-select-file]")) safeAction(() => action("rolePackages.chooseFile"));
    else if (target.matches("[data-install-package]")) safeAction(() => action("rolePackages.install"));
    else if (target.matches("[data-rescan]")) safeAction(() => action("rolePackages.scan"));
    else if (target.matches("[data-back-to-catalog]")) safeAction(() => action("rolePackages.back"));
    else if (target.matches("[data-back-to-personalization]")) safeAction(async () => { await flushDrafts(); await context.navigate("Personalization"); });
    else if (target.matches("[data-section]")) safeAction(() => action("rolePackages.section", { section: target.dataset.section }));
    else if (target.matches("[data-activate-appearance]")) {
      const selected = selectedAppearancePayload();
      if (selected) safeAction(() => action("rolePackages.activate", selected));
    } else if (target.matches("[data-open-detail-folder]")) {
      const detail = currentDetail();
      if (detail) safeAction(() => action("rolePackages.openFolder", { packageId: detail.packageId }));
    } else if (target.matches("[data-open-package-folder]")) {
      const detail = currentDetail();
      if (detail) safeAction(() => action("rolePackages.openFolder", { packageId: detail.packageId }));
    } else if (target.matches("[data-uninstall-package]")) {
      const selected = selectedAppearancePayload();
      if (selected && window.confirm(t("characters.uninstallPrompt", { name: currentDetail()?.displayName || t("characters.thisPackage"), version: selected.packageVersion })))
        safeAction(() => action("rolePackages.uninstall", selected));
    } else if (target.matches("[data-save-address]")) {
      const detail = currentDetail();
      if (detail) safeAction(() => action("rolePackages.saveAddress", { packageId: detail.packageId }));
    } else if (target.matches("[data-save-package-settings]")) {
      const detail = currentDetail();
      if (detail) safeAction(() => action("rolePackages.saveSettings", { packageId: detail.packageId }));
    } else if (target.matches("[data-retry]")) safeAction(async () => {
      clearError();
      try {
        const value = await enqueue("rolePackages.get");
        accept(value);
      } catch (caught) {
        showError(t("characters.stateFailed"), true);
        throw caught;
      }
    });
  });

  const disposeTheme = typeof context?.onThemeChanged === "function" ? context.onThemeChanged(() => {
    if (disposed) return;
    root.dataset.themeRevision = String((Number(root.dataset.themeRevision) || 0) + 1);
  }) : null;

  const dispose = () => {
    if (disposed) return;
    disposed = true;
    if (searchTimer) clearTimeout(searchTimer);
    if (addressTimer) clearTimeout(addressTimer);
    for (const timer of settingTimers.values()) clearTimeout(timer);
    settingTimers.clear();
    if (typeof disposeTheme === "function") disposeTheme();
    else if (disposeTheme && typeof disposeTheme.dispose === "function") disposeTheme.dispose();
    signal?.removeEventListener("abort", dispose);
    stylesheet.remove();
  };

  dispose.goBack = async () => {
    if (disposed || signal?.aborted || snapshot?.route !== "detail") return false;
    await action("rolePackages.back");
    return true;
  };

  dispose.openItem = async packageId => {
    if (disposed || signal?.aborted) return;
    if (typeof packageId === "string" && currentDetail()?.packageId === packageId) return;
    if (packageId === null && snapshot?.route === "catalog") return;
    if (typeof packageId === "string") await action("rolePackages.open", { packageId });
    else if (packageId === null) await action("rolePackages.back");
  };

  signal?.addEventListener("abort", dispose, { once: true });
  if (signal?.aborted) dispose();

  const styleLoaded = await waitForStylesheet(stylesheet, signal);
  if (disposed) return dispose;
  if (!styleLoaded) showError(t("characters.styleFailed"));

  try {
    accept(await enqueue("rolePackages.get"));
    if (typeof context.itemId === "string") await dispose.openItem(context.itemId);
  } catch {
    if (!disposed) showError(t("characters.catalogFailed"), true);
  }
  return dispose;
}
