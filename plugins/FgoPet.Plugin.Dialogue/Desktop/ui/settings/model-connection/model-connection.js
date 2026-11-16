const english = {
  "model.feedback.modelsRefreshed": "Refreshed {count} models.",
  "model.feedback.testSucceeded": "Connection succeeded (not saved) · {details}",
  "model.feedback.saved": "Saved · {details}",
  "model.feedback.notTested": "Connection not tested.",
  "model.feedback.testDraftChanged": "Test completed, but the draft changed. The result was not applied.",
  "model.feedback.refreshDraftChanged": "Refresh completed, but the draft changed. The result was not applied.",
  "model.feedback.keyCleared": "API key cleared.",
  "model.feedback.outputLimit": "Maximum output exceeds the model limit or leaves no room for input.",
  "model.feedback.invalidTest": "Connection test failed. Check the settings.",
  "model.feedback.invalidRefresh": "Model refresh failed. Check the settings.",
  "model.feedback.refreshTimeout": "Model refresh timed out. Try again.",
  "model.feedback.testTimeout": "Connection test timed out. Try again.",
  "model.feedback.refreshCredentials": "Model refresh failed. The saved credential could not be read.",
  "model.feedback.testCredentials": "Connection test failed. The saved credential could not be read.",
  "model.feedback.refreshUnavailable": "Model refresh failed. The service could not be reached.",
  "model.feedback.testUnavailable": "Connection test failed. The service could not be reached.",
  "model.heading": "连接详情",
  "model.provider": "服务商",
  "model.model": "对话模型",
  "model.chooseModel": "选择可用模型",
  "model.models": "可用模型",
  "model.endpoint": "API 地址",
  "model.key": "API 密钥",
  "model.clearKey": "清除密钥",
  "model.context": "Context & output",
  "model.contextLead": "Set limits for model context and output.",
  "model.contextLabel": "Context window (tokens, optional)",
  "model.contextAria": "Context window override",
  "model.output": "Maximum output (tokens)",
  "model.outputAria": "Maximum output",
  "model.reasoning": "Show model reasoning",
  "model.reasoningHint": "Show reasoning while a reply is generated. When off, show only generation status.",
  "model.test": "Test connection",
  "model.save": "Save",
  "model.retry": "Retry",
  "model.retryChange": "Retry change",
  "model.reload": "Reload",
  "model.numericHint": "Use positive whole numbers, or leave blank to use model metadata. The service validates these limits.",
  "model.instant": "Saved immediately; does not wait for Save.",
  "model.noModels": "No models available. Check your endpoint and API key, then reopen the list or test the connection.",
  "model.loadingModels": "Loading available models…",
  "model.loadFailed": "Model settings could not be loaded. Try again.",
  "model.notCompleted": "The action did not complete. Current settings were reloaded; you can retry.",
  "model.styleFailed": "The page style could not be loaded. Reopen the page.",
  "model.advanced": "高级设置",
  "model.keySaved": "密钥已保存在 Windows 凭据管理器。",
  "model.keyNotSaved": "尚未保存密钥。",
  "model.keyOptional": "本机服务可留空，需要时可填写密钥。",
  "model.addProfile": "新增服务商",
  "model.deleteProfile": "删除配置",
  "model.profileName": "配置名称",
  "model.savedModels": "此配置的模型",
  "model.addCurrentModel": "加入列表",
  "model.removeModel": "移除",
  "model.activeBadge": "使用中",
  "model.feedback.profileDeleted": "Profile deleted.",
  "model.feedback.presetApplied": "Preset template applied.",
  "model.tabOfficial": "官方",
  "model.tabAggregator": "聚合服务",
  "model.tabLocal": "本地",
  "model.tabCustom": "自定义",
  "model.customHeaders": "Custom request headers",
  "model.customHeadersLead": "Send extra HTTP headers with each request (e.g. OpenRouter attribution or Cloudflare Access tokens).",
  "model.headerName": "Header name",
  "model.headerValue": "Header value",
  "model.addHeader": "Add header",
  "model.noHeaders": "No custom headers configured.",
  "model.headersHint": "Up to 16 headers. CRLF and reserved headers (Authorization, Content-Type, Content-Length, Host) are disallowed.",
  "model.close": "关闭"
};
const t = (key, values = {}) => (english[key] || key).replace(/\{(\w+)\}/g, (match, name) => values[name] === undefined ? match : String(values[name]));

// Translate only known owner UI feedback. Service names and unrecognized content
// remain literal text; the owner snapshot and command behavior are unchanged.
const ownerFeedbackKeys = new Map([
  ["未测试连接。", "model.feedback.notTested"],
  ["测试完成，但草稿已更改；结果未应用。", "model.feedback.testDraftChanged"],
  ["刷新完成，但草稿已更改；结果未应用。", "model.feedback.refreshDraftChanged"],
  ["API Key 已清除。", "model.feedback.keyCleared"],
  ["最大输出超出模型限制，或没有为输入留下空间。", "model.feedback.outputLimit"],
  ["测试连接失败：设置无效。", "model.feedback.invalidTest"],
  ["刷新模型失败：设置无效。", "model.feedback.invalidRefresh"],
  ["刷新模型失败：请求超时，请重试。", "model.feedback.refreshTimeout"],
  ["测试连接失败：请求超时，请重试。", "model.feedback.testTimeout"],
  ["刷新模型失败：无法读取已保存的凭据。", "model.feedback.refreshCredentials"],
  ["测试连接失败：无法读取已保存的凭据。", "model.feedback.testCredentials"],
  ["刷新模型失败：无法连接模型服务。", "model.feedback.refreshUnavailable"],
  ["测试连接失败：无法连接模型服务。", "model.feedback.testUnavailable"],
  ["已删除配置。", "model.feedback.profileDeleted"],
  ["已应用预设。", "model.feedback.presetApplied"],
]);
function ownerFeedback(text) {
  const key = ownerFeedbackKeys.get(text);
  if (key) return t(key);
  const count = /^已刷新 ([0-9]+) 个模型。$/.exec(text);
  if (count) return t("model.feedback.modelsRefreshed", { count: count[1] });
  for (const [source, target] of [["连接成功（尚未保存） · ", "model.feedback.testSucceeded"], ["已保存 · ", "model.feedback.saved"]]) {
    if (text.startsWith(source)) return t(target, { details: text.slice(source.length) });
  }
  return text;
}

// Model Connection settings page (Web module).
// Shared settings content over the existing ModelConnection owner.
// 命令契约（pageId 由 root 自动注入）：
//   modelConnection.get / setDraft / setShowReasoning / test / refreshModels / save / clearKey
//   modelConnection.selectProfile / createProfile / deleteProfile / upsertModel / toggleModel / removeModel / selectModel
// 密钥只写不读：API Key 输入框为 type=password，提交前保留用户输入，但任何快照都不含密钥值。
const MARKUP = `
  <div class="mc-page settings-page-body" data-state="loading">
    <section class="mc-profiles" data-profiles-section hidden aria-label="模型服务商">
      <div class="mc-profile-toolbar">
        <button type="button" class="settings-primary" data-create-profile><span aria-hidden="true">+</span>${t("model.addProfile")}</button>
      </div>
      <table class="mc-profile-table">
        <thead><tr><th scope="col">名称</th><th scope="col">服务商</th><th scope="col">模型</th><th scope="col"><span class="settings-visually-hidden">操作</span></th></tr></thead>
        <tbody data-profile-list></tbody>
      </table>
      <p class="mc-empty-profiles settings-help" data-empty-profiles hidden>暂无服务商。</p>
    </section>
    <dialog class="mc-provider-dialog" data-provider-dialog aria-labelledby="mc-editor-title">
      <header class="mc-dialog-head">
        <h2 id="mc-editor-title" data-editor-title tabindex="-1">编辑服务商</h2>
        <button type="button" class="mc-icon-button mc-close-editor" data-close-editor aria-label="${t("model.close")}">×</button>
      </header>
      <div class="mc-dialog-body" data-dialog-body>
        <div class="settings-field" data-preset-field>
          <label class="settings-label" for="mc-preset">服务商</label>
          <select id="mc-preset" class="settings-input" data-margin-select="true" data-preset-select></select>
        </div>
        <div class="settings-field" data-dialog-provider hidden>
          <label class="settings-label" for="mc-dialog-provider">连接类型</label>
          <select id="mc-dialog-provider" class="settings-input" data-margin-select="true" data-field="providerId"></select>
        </div>
      </div>
    </dialog>
    <div class="mc-editor" data-profile-editor>
    <section class="mc-card settings-section" aria-labelledby="mc-connection-heading">
      <h2 id="mc-connection-heading" class="settings-visually-hidden">${t("model.heading")}</h2>

      <div class="mc-field settings-field" data-profile-name-wrap hidden>
        <label class="mc-label settings-label" for="mc-profile-name">${t("model.profileName")}</label>
        <input id="mc-profile-name" class="mc-input settings-input" type="text" autocomplete="off"
               data-field="displayName" aria-label="${t("model.profileName")}">
      </div>

      <div class="mc-model-header" data-model-header hidden>
        <h3>模型</h3>
        <button type="button" class="settings-secondary" data-fetch-models>↻ 获取模型</button>
      </div>
      <div class="mc-fields">
        <div class="mc-field settings-field" data-field-wrap="providerId">
          <label class="mc-label settings-label" for="mc-provider">${t("model.provider")}</label>
          <select id="mc-provider" class="mc-input settings-input" data-field="providerId" aria-label="${t("model.provider")}"></select>
        </div>

        <div class="mc-field settings-field" data-field-wrap="modelId">
          <label class="mc-label settings-label" for="mc-model">${t("model.model")}</label>
          <div class="mc-model">
            <input id="mc-model" class="mc-input settings-input" type="text" inputmode="text" autocomplete="off"
                   data-field="modelId" aria-label="${t("model.model")}" aria-describedby="mc-model-hint">
            <button type="button" class="mc-icon-button" data-model-toggle aria-label="${t("model.chooseModel")}"
                    aria-expanded="false" aria-controls="mc-model-list"><svg viewBox="0 0 16 16" aria-hidden="true"><path d="M4 6l4 4 4-4"/></svg></button>
          </div>
          <p class="mc-field-hint settings-help" id="mc-model-hint" data-model-hint></p>
          <div class="mc-model-list" id="mc-model-list" data-model-list hidden role="listbox" aria-label="${t("model.models")}"></div>
        </div>
      </div>
      <div data-basic-endpoint hidden></div>

      <div class="mc-saved-models" data-saved-models-section hidden>
        <div class="mc-saved-models-header">
          <span class="mc-label settings-label">${t("model.savedModels")}</span>
          <button type="button" class="mc-button settings-secondary" data-add-current-model>${t("model.addCurrentModel")}</button>
        </div>
        <div class="mc-saved-models" data-saved-model-list></div>
      </div>

      <div class="mc-field settings-field">
        <label class="mc-label settings-label" for="mc-key">${t("model.key")}</label>
        <div class="mc-key">
          <input id="mc-key" class="mc-input settings-input" type="password" autocomplete="new-password" data-field="apiKey"
                 aria-label="${t("model.key")}" aria-describedby="mc-key-state">
          <button type="button" class="mc-button settings-secondary" data-clear-key>${t("model.clearKey")}</button>
        </div>
        <p class="mc-field-hint settings-help" id="mc-key-state" data-key-state></p>
      </div>
    </section>

    <details class="mc-advanced settings-advanced">
      <summary>${t("model.advanced")}</summary>
      <div class="mc-advanced-fields">
      <div class="mc-field settings-field" data-endpoint-field>
        <label class="mc-label settings-label" for="mc-base">${t("model.endpoint")}</label>
        <input id="mc-base" class="mc-input settings-input" type="text" inputmode="url" autocomplete="off"
               data-field="baseUrl" aria-label="${t("model.endpoint")}">
      </div>

      <section class="mc-card settings-section" aria-labelledby="mc-headers-heading">
        <div class="mc-card-heading settings-section-copy">
          <h3 class="settings-section-heading" id="mc-headers-heading">${t("model.customHeaders")}</h3>
          <p class="settings-help">${t("model.customHeadersLead")}</p>
        </div>
        <div class="mc-headers-table" data-headers-list></div>
        <div class="mc-header-add-row">
          <input id="mc-header-name" class="mc-input settings-input" type="text" placeholder="${t("model.headerName")}"
                 aria-label="${t("model.headerName")}" autocomplete="off">
          <input id="mc-header-value" class="mc-input settings-input" type="text" placeholder="${t("model.headerValue")}"
                 aria-label="${t("model.headerValue")}" autocomplete="off">
          <button type="button" class="mc-button settings-secondary" data-add-header>${t("model.addHeader")}</button>
        </div>
        <p class="mc-field-hint settings-help">${t("model.headersHint")}</p>
      </section>

      <section class="mc-card settings-section" aria-labelledby="mc-context-heading">
        <div class="mc-card-heading settings-section-copy">
          <h2 class="settings-section-heading" id="mc-context-heading">${t("model.context")}</h2>
          <p>${t("model.contextLead")}</p>
        </div>
        <div class="mc-field settings-field">
          <label class="mc-label settings-label" for="mc-context-override">${t("model.contextLabel")}</label>
          <input id="mc-context-override" class="mc-input settings-input" type="text" inputmode="numeric" autocomplete="off"
                 data-field="contextWindowOverride" aria-label="${t("model.contextAria")}" aria-describedby="mc-numeric-hint">
        </div>
        <div class="mc-field settings-field">
          <label class="mc-label settings-label" for="mc-max-output">${t("model.output")}</label>
          <input id="mc-max-output" class="mc-input settings-input" type="text" inputmode="numeric" autocomplete="off"
                 data-field="maxOutputTokens" aria-label="${t("model.outputAria")}" aria-describedby="mc-numeric-hint">
        </div>
        <p class="mc-field-hint settings-help" id="mc-numeric-hint" data-numeric-hint></p>
        <p class="mc-context-limit" data-context-limit></p>
      </section>

      <section class="mc-card settings-section" aria-label="${t("model.reasoning")}">
        <label class="mc-switch-row settings-row">
          <span class="mc-switch-copy settings-row-copy">
            <span class="mc-switch-title settings-label">${t("model.reasoning")}</span>
            <span class="mc-switch-description settings-help">${t("model.reasoningHint")}</span>
            <span class="mc-switch-flag settings-help" data-reasoning-flag aria-live="polite"></span>
          </span>
          <input type="checkbox" role="switch" data-field="showReasoning" aria-label="${t("model.reasoning")}">
        </label>
      </section>
      </div>
    </details>

    <div class="mc-editor-footer">
      <div class="mc-actions settings-actions">
        <span class="mc-dirty settings-help" data-dirty role="status" aria-live="polite" hidden>有未保存的更改</span>
        <button type="button" class="mc-button settings-secondary" data-test>${t("model.test")}</button>
        <button type="button" class="mc-button settings-primary" data-save>${t("model.save")}</button>
      </div>
      <div class="mc-feedback" aria-live="polite" aria-atomic="true">
        <p class="mc-status settings-status" role="status" data-status></p>
        <p class="mc-error settings-status is-error" role="alert" aria-live="assertive" data-error></p>
        <button type="button" class="mc-button mc-retry settings-secondary" data-retry hidden>${t("model.retry")}</button>
      </div>
    </div>
    </div>
    <div data-page-feedback></div>

    <dialog class="mc-delete-dialog" data-delete-confirm aria-labelledby="mc-delete-title">
      <h2 id="mc-delete-title">删除配置？</h2>
      <p class="settings-help" data-delete-description></p>
      <div class="settings-actions">
        <button type="button" class="settings-secondary" data-delete-cancel autofocus>取消</button>
        <button type="button" class="settings-danger" data-delete-accept>确认删除</button>
      </div>
    </dialog>
  </div>`;

function isRecord(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function isProvider(record) {
  return isRecord(record) && typeof record.id === "string"
    && typeof record.displayName === "string" && typeof record.defaultBaseUrl === "string";
}

function isModel(record) {
  return isRecord(record) && typeof record.id === "string" && typeof record.displayName === "string";
}

function normalizeSnapshot(value) {
  const candidate = isRecord(value) && isRecord(value.snapshot) ? value.snapshot : value;
  if (!isRecord(candidate)
      || typeof candidate.providerId !== "string"
      || !Array.isArray(candidate.providers) || !candidate.providers.every(isProvider)
      || typeof candidate.baseUrl !== "string"
      || typeof candidate.modelId !== "string"
      || !Array.isArray(candidate.availableModels) || !candidate.availableModels.every(isModel)
      || typeof candidate.contextWindowOverrideText !== "string"
      || typeof candidate.maxOutputTokensText !== "string"
      || typeof candidate.contextLimitText !== "string"
      || typeof candidate.providerStatusText !== "string"
      || typeof candidate.modelStatusText !== "string"
      || typeof candidate.keyStateText !== "string"
      || typeof candidate.isKeySaved !== "boolean"
      || typeof candidate.showReasoning !== "boolean"
      || typeof candidate.isBusy !== "boolean"
      || typeof candidate.statusText !== "string"
      || typeof candidate.errorText !== "string") return null;

  const profiles = Array.isArray(candidate.profiles)
    ? candidate.profiles.filter(isRecord).map(p => ({
        id: String(p.id || ""),
        displayName: String(p.displayName || p.id || ""),
        providerId: String(p.providerId || ""),
        presetId: String(p.presetId || ""),
        baseUrl: String(p.baseUrl || ""),
        selectedModelId: String(p.selectedModelId || ""),
        modelCount: typeof p.modelCount === "number" ? p.modelCount : 0,
        isActive: Boolean(p.isActive),
        isSaved: Boolean(p.isSaved),
      }))
    : [];

  const presets = Array.isArray(candidate.presets)
    ? candidate.presets.filter(isRecord).map(p => ({
        id: String(p.id || ""),
        displayName: String(p.displayName || p.id || ""),
        kind: String(p.kind || ""),
        group: String(p.group || "official"),
        defaultBaseUrl: String(p.defaultBaseUrl || ""),
        defaultModelId: String(p.defaultModelId || ""),
        supportsModelList: p.supportsModelList !== false,
        keyOptional: Boolean(p.keyOptional),
        defaultHeaders: Array.isArray(p.defaultHeaders)
          ? p.defaultHeaders.filter(isRecord).map(h => ({ name: String(h.name || ""), value: String(h.value || "") }))
          : [],
      }))
    : [];

  const savedModels = Array.isArray(candidate.savedModels)
    ? candidate.savedModels.filter(isRecord).map(m => ({
        id: String(m.id || ""),
        displayName: String(m.displayName || m.id || ""),
        enabled: m.enabled !== false,
        source: String(m.source || "manual"),
      }))
    : [];

  const customHeaders = Array.isArray(candidate.customHeaders)
    ? candidate.customHeaders.filter(isRecord).map(h => ({
        name: String(h.name || ""),
        value: String(h.value || ""),
      }))
    : [];

  return {
    providerId: candidate.providerId,
    selectedProfileId: typeof candidate.selectedProfileId === "string" ? candidate.selectedProfileId : candidate.providerId,
    activeProfileId: typeof candidate.activeProfileId === "string" ? candidate.activeProfileId : "",
    activeModelId: typeof candidate.activeModelId === "string" ? candidate.activeModelId : "",
    profileDisplayName: typeof candidate.profileDisplayName === "string" ? candidate.profileDisplayName : "",
    presetId: typeof candidate.presetId === "string" ? candidate.presetId : "",
    isKeyOptional: Boolean(candidate.isKeyOptional),
    profiles,
    presets,
    savedModels,
    customHeaders,
    providers: candidate.providers.map(provider => ({ ...provider })),
    baseUrl: candidate.baseUrl,
    modelId: candidate.modelId,
    availableModels: candidate.availableModels.map(model => ({ ...model })),
    contextWindowOverrideText: candidate.contextWindowOverrideText,
    maxOutputTokensText: candidate.maxOutputTokensText,
    contextLimitText: candidate.contextLimitText,
    providerStatusText: candidate.providerStatusText,
    modelStatusText: candidate.modelStatusText,
    keyStateText: candidate.keyStateText,
    isKeySaved: candidate.isKeySaved,
    showReasoning: candidate.showReasoning,
    isBusy: candidate.isBusy,
    statusText: candidate.statusText,
    errorText: candidate.errorText,
  };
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

function positiveIntegerText(value) {
  if (typeof value !== "string" || value.trim() === "") return true;
  return /^\d+$/.test(value.trim()) && Number(value.trim()) > 0;
}

export async function mount(container, context) {
  const signal = context?.signal;
  const stylesheet = document.createElement("link");
  stylesheet.rel = "stylesheet";
  stylesheet.href = new URL("./model-connection.css", import.meta.url).href;
  stylesheet.dataset.settingsOwner = "model-connection";
  container.innerHTML = MARKUP;
  const advanced = container.querySelector(".mc-advanced");
  advanced.open = context?.state?.advancedOpen === true;

  let disposed = false;
  let mode = "loading";
  let snapshot = null;
  let localError = "";
  let styleError = "";
  let dirty = false;
  let pickerOpen = false;
  let retryCommand = null;
  let modelsFlight = null;
  let draftRevision = 0;
  let displayedProviderId = null;
  let displayedProfileId = null;

  const root = container.querySelector(".mc-page");
  const dirtyBanner = container.querySelector("[data-dirty]");
  const status = container.querySelector("[data-status]");
  const error = container.querySelector("[data-error]");
  const retry = container.querySelector("[data-retry]");
  const profilesSection = container.querySelector("[data-profiles-section]");
  const profileList = container.querySelector("[data-profile-list]");
  const deleteDialog = container.querySelector("[data-delete-confirm]");
  const editor = container.querySelector("[data-profile-editor]");
  const providerDialog = container.querySelector("[data-provider-dialog]");
  const dialogBody = container.querySelector("[data-dialog-body]");
  const editorTitle = container.querySelector("[data-editor-title]");
  const closeEditorButton = container.querySelector("[data-close-editor]");
  const presetSelect = container.querySelector("[data-preset-select]");
  const createProfileButton = container.querySelector("[data-create-profile]");
  const pageFeedback = container.querySelector("[data-page-feedback]");
  const feedback = container.querySelector(".mc-feedback");
  const formFields = editor.querySelector(".mc-card");
  const keyField = editor.querySelector(".mc-key").closest(".settings-field");
  const endpointField = editor.querySelector("[data-endpoint-field]");
  const basicEndpoint = editor.querySelector("[data-basic-endpoint]");
  const footer = editor.querySelector(".mc-editor-footer");
  const originalFeedbackParent = feedback.parentElement;
  const fetchModelsButton = container.querySelector("[data-fetch-models]");
  const profileNameWrap = container.querySelector("[data-profile-name-wrap]");
  const profileNameInput = container.querySelector("#mc-profile-name");
  const providerSelect = container.querySelector("#mc-provider");
  // Native selects stay interactive inside the dialog. The shared select adapter mounts outside it.
  const dialogProviderSelect = container.querySelector("#mc-dialog-provider");
  const modelInput = container.querySelector("#mc-model");
  const modelHint = container.querySelector("[data-model-hint]");
  const modelToggle = container.querySelector("[data-model-toggle]");
  const modelList = container.querySelector("[data-model-list]");
  const savedModelsSection = container.querySelector("[data-saved-models-section]");
  const savedModelList = container.querySelector("[data-saved-model-list]");
  const addCurrentModelButton = container.querySelector("[data-add-current-model]");
  const baseInput = container.querySelector("#mc-base");
  const keyInput = container.querySelector("#mc-key");
  const keyState = container.querySelector("[data-key-state]");
  const clearKeyButton = container.querySelector("[data-clear-key]");
  const contextOverride = container.querySelector("#mc-context-override");
  const maxOutput = container.querySelector("#mc-max-output");
  const numericHint = container.querySelector("[data-numeric-hint]");
  const contextLimit = container.querySelector("[data-context-limit]");
  const showReasoning = container.querySelector('[data-field="showReasoning"]');
  const reasoningFlag = container.querySelector("[data-reasoning-flag]");
  const testButton = container.querySelector("[data-test]");
  const saveButton = container.querySelector("[data-save]");
  const headersList = container.querySelector("[data-headers-list]");
  const headerNameInput = container.querySelector("#mc-header-name");
  const headerValueInput = container.querySelector("#mc-header-value");
  const addHeaderButton = container.querySelector("[data-add-header]");
  let creatingProfile = false;
  let waitingForPreset = false;
  let keyEdited = false;
  let keyStaged = false;
  let deleteTarget = null;
  let opener = null;

  function updateSaveLabel() {
    saveButton.textContent = creatingProfile ? "新增"
      : snapshot.activeProfileId === snapshot.selectedProfileId && snapshot.activeModelId === snapshot.modelId
        ? "保存更改" : "保存并使用";
  }

  function placeFeedback() {
    const target = root.hasAttribute("data-has-profiles") && (!providerDialog.open || waitingForPreset)
      ? providerDialog.open ? dialogBody : pageFeedback
      : originalFeedbackParent;
    if (feedback.parentElement !== target) target.append(feedback);
  }

  function showEditor(create, trigger) {
    creatingProfile = create;
    waitingForPreset = create;
    opener = trigger;
    dialogBody.scrollTop = 0;
    editorTitle.textContent = create ? "新增服务商" : "编辑服务商";
    presetSelect.value = create ? "" : snapshot.presetId;
    if (presetSelect.selectedIndex === -1) presetSelect.value = "";
    editor.hidden = create;
    footer.hidden = create;
    updateSaveLabel();
    if (!create) renderSnapshot();
    status.textContent = "";
    error.textContent = "";
    dirty = false;
    renderDirty();
    setPickerOpen(false);
    providerDialog.showModal();
    placeFeedback();
    (create ? presetSelect : editorTitle).focus({ preventScroll: true });
  }

  async function closeEditor() {
    if (mode === "busy") return;
    if (keyStaged) {
      const cleared = await sendCommand("modelConnection.setDraft", { field: "apiKey", value: "" }, false);
      if (!cleared || disposed) return;
    }
    keyInput.value = "";
    keyEdited = false;
    providerDialog.close();
    setPickerOpen(false);
    placeFeedback();
    const restored = opener?.isConnected ? opener
      : [...profileList.querySelectorAll("[data-edit-profile]")].find(button => button.dataset.profileId === opener?.dataset.profileId);
    (restored || createProfileButton).focus({ preventScroll: true });
  }

  function getGroupLabel(group) {
    switch (group) {
      case "official": return t("model.tabOfficial");
      case "aggregator": return t("model.tabAggregator");
      case "local": return t("model.tabLocal");
      case "custom": return t("model.tabCustom");
      default: return group || "";
    }
  }

  function renderPresets() {
    const placeholder = new Option("选择服务商", "");
    placeholder.disabled = true;
    presetSelect.replaceChildren(placeholder);
    const groups = new Map();
    for (const preset of snapshot.presets) {
      if (!groups.has(preset.group)) {
        const group = document.createElement("optgroup");
        group.label = getGroupLabel(preset.group);
        groups.set(preset.group, group);
        presetSelect.append(group);
      }
      groups.get(preset.group).append(new Option(preset.displayName, preset.id));
    }
    presetSelect.value = waitingForPreset ? "" : snapshot.presetId;
    if (presetSelect.selectedIndex === -1) presetSelect.value = "";
    presetSelect.closest("[data-preset-field]").hidden = snapshot.presets.length === 0;
    dialogProviderSelect.closest("[data-dialog-provider]").hidden = waitingForPreset || Boolean(snapshot.presetId);
  }

  function renderHeaders() {
    if (!headersList) return;
    headersList.replaceChildren();
    if (!snapshot || snapshot.customHeaders.length === 0) {
      const empty = document.createElement("p");
      empty.className = "mc-model-empty";
      empty.textContent = t("model.noHeaders");
      headersList.append(empty);
      return;
    }

    for (const header of snapshot.customHeaders) {
      const row = document.createElement("div");
      row.className = "mc-header-row";

      const keySpan = document.createElement("span");
      keySpan.className = "mc-header-key";
      keySpan.textContent = header.name;

      const valSpan = document.createElement("span");
      valSpan.className = "mc-header-val";
      valSpan.textContent = header.value;

      const removeBtn = document.createElement("button");
      removeBtn.type = "button";
      removeBtn.className = "mc-button settings-secondary mc-btn-sm";
      removeBtn.textContent = t("model.removeModel");
      removeBtn.disabled = mode !== "ready";
      removeBtn.addEventListener("click", () => {
        if (mode !== "ready") return;
        markDirty();
        void sendCommand("modelConnection.removeHeader", { name: header.name });
      });

      row.append(keySpan, valSpan, removeBtn);
      headersList.append(row);
    }
  }

  const initialState = isRecord(context?.state) ? context.state : null;

  function setMode(nextMode) {
    mode = nextMode;
    renderMode();
  }

  function renderMode() {
    root.dataset.state = mode;
    const interactive = mode === "ready";
    for (const control of container.querySelectorAll("input, select, button[data-test], button[data-save], button[data-clear-key], button[data-model-toggle], button[data-add-current-model], button[data-create-profile], button[data-add-header], button[data-profile-id], button[data-fetch-models]"))
      control.disabled = !interactive;
    // 密钥输入框永不因读取失败而禁用：用户必须仍能输入。
    keyInput.disabled = mode === "busy";
    retry.hidden = mode === "loading" || mode === "busy" || (!localError && !(snapshot && snapshot.errorText));
    retry.textContent = retryCommand ? t("model.retryChange") : t("model.reload");
    retry.disabled = mode === "loading" || mode === "busy";
    testButton.disabled = !interactive;
    saveButton.disabled = !interactive;
    clearKeyButton.disabled = !interactive || !snapshot?.isKeySaved;
    closeEditorButton.disabled = mode === "busy";
    createProfileButton.disabled = !interactive || !snapshot?.presets.length;
  }

  function renderDirty() {
    dirtyBanner.hidden = !dirty;
  }

  function renderProfiles() {
    if (!snapshot) return;
    const hasProfilesFeature = snapshot.presets.length > 0 || snapshot.profiles.length > 0;
    profilesSection.hidden = !hasProfilesFeature;
    root.toggleAttribute("data-has-profiles", hasProfilesFeature);
    profileNameWrap.hidden = !hasProfilesFeature;
    savedModelsSection.hidden = !hasProfilesFeature;
    container.querySelector("[data-model-header]").hidden = !hasProfilesFeature;
    if (!hasProfilesFeature) return;

    if (editor.parentElement !== dialogBody) {
      const modelHeader = container.querySelector("[data-model-header]");
      formFields.insertBefore(basicEndpoint, modelHeader);
      basicEndpoint.hidden = false;
      basicEndpoint.append(endpointField);
      formFields.insertBefore(keyField, modelHeader);
      dialogBody.append(editor);
      providerDialog.append(footer);
    }
    providerSelect.closest("[data-field-wrap]").hidden = true;
    placeFeedback();
    profileNameInput.value = snapshot.profileDisplayName;
    updateSaveLabel();
    testButton.textContent = "测试连接";

    const profiles = snapshot.profiles.filter(profile => profile.isSaved || profile.id === snapshot.activeProfileId);
    profileList.replaceChildren();
    container.querySelector("[data-empty-profiles]").hidden = profiles.length > 0;
    for (const profile of profiles) {
      const provider = snapshot.presets.find(preset => preset.id === profile.presetId)
        || snapshot.providers.find(candidate => candidate.id === profile.providerId);
      const row = profileList.insertRow();
      row.insertCell().textContent = profile.displayName;
      const providerCell = row.insertCell();
      providerCell.className = "mc-provider-cell";
      providerCell.textContent = provider?.displayName || profile.providerId;
      const modelCell = row.insertCell();
      modelCell.className = "mc-model-cell";
      const model = document.createElement("span");
      const active = profile.id === snapshot.activeProfileId;
      model.textContent = active ? snapshot.activeModelId : profile.selectedModelId;
      modelCell.append(model);
      if (active) {
        const badge = document.createElement("small");
        badge.className = "mc-profile-state";
        badge.setAttribute("data-active-model", "");
        badge.textContent = t("model.activeBadge");
        modelCell.append(badge);
      }
      const actions = row.insertCell();
      actions.className = "mc-row-actions";
      const edit = rowAction("edit", "编辑", profile);
      edit.addEventListener("click", async () => {
        if (mode !== "ready") return;
        if (profile.id !== snapshot.selectedProfileId
            && !await sendCommand("modelConnection.selectProfile", { profileId: profile.id })) return;
        showEditor(false, edit);
      });
      const remove = rowAction("delete", "删除", profile);
      remove.addEventListener("click", () => confirmDelete(profile, remove));
      actions.append(edit, remove);
    }

    savedModelList.replaceChildren();
    for (const entry of snapshot.savedModels) {
      const row = document.createElement("div");
      row.className = "mc-saved-model-row";
      row.dataset.savedModelId = entry.id;

      const checkbox = document.createElement("input");
      checkbox.type = "checkbox";
      checkbox.checked = entry.enabled;
      checkbox.setAttribute("aria-label", entry.displayName);
      checkbox.addEventListener("change", () => {
        if (mode !== "ready") return;
        markDirty();
        void sendCommand("modelConnection.toggleModel", { modelId: entry.id, enabled: checkbox.checked });
      });

      const selectBtn = document.createElement("button");
      selectBtn.type = "button";
      selectBtn.className = "mc-saved-model-select";
      selectBtn.dataset.selectSavedModel = entry.id;
      selectBtn.textContent = entry.displayName;
      selectBtn.setAttribute("aria-current", String(entry.id === snapshot.modelId));
      selectBtn.addEventListener("click", () => {
        if (mode !== "ready") return;
        markDirty();
        void sendCommand("modelConnection.selectModel", { modelId: entry.id });
      });

      const removeBtn = document.createElement("button");
      removeBtn.type = "button";
      removeBtn.className = "mc-button settings-secondary";
      removeBtn.dataset.removeSavedModel = entry.id;
      removeBtn.textContent = t("model.removeModel");
      removeBtn.addEventListener("click", () => {
        if (mode !== "ready") return;
        markDirty();
        void sendCommand("modelConnection.removeModel", { modelId: entry.id });
      });

      row.append(checkbox, selectBtn, removeBtn);
      savedModelList.append(row);
    }
  }

  function rowAction(action, label, profile) {
    const button = document.createElement("button");
    button.type = "button";
    button.className = "mc-icon-button";
    button.setAttribute("data-" + action + "-profile", "");
    button.dataset.profileId = profile.id;
    button.setAttribute("aria-label", label + " " + profile.displayName);
    button.title = label;
    button.innerHTML = action === "edit"
      ? '<svg viewBox="0 0 20 20" aria-hidden="true"><path d="m8 12 1-4 6-6 3 3-6 6-4 1Z"/><path d="M15 10v6H3V4h6"/></svg>'
      : '<svg viewBox="0 0 20 20" aria-hidden="true"><path d="M3 5h14M8 5V3h4v2M5 5l1 12h8l1-12M8 8v6m4-6v6"/></svg>';
    return button;
  }

  function renderSnapshot() {
    if (!snapshot) return;
    if ((displayedProviderId !== null && displayedProviderId !== snapshot.providerId)
        || (displayedProfileId !== null && displayedProfileId !== snapshot.selectedProfileId)) {
      keyInput.value = "";
    }
    displayedProviderId = snapshot.providerId;
    displayedProfileId = snapshot.selectedProfileId;
    status.textContent = ownerFeedback(snapshot.statusText);
    error.textContent = localError || ownerFeedback(snapshot.errorText) || styleError;

    renderProfiles();
    renderPresets();
    renderHeaders();

    for (const select of [providerSelect, dialogProviderSelect]) {
      select.replaceChildren(...snapshot.providers.map(provider => new Option(provider.displayName, provider.id)));
      select.value = snapshot.providerId;
    }

    modelInput.value = snapshot.modelId;
    modelHint.textContent = snapshot.modelStatusText && snapshot.modelStatusText !== snapshot.modelId
      ? snapshot.modelStatusText : "";
    buildModelList();

    baseInput.value = snapshot.baseUrl;
    contextOverride.value = snapshot.contextWindowOverrideText;
    maxOutput.value = snapshot.maxOutputTokensText;
    contextLimit.textContent = snapshot.contextLimitText;
    numericHint.textContent = !positiveIntegerText(snapshot.contextWindowOverrideText) || !positiveIntegerText(snapshot.maxOutputTokensText)
      ? t("model.numericHint")
      : "";

    keyState.textContent = snapshot.isKeySaved
      ? t("model.keySaved")
      : snapshot.isKeyOptional
        ? t("model.keyOptional")
        : t("model.keyNotSaved");
    showReasoning.checked = snapshot.showReasoning;
    updateReasoningFlag();
    if (numericHint.textContent) advanced.open = true;
  }

  // 即时保存语义只在这里陈述一次；开关说明行只描述行为本身，避免同一句话出现在两处。
  function updateReasoningFlag() {
    reasoningFlag.textContent = t("model.instant");
  }

  function buildModelList() {
    modelList.replaceChildren();
    modelList.setAttribute("aria-busy", String(modelsFlight !== null));
    if (!snapshot || snapshot.availableModels.length === 0) {
      const empty = document.createElement("p");
      empty.className = "mc-model-empty";
      empty.textContent = t(modelsFlight ? "model.loadingModels" : "model.noModels");
      modelList.append(empty);
      return;
    }
    for (const model of snapshot.availableModels) {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "mc-model-item";
      item.setAttribute("role", "option");
      item.dataset.modelId = model.id;
      item.textContent = model.displayName;
      item.setAttribute("aria-selected", String(model.id === snapshot.modelId));
      if (model.id === snapshot.modelId) {
        const check = document.createElement("span");
        check.textContent = "✓";
        check.setAttribute("aria-hidden", "true");
        item.append(check);
      }
      item.addEventListener("click", () => selectModel(model.id));
      modelList.append(item);
    }
  }

  function renderPicker() {
    modelList.hidden = !pickerOpen;
    modelToggle.setAttribute("aria-expanded", String(pickerOpen));
  }

  function presentFailure(message, command = null) {
    localError = message;
    retryCommand = command;
    if (snapshot) renderSnapshot();
    else error.textContent = message;
    setMode("ready");
  }

  async function readAuthoritativeSnapshot() {
    const result = await context.request("modelConnection.get");
    const current = normalizeSnapshot(result);
    if (!current) throw new Error("SETTINGS_INVALID_SNAPSHOT");
    return current;
  }

  async function refreshSnapshot(force = false) {
    if (disposed) return;
    if (mode === "busy" || (mode === "loading" && !force)) return;
    setMode("busy");
    localError = "";
    retryCommand = null;
    try {
      const current = await readAuthoritativeSnapshot();
      if (disposed) return;
      snapshot = current;
      applyInitialState();
      renderSnapshot();
      setMode("ready");
      if (!root.hasAttribute("data-has-profiles")) void refreshModels();
    } catch {
      if (disposed) return;
      localError = t("model.loadFailed");
      retryCommand = null;
      if (snapshot) renderSnapshot();
      else error.textContent = localError;
      setMode("read-error");
    }
  }

  async function sendCommand(type, payload = {}, flushDraft = true) {
    if (disposed || mode !== "ready") return;
    const resettingKey = type === "modelConnection.clearKey" || type === "modelConnection.applyPreset";
    const fields = flushDraft && providerDialog.open && !waitingForPreset
      ? editedFields().filter(change => change.field !== payload.field && !(resettingKey && change.field === "apiKey"))
      : [];
    if (type === "modelConnection.applyPreset" && keyStaged) {
      fields.push({ field: "apiKey", value: "" });
    }
    // Any explicit action supersedes an older background catalogue response.
    draftRevision++;
    modelsFlight = null;
    setMode("busy");
    localError = "";
    retryCommand = null;
    let previousSnapshot = snapshot;
    const button = type === "modelConnection.test" ? testButton : type === "modelConnection.save" ? saveButton
      : type === "modelConnection.refreshModels" ? fetchModelsButton : null;
    const buttonLabel = button?.textContent;
    if (button) {
      button.setAttribute("aria-busy", "true");
      button.textContent = type === "modelConnection.test" ? "测试中…"
        : type === "modelConnection.save" ? "保存中…" : "获取中…";
    }
    try {
      for (const change of fields) {
        const draft = normalizeSnapshot(await context.request("modelConnection.setDraft", change));
        if (!draft) throw new Error("SETTINGS_INVALID_SNAPSHOT");
        if (disposed) return;
        previousSnapshot = draft;
        if (change.field === "apiKey") {
          keyEdited = false;
          keyStaged = Boolean(change.value);
        }
      }
      const result = await context.request(type, payload);
      const updated = normalizeSnapshot(result);
      if (!updated) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      if (disposed) return;
      snapshot = updated;
      if (type === "modelConnection.setDraft" && payload.field === "apiKey" && providerDialog.open) {
        keyEdited = false;
        keyStaged = Boolean(payload.value);
      }
      if (type === "modelConnection.save") dirty = false;
      if (type === "modelConnection.clearKey" || type === "modelConnection.save"
        || type === "modelConnection.selectProfile" || type === "modelConnection.createProfile" || type === "modelConnection.deleteProfile"
        || type === "modelConnection.applyPreset"
        || (type === "modelConnection.setDraft" && payload.field === "providerId")) {
        keyInput.value = "";
        keyEdited = false;
        keyStaged = false;
      }
      renderSnapshot();
      renderDirty();
      setMode("ready");
      if (type === "modelConnection.save" && providerDialog.open) closeEditor();
      if (pickerOpen && ((type === "modelConnection.setDraft"
        && (payload.field === "providerId" || payload.field === "baseUrl"))
        || type === "modelConnection.selectProfile" || type === "modelConnection.createProfile")) void refreshModels();
      return true;
    } catch (caught) {
      if (disposed) return;
      const message = t("model.notCompleted");
      const failedSnapshot = normalizeSnapshot(caught?.details);
      if (failedSnapshot) {
        snapshot = failedSnapshot;
        renderSnapshot();
        renderDirty();
        const retryable = type !== "modelConnection.setDraft" || payload.field !== "apiKey";
        presentFailure(failedSnapshot.errorText || message, retryable ? { type, payload } : null);
        return;
      }
      snapshot = previousSnapshot;
      presentFailure(message);
    } finally {
      if (button) {
        button.removeAttribute("aria-busy");
        if (button.textContent.endsWith("…")) button.textContent = buttonLabel;
      }
    }
  }

  async function refreshModels() {
    if (disposed || mode !== "ready" || !snapshot || modelsFlight) return;
    const flight = { revision: draftRevision, providerId: snapshot.providerId, baseUrl: snapshot.baseUrl };
    modelsFlight = flight;
    buildModelList();
    const isCurrent = () => !disposed && modelsFlight === flight && draftRevision === flight.revision;
    const applyModels = updated => {
      if (!isCurrent() || !updated || updated.providerId !== flight.providerId || updated.baseUrl !== flight.baseUrl) return;
      // Update catalogue feedback only. Do not repaint text inputs while the user
      // is typing a new endpoint/model, or change the explicitly selected model.
      snapshot = { ...snapshot, availableModels: updated.availableModels,
        contextLimitText: updated.contextLimitText, statusText: updated.statusText, errorText: updated.errorText };
      status.textContent = ownerFeedback(snapshot.statusText);
      contextLimit.textContent = snapshot.contextLimitText;
      localError = "";
      error.textContent = ownerFeedback(snapshot.errorText) || styleError;
      retryCommand = snapshot.errorText ? { type: "modelConnection.refreshModels", payload: {} } : null;
      renderMode();
    };
    try {
      const result = await context.request("modelConnection.refreshModels");
      const updated = normalizeSnapshot(result);
      if (!updated) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      applyModels(updated);
    } catch (caught) {
      if (!isCurrent()) return;
      const updated = normalizeSnapshot(caught?.details);
      if (updated) applyModels(updated);
      else {
        localError = t("model.notCompleted");
        retryCommand = { type: "modelConnection.refreshModels", payload: {} };
        error.textContent = localError;
        renderMode();
      }
    } finally {
      if (modelsFlight === flight) {
        modelsFlight = null;
        if (!disposed) buildModelList();
      }
    }
  }

  function editedFields() {
    const fields = [
      [profileNameInput, snapshot.profileDisplayName],
      [baseInput, snapshot.baseUrl],
      [modelInput, snapshot.modelId],
      [contextOverride, snapshot.contextWindowOverrideText],
      [maxOutput, snapshot.maxOutputTokensText],
    ].filter(([input, value]) => input.value !== value)
      .map(([input]) => ({ field: input.dataset.field, value: input.value }));
    if (keyEdited) {
      fields.push({ field: "apiKey", value: keyInput.value });
    }
    return fields;
  }

  function markDirty() {
    if (!dirty) {
      dirty = true;
      renderDirty();
    }
  }

  function applyInitialState() {
    if (!initialState || !snapshot) return;
    const draft = isRecord(initialState.draft) ? initialState.draft : {};
    if (typeof draft.providerId === "string" && snapshot.providers.some(p => p.id === draft.providerId))
      providerSelect.value = draft.providerId;
    if (typeof draft.baseUrl === "string") baseInput.value = draft.baseUrl;
    if (typeof draft.modelId === "string") { modelInput.value = draft.modelId; modelHint.textContent = ""; }
    if (typeof draft.contextWindowOverrideText === "string") contextOverride.value = draft.contextWindowOverrideText;
    if (typeof draft.maxOutputTokensText === "string") maxOutput.value = draft.maxOutputTokensText;
    if (typeof initialState.dirty === "boolean" && initialState.dirty) dirty = true;
    if (typeof initialState.pickerOpen === "boolean") pickerOpen = initialState.pickerOpen;
    renderPicker();
    numericHint.textContent = !positiveIntegerText(contextOverride.value) || !positiveIntegerText(maxOutput.value)
      ? t("model.numericHint")
      : "";
  }

  function selectModel(id) {
    if (disposed || mode !== "ready") return;
    modelInput.value = id;
    modelHint.textContent = "";
    setPickerOpen(false);
    markDirty();
    void sendCommand("modelConnection.setDraft", { field: "modelId", value: id });
  }

  function setPickerOpen(next) {
    pickerOpen = next;
    renderPicker();
  }

  function changeProvider(event) {
    if (mode !== "ready") return;
    const value = event.target.value;
    if (value !== snapshot?.providerId) {
      keyInput.value = "";
      markDirty();
      void sendCommand("modelConnection.setDraft", { field: "providerId", value });
    }
  }
  providerSelect.addEventListener("change", changeProvider);
  dialogProviderSelect.addEventListener("change", changeProvider);

  profileNameInput.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = profileNameInput.value;
    if (value !== snapshot?.profileDisplayName) {
      markDirty();
    }
  });

  createProfileButton.addEventListener("click", () => showEditor(true, createProfileButton));
  closeEditorButton.addEventListener("click", closeEditor);
  providerDialog.addEventListener("cancel", event => {
    event.preventDefault();
    closeEditor();
  });
  presetSelect.addEventListener("change", async () => {
    if (mode !== "ready" || !presetSelect.value) return;
    const presetId = presetSelect.value;
    const applied = await sendCommand(
      waitingForPreset ? "modelConnection.createProfile" : "modelConnection.applyPreset", { presetId });
    if (!applied) return;
    waitingForPreset = false;
    presetSelect.value = snapshot.presetId;
    editor.hidden = false;
    footer.hidden = false;
    placeFeedback();
    markDirty();
  });

  addHeaderButton?.addEventListener("click", () => {
    if (mode !== "ready") return;
    const name = headerNameInput.value.trim();
    const value = headerValueInput.value.trim();
    if (!name) return;
    markDirty();
    headerNameInput.value = "";
    headerValueInput.value = "";
    void sendCommand("modelConnection.upsertHeader", { name, value });
  });

  function confirmDelete(profile, trigger) {
    if (mode !== "ready") return;
    deleteTarget = { profileId: profile.id, trigger };
    const name = "「" + profile.displayName + "」";
    deleteDialog.querySelector("[data-delete-description]").textContent = profile.id === snapshot.activeProfileId
      ? "删除" + name + "后，将切换到另一套可用配置。"
      : "删除" + name + "及其保存的模型？";
    deleteDialog.showModal();
  }
  deleteDialog.querySelector("[data-delete-cancel]").addEventListener("click", () => deleteDialog.close());
  deleteDialog.addEventListener("close", () => {
    if (disposed) return;
    const trigger = deleteTarget?.trigger;
    (trigger?.isConnected ? trigger : createProfileButton).focus({ preventScroll: true });
  });
  deleteDialog.querySelector("[data-delete-accept]").addEventListener("click", () => {
    deleteDialog.close();
    if (mode !== "ready" || !deleteTarget) return;
    void sendCommand("modelConnection.deleteProfile", { profileId: deleteTarget.profileId });
  });

  addCurrentModelButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    const modelId = modelInput.value.trim();
    if (!modelId) return;
    markDirty();
    void sendCommand("modelConnection.upsertModel", { modelId, enabled: true });
  });

  modelInput.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = modelInput.value;
    if (value !== snapshot?.modelId) {
      markDirty();
      if (!providerDialog.open) void sendCommand("modelConnection.setDraft", { field: "modelId", value });
    }
  });

  baseInput.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = baseInput.value;
    if (value !== snapshot?.baseUrl) {
      markDirty();
      if (!providerDialog.open) void sendCommand("modelConnection.setDraft", { field: "baseUrl", value });
    }
  });

  contextOverride.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = contextOverride.value;
    if (value !== snapshot?.contextWindowOverrideText) {
      markDirty();
      if (!providerDialog.open) void sendCommand("modelConnection.setDraft", { field: "contextWindowOverride", value });
    }
  });

  maxOutput.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = maxOutput.value;
    if (value !== snapshot?.maxOutputTokensText) {
      markDirty();
      if (!providerDialog.open) void sendCommand("modelConnection.setDraft", { field: "maxOutputTokens", value });
    }
  });

  // 密钥只写不读。弹窗内等用户操作时一并提交编辑中的字段。
  keyInput.addEventListener("input", () => {
    if (mode !== "ready") return;
    markDirty();
    if (providerDialog.open) keyEdited = true;
    else void sendCommand("modelConnection.setDraft", { field: "apiKey", value: keyInput.value });
  });

  clearKeyButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("modelConnection.clearKey", {});
  });

  showReasoning.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = showReasoning.checked;
    // 独立即时生效，不等“保存连接”；不属于未保存草稿。
    void sendCommand("modelConnection.setShowReasoning", { value });
  });

  modelToggle.addEventListener("click", () => {
    if (mode !== "ready") return;
    setPickerOpen(!pickerOpen);
    if (pickerOpen && !providerDialog.open) void refreshModels();
  });

  fetchModelsButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    setPickerOpen(true);
    void sendCommand("modelConnection.refreshModels");
  });

  testButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("modelConnection.test", {});
  });

  saveButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("modelConnection.save", {});
  });

  retry.addEventListener("click", () => {
    if (mode === "busy" || mode === "loading") return;
    if (retryCommand?.type === "modelConnection.refreshModels" && !providerDialog.open) void refreshModels();
    else if (retryCommand) void sendCommand(retryCommand.type, retryCommand.payload);
    else void refreshSnapshot();
  });

  const unsubscribeTheme = typeof context?.onThemeChanged === "function"
    ? context.onThemeChanged(() => { if (!disposed && mode === "ready" && !providerDialog.open) void refreshSnapshot(); })
    : () => {};

  function getState() {
    return {
      dirty,
      pickerOpen,
      advancedOpen: advanced.open,
      // 注意：apiKey 不写入页面状态（只写不读，避免把密钥暂存到内存快照）。
      draft: {
        providerId: providerSelect.value,
        baseUrl: baseInput.value,
        modelId: modelInput.value,
        contextWindowOverrideText: contextOverride.value,
        maxOutputTokensText: maxOutput.value,
      },
    };
  }


  const dispose = () => {
    if (disposed) return;
    disposed = true;
    if (providerDialog.open) providerDialog.close();
    if (deleteDialog.open) deleteDialog.close();
    unsubscribeTheme();
    signal?.removeEventListener("abort", dispose);
    stylesheet.remove();
  };
  dispose.getState = getState;
  signal?.addEventListener("abort", dispose, { once: true });
  if (signal?.aborted) dispose();

  const stylesheetLoaded = await waitForStylesheet(stylesheet, signal);
  if (disposed) return dispose;
  if (!stylesheetLoaded) {
    styleError = t("model.styleFailed");
    error.textContent = styleError;
  }
  void refreshSnapshot(true);
  return dispose;
}
