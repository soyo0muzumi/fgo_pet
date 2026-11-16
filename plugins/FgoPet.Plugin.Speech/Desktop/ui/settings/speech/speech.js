const OPENAI_VOICE_PRESETS = [
  "alloy",
  "coral",
  "nova",
  "sage",
  "shimmer",
  "echo",
  "fable",
  "onyx",
];

const OPENAI_MODEL_PRESETS = [
  "gpt-4o-mini-tts",
  "tts-1",
  "tts-1-hd",
];

const AUTO_READ_LIMIT_PRESETS = [100, 200, 300];

const TEXT = {
  lead: "管理角色回复的朗读开关、试听效果与语音服务；声音始终在本机播放，朗读文本按所选服务发送。",
  stateOnAuto: "朗读已开启 · 自动朗读",
  stateOnManual: "朗读已开启 · 手动触发",
  stateOff: "朗读已关闭 · 可先试听",
  dirty: "有未保存更改",
  enableSectionLabel: "朗读状态与试听",
  enabledTitle: "启用角色朗读",
  enabledDesc: "开启后，角色每条文字回复旁会显示手动朗读按钮；本机服务需由你自行启动，本应用不会代为安装或拉起。",
  heroVoiceLabel: "当前音色",
  heroVoiceUnset: "尚未选择参考音色",
  heroTransferOpenAi: "朗读文本会发往所填 OpenAI 兼容服务地址合成，音频返回后在本机播放。",
  heroTransferIndexTts: "朗读文本与参考 WAV 会发往所填本机 IndexTTS 服务合成，音频返回后在本机播放。",
  heroPreviewBusy: "正在发送试听文本并准备本机播放…",
  providerSectionLabel: "配置语音服务",
  providerHeading: "配置语音服务",
  providerNoteOpenAi: "朗读文本会发送到上方填写的服务地址合成音频，返回后在本机播放（远程服务须使用 https://，仅本机回环可用 http://）。",
  providerNoteIndexTts: "朗读文本与参考 WAV 会发送到本机自建 IndexTTS WebUI（Gradio）合成，并在本机播放；两种服务互不自动回退。",
  channelPillOpenAi: "云端 / HTTP",
  channelPillIndexTts: "本机克隆",
  openAiHeading: "OpenAI 兼容接口配置",
  endpointLabel: "接口地址",
  endpointAria: "OpenAI 兼容接口地址",
  endpointDefaultHint: "默认 https://api.openai.com/v1",
  endpointHelp: "远程服务须使用 https://；仅本机回环地址可使用 http://。",
  modelLabel: "合成模型",
  modelAria: "OpenAI 兼容语音模型",
  modelPlaceholder: "例如 gpt-4o-mini-tts",
  voiceLabel: "音色名称",
  voiceAria: "OpenAI 兼容音色名称",
  voicePlaceholder: "例如 alloy",
  voiceHelp: "点击常用预设或直接输入第三方兼容接口支持的音色标识。",
  keyLabel: "API 密钥",
  keyPlaceholderSaved: "已保存密钥（如需更换请直接输入新密钥）",
  keyPlaceholderEmpty: "粘贴云端服务 API 密钥（如 sk-...）",
  clearKey: "清除密钥",
  clearKeyAria: "清除已保存的语音 API 密钥",
  keySaved: "已保存在 Windows 凭据管理器中（只写不读，不会回显）。",
  keyNotSaved: "尚未保存云端密钥；使用本机 IndexTTS 时无需填写。",
  indexHeading: "IndexTTS 本机克隆配置",
  indexEndpointLabel: "本机服务地址",
  indexEndpointAria: "IndexTTS 本机服务地址",
  indexDefaultHint: "默认 http://127.0.0.1:7860",
  indexHelp: "仅连接你已启动的本地 Gradio WebUI；本应用不会代为安装模型或启动服务端。",
  voicesLabel: "参考音色库",
  voicesAria: "选择参考音色",
  noVoiceOption: "尚未选择参考音色",
  voicesEmptyTitle: "还没有导入参考音色",
  voicesEmptyDesc: "先在下方填写音色名称，再导入一段 5–15 秒清晰单人说话的 WAV 音频（上限 20 MB）。",
  voiceActiveTag: "当前选中",
  deleteCopy: "删除所选音色",
  confirmTitle: "确认删除音色",
  deletePrompt: "确定删除「{name}」及本机缓存的音频副本？你原本选择的源 WAV 文件不会被删改。",
  cancel: "取消",
  confirmDelete: "确认删除",
  importTitle: "导入新音色",
  importImmediateBadge: "立即生效",
  newVoiceLabel: "音色名称",
  newVoicePlaceholder: "步骤 1：输入名称（1–80 字，如：玛修·日常）",
  importButton: "导入 WAV…",
  importHint: "步骤 2：选择单人、无背景音的清晰 WAV（≤ 20 MB）。音频仅发往上方设置的本机服务，不做训练，备份还原也不包含本机音频。",
  advancedSummary: "播放参数与自动朗读",
  playbackHeading: "播放与自动朗读",
  rateLabel: "朗读语速",
  rateReset: "恢复 1.0x",
  volumeLabel: "播放音量",
  autoReadTitle: "新回复自动朗读",
  autoReadDesc: "仅对当前会话中新建的回复生效；默认保持关闭，也可随时手动点播。",
  dndTitle: "专注 / 免打扰时暂停自动朗读",
  dndDesc: "处于免打扰状态时跳过自动朗读，手动点击消息旁按钮仍可播放。",
  limitLabel: "单条自动朗读上限（1–300 字）",
  limitAria: "单条自动朗读字数上限",
  limitUnit: "字",
  limitHint: "超过字数上限的回复不会自动播报，可由你在消息旁分段手动点播（上限 300 字）。",
  limitInvalid: "请输入 1 到 300 之间的整数。",
  preview: "试听示例",
  stopPreview: "停止播放",
  save: "保存语音设置",
  immediateHint: "「试听示例」会写入刚输入的 API 密钥并在顶部播放反馈；「清除密钥」、「导入 WAV」与「确认删除」立即生效，其余调整需点击「保存语音设置」。",
  reload: "重新加载",
  retryChange: "重试刚才的操作",
  loadFailed: "语音设置读取失败，请检查桌宠后端状态后重试。",
  notCompleted: "未能完成该操作，已保留当前已知配置；你可以重试。",
  styleFailed: "语音设置页面样式加载失败，请重新打开此页面。",
  summaryRate: "{rate}x",
  summaryVolume: "{volume}%",
  summaryAutoOn: "自动朗读 ≤{limit} 字",
  summaryAutoOff: "仅手动朗读",
};

const PROVIDER_LABELS = new Map([
  ["OpenAiCompatible", "OpenAI 兼容服务（云端 / HTTP）"],
  ["openai", "OpenAI 兼容服务（云端 / HTTP）"],
  ["IndexTts", "IndexTTS 本地音色克隆"],
  ["indextts", "IndexTTS 本地音色克隆"],
]);

const OWNER_FEEDBACK_NORMALIZATION = new Map([
  ["试听设置无效，请检查当前 provider 的配置。", "试听设置无效，请检查当前语音服务的配置。"],
]);

function formatText(template, values = {}) {
  return template.replace(/\{(\w+)\}/g, (match, key) => (values[key] === undefined ? match : String(values[key])));
}

function ownerFeedback(text) {
  return OWNER_FEEDBACK_NORMALIZATION.get(text) ?? text;
}

function providerDisplayLabel(provider) {
  return PROVIDER_LABELS.get(provider.id) || provider.displayName;
}

const MARKUP = `
  <div class="sc-page settings-page-body" data-state="loading">
    <header class="sc-header">
      <p class="sc-lead">${TEXT.lead}</p>
      <div class="sc-header-meta">
        <span class="sc-pill" data-speech-pill data-tone="neutral">
          <span class="sc-dot" aria-hidden="true"></span>
          <span data-speech-pill-text>${TEXT.stateOff}</span>
        </span>
        <span class="sc-pill sc-dirty" data-dirty data-tone="warn" role="status" aria-live="polite" hidden>${TEXT.dirty}</span>
      </div>
    </header>

    <section class="sc-panel sc-hero" aria-label="${TEXT.enableSectionLabel}">
      <label class="sc-switch-row">
        <span class="sc-switch-copy">
          <span class="sc-switch-title">${TEXT.enabledTitle}</span>
          <span class="sc-switch-description">${TEXT.enabledDesc}</span>
        </span>
        <input class="sc-switch" type="checkbox" role="switch" data-field="enabled" aria-label="${TEXT.enabledTitle}">
      </label>

      <hr class="sc-divider">

      <div class="sc-hero-audition">
        <div class="sc-hero-summary">
          <p class="sc-hero-voice">
            <span class="sc-hero-voice-label">${TEXT.heroVoiceLabel}：</span>
            <strong class="sc-hero-voice-value" data-hero-voice>正在读取…</strong>
          </p>
          <p class="sc-hero-transfer" data-hero-transfer>${TEXT.heroTransferOpenAi}</p>
        </div>
        <div class="sc-hero-actions">
          <button type="button" class="sc-btn sc-immediate" data-preview>${TEXT.preview}</button>
          <button type="button" class="sc-btn sc-btn--quiet" data-stop-preview>${TEXT.stopPreview}</button>
        </div>
      </div>

      <p class="sc-hero-feedback" data-hero-feedback data-tone="neutral" role="status" hidden></p>
    </section>

    <section class="sc-panel sc-workspace" aria-labelledby="sc-provider-heading">
      <div class="sc-provider-bar">
        <div class="sc-provider-copy">
          <div class="sc-title-row">
            <h2 class="sc-panel-title" id="sc-provider-heading">${TEXT.providerHeading}</h2>
            <span class="sc-pill sc-pill--sm" data-channel-pill data-tone="neutral">${TEXT.channelPillOpenAi}</span>
          </div>
          <p class="sc-panel-sub" data-channel-note>${TEXT.providerNoteOpenAi}</p>
        </div>
        <div class="sc-provider-control">
          <select id="sc-provider" class="sc-input settings-input" data-field="provider" aria-label="${TEXT.providerHeading}">
            <option value="" disabled selected>正在加载…</option>
          </select>
        </div>
      </div>

      <hr class="sc-divider">

      <div class="sc-subpanel" data-card="openai" role="region" aria-labelledby="sc-openai-heading">
        <h3 class="sc-visually-hidden" id="sc-openai-heading">${TEXT.openAiHeading}</h3>
        <div class="sc-grid-2">
          <div class="sc-field">
            <div class="sc-label-row">
              <label class="sc-label" for="sc-openai-base">${TEXT.endpointLabel}</label>
              <span class="sc-label-hint">${TEXT.endpointDefaultHint}</span>
            </div>
            <input id="sc-openai-base" class="sc-input settings-input" type="text" inputmode="url" autocomplete="off"
                   data-field="openAiBaseUrl" aria-label="${TEXT.endpointAria}">
            <p class="sc-field-hint">${TEXT.endpointHelp}</p>
          </div>

          <div class="sc-field">
            <label class="sc-label" for="sc-openai-model">${TEXT.modelLabel}</label>
            <input id="sc-openai-model" class="sc-input settings-input" type="text" autocomplete="off"
                   data-field="openAiModel" aria-label="${TEXT.modelAria}" placeholder="${TEXT.modelPlaceholder}">
            <div class="sc-chip-row" data-model-presets role="group" aria-label="常用语音模型预设"></div>
          </div>
        </div>

        <div class="sc-field">
          <label class="sc-label" for="sc-openai-voice">${TEXT.voiceLabel}</label>
          <input id="sc-openai-voice" class="sc-input settings-input" type="text" autocomplete="off"
                 data-field="openAiVoice" aria-label="${TEXT.voiceAria}" placeholder="${TEXT.voicePlaceholder}">
          <div class="sc-chip-row" data-voice-presets role="group" aria-label="常用音色预设"></div>
          <p class="sc-field-hint">${TEXT.voiceHelp}</p>
        </div>

        <div class="sc-field">
          <label class="sc-label" for="sc-key">${TEXT.keyLabel}</label>
          <div class="sc-key">
            <input id="sc-key" class="sc-input settings-input" type="password" autocomplete="new-password" data-field="apiKey"
                   aria-label="${TEXT.keyLabel}" aria-describedby="sc-key-state" placeholder="${TEXT.keyPlaceholderEmpty}">
            <button type="button" class="sc-btn sc-immediate" data-clear-key aria-label="${TEXT.clearKeyAria}">${TEXT.clearKey}</button>
          </div>
          <p class="sc-field-hint" id="sc-key-state" data-key-state></p>
        </div>
      </div>

      <div class="sc-subpanel" data-card="indextts" role="region" aria-labelledby="sc-indextts-heading" hidden>
        <h3 class="sc-visually-hidden" id="sc-indextts-heading">${TEXT.indexHeading}</h3>
        <div class="sc-field">
          <div class="sc-label-row">
            <label class="sc-label" for="sc-indextts-base">${TEXT.indexEndpointLabel}</label>
            <span class="sc-label-hint">${TEXT.indexDefaultHint}</span>
          </div>
          <input id="sc-indextts-base" class="sc-input settings-input" type="text" inputmode="url" autocomplete="off"
                 data-field="indexTtsBaseUrl" aria-label="${TEXT.indexEndpointAria}">
          <p class="sc-field-hint">${TEXT.indexHelp}</p>
        </div>

        <div class="sc-field sc-voice-library">
          <div class="sc-label-row sc-voice-header">
            <div class="sc-title-row">
              <label class="sc-label" for="sc-voice">${TEXT.voicesLabel}</label>
              <span class="sc-pill sc-pill--sm sc-num-pill" data-voice-count>0 / 32</span>
            </div>
            <button type="button" class="sc-btn sc-btn--sm sc-btn--danger-outline sc-immediate" data-delete-voice hidden>${TEXT.deleteCopy}</button>
          </div>
          <div class="sc-voice-proxy" aria-hidden="true">
            <select id="sc-voice" class="sc-input settings-input" data-voice-select tabindex="-1" aria-label="${TEXT.voicesAria}"></select>
          </div>
          <div class="sc-voice-empty" data-voice-empty hidden>
            <strong>${TEXT.voicesEmptyTitle}</strong>
            <span>${TEXT.voicesEmptyDesc}</span>
          </div>
          <div class="sc-voice-list" data-voice-list role="listbox" aria-label="${TEXT.voicesLabel}"></div>
          <div class="sc-delete-confirm" data-delete-confirm hidden role="group" aria-label="${TEXT.confirmTitle}">
            <p class="sc-delete-text" data-delete-text></p>
            <div class="sc-delete-actions">
              <button type="button" class="sc-btn sc-btn--sm" data-delete-cancel>${TEXT.cancel}</button>
              <button type="button" class="sc-btn sc-btn--sm sc-btn--danger sc-immediate" data-delete-confirm-btn>${TEXT.confirmDelete}</button>
            </div>
          </div>
        </div>

        <div class="sc-import-box">
          <div class="sc-label-row">
            <label class="sc-label" for="sc-voice-name">${TEXT.importTitle}</label>
            <span class="sc-pill sc-pill--sm" data-tone="accent">${TEXT.importImmediateBadge}</span>
          </div>
          <div class="sc-voice-row">
            <input id="sc-voice-name" class="sc-input settings-input" type="text" maxlength="80" autocomplete="off"
                   data-field="voiceName" aria-label="${TEXT.newVoiceLabel}" placeholder="${TEXT.newVoicePlaceholder}">
            <button type="button" class="sc-btn sc-immediate" data-import-voice>${TEXT.importButton}</button>
          </div>
          <p class="sc-field-hint">${TEXT.importHint}</p>
        </div>
      </div>
    </section>

    <details class="sc-advanced settings-advanced">
      <summary class="sc-advanced-summary">
        <span class="sc-advanced-title">${TEXT.advancedSummary}</span>
        <span class="sc-pill sc-pill--sm sc-advanced-meta" data-advanced-summary>1.0x · 80% · ${TEXT.summaryAutoOff}</span>
      </summary>
      <section class="sc-panel sc-advanced-panel" aria-labelledby="sc-play-heading">
        <h2 class="sc-visually-hidden" id="sc-play-heading">${TEXT.playbackHeading}</h2>

        <div class="sc-slider-grid">
          <div class="sc-field sc-slider-card">
            <div class="sc-label-row">
              <label class="sc-label" for="sc-rate">${TEXT.rateLabel}</label>
              <div class="sc-slider-badges">
                <span class="sc-slider-value" data-rate-value>1.0x</span>
                <button type="button" class="sc-chip sc-chip--mini" data-reset-rate>${TEXT.rateReset}</button>
              </div>
            </div>
            <div class="sc-slider-row">
              <input id="sc-rate" class="sc-range" type="range" min="0.5" max="2" step="0.1" data-field="rate" aria-label="${TEXT.rateLabel}">
            </div>
          </div>

          <div class="sc-field sc-slider-card">
            <div class="sc-label-row">
              <label class="sc-label" for="sc-volume">${TEXT.volumeLabel}</label>
              <span class="sc-slider-value" data-volume-value>100%</span>
            </div>
            <div class="sc-slider-row">
              <input id="sc-volume" class="sc-range" type="range" min="0" max="1" step="0.05" data-field="volume" aria-label="${TEXT.volumeLabel}">
            </div>
          </div>
        </div>

        <div class="sc-switch-list">
          <label class="sc-switch-row">
            <span class="sc-switch-copy">
              <span class="sc-switch-title">${TEXT.autoReadTitle}</span>
              <span class="sc-switch-description">${TEXT.autoReadDesc}</span>
            </span>
            <input class="sc-switch" type="checkbox" role="switch" data-field="autoReadEnabled" aria-label="${TEXT.autoReadTitle}">
          </label>
          <label class="sc-switch-row">
            <span class="sc-switch-copy">
              <span class="sc-switch-title">${TEXT.dndTitle}</span>
              <span class="sc-switch-description">${TEXT.dndDesc}</span>
            </span>
            <input class="sc-switch" type="checkbox" role="switch" data-field="doNotDisturb" aria-label="${TEXT.dndTitle}">
          </label>
        </div>

        <div class="sc-field sc-limit-field">
          <label class="sc-label" for="sc-limit">${TEXT.limitLabel}</label>
          <div class="sc-limit-row">
            <div class="sc-limit-input-wrap">
              <input id="sc-limit" class="sc-input sc-input--narrow settings-input" type="text" inputmode="numeric" autocomplete="off"
                     data-field="autoReadLimit" aria-label="${TEXT.limitAria}" aria-describedby="sc-limit-error sc-limit-hint">
              <span class="sc-limit-unit">${TEXT.limitUnit}</span>
            </div>
            <div class="sc-chip-row" data-limit-presets role="group" aria-label="常用字数上限"></div>
          </div>
          <p class="sc-field-error" id="sc-limit-error" data-limit-error role="alert"></p>
          <p class="sc-field-hint" id="sc-limit-hint" data-limit-hint>${TEXT.limitHint}</p>
        </div>
      </section>
    </details>

    <section class="sc-panel sc-footer-panel" aria-label="保存语音设置">
      <div class="sc-actions">
        <p class="sc-footer-note">${TEXT.immediateHint}</p>
        <button type="button" class="sc-btn sc-btn--primary" data-save>${TEXT.save}</button>
      </div>
    </section>

    <div class="sc-feedback" aria-live="polite" aria-atomic="true">
      <p class="sc-banner sc-banner--status sc-status" role="status" data-status></p>
      <p class="sc-banner sc-banner--error sc-error" role="alert" aria-live="assertive" data-error></p>
      <button type="button" class="sc-btn sc-btn--sm sc-retry" data-retry hidden>${TEXT.reload}</button>
    </div>
  </div>`;

function isRecord(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function isProvider(record) {
  return isRecord(record) && typeof record.id === "string" && typeof record.displayName === "string";
}

function isVoice(record) {
  return isRecord(record) && typeof record.id === "string" && typeof record.name === "string";
}

function normalizeSnapshot(value) {
  const candidate = isRecord(value) && isRecord(value.snapshot) ? value.snapshot : value;
  if (!isRecord(candidate)
      || typeof candidate.enabled !== "boolean"
      || !Array.isArray(candidate.providers) || !candidate.providers.every(isProvider)
      || typeof candidate.provider !== "string"
      || typeof candidate.isOpenAiCompatible !== "boolean"
      || typeof candidate.isIndexTts !== "boolean"
      || typeof candidate.openAiBaseUrl !== "string"
      || typeof candidate.openAiModel !== "string"
      || typeof candidate.openAiVoice !== "string"
      || typeof candidate.keyStateText !== "string"
      || typeof candidate.isKeySaved !== "boolean"
      || typeof candidate.indexTtsBaseUrl !== "string"
      || !Array.isArray(candidate.voices) || !candidate.voices.every(isVoice)
      || !(candidate.selectedVoiceId === null || typeof candidate.selectedVoiceId === "string")
      || typeof candidate.voiceName !== "string"
      || typeof candidate.voiceCount !== "number"
      || typeof candidate.voiceLimit !== "number"
      || typeof candidate.autoReadEnabled !== "boolean"
      || typeof candidate.doNotDisturb !== "boolean"
      || typeof candidate.autoReadLimit !== "number"
      || typeof candidate.rate !== "number"
      || typeof candidate.volume !== "number"
      || typeof candidate.isBusy !== "boolean"
      || typeof candidate.statusText !== "string"
      || typeof candidate.errorText !== "string") return null;

  return {
    enabled: candidate.enabled,
    providers: candidate.providers.map(provider => ({ ...provider })),
    provider: candidate.provider,
    isOpenAiCompatible: candidate.isOpenAiCompatible,
    isIndexTts: candidate.isIndexTts,
    openAiBaseUrl: candidate.openAiBaseUrl,
    openAiModel: candidate.openAiModel,
    openAiVoice: candidate.openAiVoice,
    keyStateText: candidate.keyStateText,
    isKeySaved: candidate.isKeySaved,
    indexTtsBaseUrl: candidate.indexTtsBaseUrl,
    voices: candidate.voices.map(voice => ({ ...voice })),
    selectedVoiceId: candidate.selectedVoiceId,
    voiceName: candidate.voiceName,
    voiceCount: candidate.voiceCount,
    voiceLimit: candidate.voiceLimit,
    autoReadEnabled: candidate.autoReadEnabled,
    doNotDisturb: candidate.doNotDisturb,
    autoReadLimit: candidate.autoReadLimit,
    rate: candidate.rate,
    volume: candidate.volume,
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

function clampRate(value) {
  const n = Number(value);
  if (!Number.isFinite(n)) return 1.0;
  return Math.min(2, Math.max(0.5, n));
}

function clampVolume(value) {
  const n = Number(value);
  if (!Number.isFinite(n)) return 1.0;
  return Math.min(1, Math.max(0, n));
}

function parseAutoReadLimit(raw) {
  const trimmed = String(raw ?? "").trim();
  if (!/^\d+$/.test(trimmed)) return null;
  const n = Number.parseInt(trimmed, 10);
  if (n < 1 || n > 300) return null;
  return n;
}

function formatRate(value) {
  return formatText(TEXT.summaryRate, { rate: clampRate(value).toFixed(1) });
}

function formatVolume(value) {
  return formatText(TEXT.summaryVolume, { volume: Math.round(clampVolume(value) * 100) });
}

function setInputValueIfUnfocused(input, value) {
  if (document.activeElement !== input && input.value !== value) {
    input.value = value;
  }
}

function syncSelectOptions(select, desiredOptions) {
  const same = select.options.length === desiredOptions.length
    && desiredOptions.every((item, index) => {
      const existing = select.options[index];
      return existing.value === item.value && existing.textContent === item.label;
    });
  if (same) return;
  select.replaceChildren();
  for (const item of desiredOptions) {
    const option = document.createElement("option");
    option.value = item.value;
    option.textContent = item.label;
    select.append(option);
  }
}

export async function mount(container, context) {
  const signal = context?.signal;
  const stylesheet = document.createElement("link");
  stylesheet.rel = "stylesheet";
  stylesheet.href = new URL("./speech.css", import.meta.url).href;
  stylesheet.dataset.settingsOwner = "speech";
  container.innerHTML = MARKUP;

  const advanced = container.querySelector(".sc-advanced");
  advanced.open = context?.state?.advancedOpen === true;

  let disposed = false;
  let mode = "loading";
  let snapshot = null;
  let localError = "";
  let styleError = "";
  let dirty = context?.state?.dirty === true;
  let retryCommand = null;
  let deleting = false;
  let draftQueue = Promise.resolve();

  const root = container.querySelector(".sc-page");
  const speechPill = container.querySelector("[data-speech-pill]");
  const speechPillText = container.querySelector("[data-speech-pill-text]");
  const dirtyBanner = container.querySelector("[data-dirty]");
  const status = container.querySelector("[data-status]");
  const error = container.querySelector("[data-error]");
  const retry = container.querySelector("[data-retry]");
  const heroVoiceValue = container.querySelector("[data-hero-voice]");
  const heroTransferText = container.querySelector("[data-hero-transfer]");
  const heroFeedback = container.querySelector("[data-hero-feedback]");

  const enabledSwitch = container.querySelector('[data-field="enabled"]');
  const providerSelect = container.querySelector("#sc-provider");
  const channelPill = container.querySelector("[data-channel-pill]");
  const channelNote = container.querySelector("[data-channel-note]");
  const openAiCard = container.querySelector('[data-card="openai"]');
  const indexTtsCard = container.querySelector('[data-card="indextts"]');

  const openAiBase = container.querySelector("#sc-openai-base");
  const openAiModel = container.querySelector("#sc-openai-model");
  const openAiVoice = container.querySelector("#sc-openai-voice");
  const modelPresetsContainer = container.querySelector("[data-model-presets]");
  const voicePresetsContainer = container.querySelector("[data-voice-presets]");
  const keyInput = container.querySelector("#sc-key");
  const keyState = container.querySelector("[data-key-state]");
  const clearKeyButton = container.querySelector("[data-clear-key]");

  const indexTtsBase = container.querySelector("#sc-indextts-base");
  const voiceCountPill = container.querySelector("[data-voice-count]");
  const voiceSelect = container.querySelector("[data-voice-select]");
  const voiceEmptyState = container.querySelector("[data-voice-empty]");
  const voiceList = container.querySelector("[data-voice-list]");
  const deleteVoiceButton = container.querySelector("[data-delete-voice]");
  const deleteConfirm = container.querySelector("[data-delete-confirm]");
  const deleteText = container.querySelector("[data-delete-text]");
  const deleteCancel = container.querySelector("[data-delete-cancel]");
  const deleteConfirmButton = container.querySelector("[data-delete-confirm-btn]");
  const voiceNameInput = container.querySelector("#sc-voice-name");
  const importVoiceButton = container.querySelector("[data-import-voice]");

  const advancedSummaryPill = container.querySelector("[data-advanced-summary]");
  const rateInput = container.querySelector("#sc-rate");
  const rateValue = container.querySelector("[data-rate-value]");
  const resetRateButton = container.querySelector("[data-reset-rate]");
  const volumeInput = container.querySelector("#sc-volume");
  const volumeValue = container.querySelector("[data-volume-value]");
  const autoReadSwitch = container.querySelector('[data-field="autoReadEnabled"]');
  const doNotDisturbSwitch = container.querySelector('[data-field="doNotDisturb"]');
  const limitInput = container.querySelector("#sc-limit");
  const limitError = container.querySelector("[data-limit-error]");
  const limitPresetsContainer = container.querySelector("[data-limit-presets]");

  const previewButton = container.querySelector("[data-preview]");
  const stopPreviewButton = container.querySelector("[data-stop-preview]");
  const saveButton = container.querySelector("[data-save]");

  function buildPresetChips() {
    modelPresetsContainer.replaceChildren();
    for (const model of OPENAI_MODEL_PRESETS) {
      const chip = document.createElement("button");
      chip.type = "button";
      chip.className = "sc-chip";
      chip.dataset.modelPreset = model;
      chip.textContent = model;
      chip.setAttribute("aria-pressed", "false");
      chip.addEventListener("click", () => {
        if (mode !== "ready") return;
        openAiModel.value = model;
        updatePresetHighlights();
        if (model !== snapshot?.openAiModel) {
          markDirty();
          enqueueDraft("openAiModel", model);
        }
        renderHeroSummary();
      });
      modelPresetsContainer.append(chip);
    }

    voicePresetsContainer.replaceChildren();
    for (const voice of OPENAI_VOICE_PRESETS) {
      const chip = document.createElement("button");
      chip.type = "button";
      chip.className = "sc-chip";
      chip.dataset.voicePreset = voice;
      chip.textContent = voice;
      chip.setAttribute("aria-pressed", "false");
      chip.addEventListener("click", () => {
        if (mode !== "ready") return;
        openAiVoice.value = voice;
        updatePresetHighlights();
        if (voice !== snapshot?.openAiVoice) {
          markDirty();
          enqueueDraft("openAiVoice", voice);
        }
        renderHeroSummary();
      });
      voicePresetsContainer.append(chip);
    }

    limitPresetsContainer.replaceChildren();
    for (const limit of AUTO_READ_LIMIT_PRESETS) {
      const chip = document.createElement("button");
      chip.type = "button";
      chip.className = "sc-chip";
      chip.dataset.limitPreset = String(limit);
      chip.textContent = `${limit} ${TEXT.limitUnit}`;
      chip.setAttribute("aria-pressed", "false");
      chip.addEventListener("click", () => {
        if (mode !== "ready") return;
        limitInput.value = String(limit);
        clearLimitError();
        updatePresetHighlights();
        if (limit !== snapshot?.autoReadLimit) {
          markDirty();
          enqueueDraft("autoReadLimit", limit);
        }
      });
      limitPresetsContainer.append(chip);
    }
  }

  function updatePresetHighlights() {
    const currentModel = openAiModel.value.trim().toLowerCase();
    for (const chip of modelPresetsContainer.querySelectorAll("[data-model-preset]")) {
      chip.setAttribute("aria-pressed", String(chip.dataset.modelPreset.toLowerCase() === currentModel));
    }
    const currentVoice = openAiVoice.value.trim().toLowerCase();
    for (const chip of voicePresetsContainer.querySelectorAll("[data-voice-preset]")) {
      chip.setAttribute("aria-pressed", String(chip.dataset.voicePreset.toLowerCase() === currentVoice));
    }
    const currentLimit = parseAutoReadLimit(limitInput.value);
    for (const chip of limitPresetsContainer.querySelectorAll("[data-limit-preset]")) {
      chip.setAttribute("aria-pressed", String(currentLimit !== null && Number(chip.dataset.limitPreset) === currentLimit));
    }
  }

  function clearLimitError() {
    limitInput.removeAttribute("aria-invalid");
    limitError.textContent = "";
  }

  function setLimitError(message) {
    limitInput.setAttribute("aria-invalid", "true");
    limitError.textContent = message;
  }

  function setMode(nextMode) {
    mode = nextMode;
    renderMode();
  }

  function renderMode() {
    root.dataset.state = mode;
    const interactive = mode === "ready";
    for (const control of container.querySelectorAll(
      "input, select, button[data-save], button[data-preview], button[data-stop-preview], button[data-clear-key], button[data-import-voice], button[data-delete-voice], button[data-delete-confirm-btn], button[data-delete-cancel], button[data-model-preset], button[data-voice-preset], button[data-limit-preset], button[data-reset-rate], button[data-voice-id]"
    )) {
      control.disabled = !interactive;
    }
    if (interactive && resetRateButton) {
      resetRateButton.disabled = Math.abs(Number(rateInput.value || 1) - 1) < 0.05;
    }
    // API Key 输入框永不因读取失败而禁用，保持只写可达。
    keyInput.disabled = mode === "busy";
    if (deleting) {
      deleteConfirmButton.disabled = false;
      deleteCancel.disabled = false;
    }
    retry.hidden = mode === "loading" || mode === "busy" || !(localError || (snapshot && snapshot.errorText));
    retry.textContent = retryCommand ? TEXT.retryChange : TEXT.reload;
    retry.disabled = mode === "loading" || mode === "busy";
  }

  function renderDirty() {
    dirtyBanner.hidden = !dirty;
    context?.onDirtyChanged?.(dirty);
  }

  function setHeroFeedback(text = "", tone = "neutral") {
    if (!heroFeedback) return;
    heroFeedback.textContent = text;
    heroFeedback.dataset.tone = tone;
    heroFeedback.hidden = !text;
  }

  function renderHeroSummary() {
    if (!snapshot || !heroVoiceValue || !heroTransferText) return;
    if (snapshot.isIndexTts) {
      const selectedVoice = snapshot.voices.find(v => v.id === (voiceSelect.value || snapshot.selectedVoiceId));
      heroVoiceValue.textContent = selectedVoice
        ? `IndexTTS · ${selectedVoice.name}`
        : `IndexTTS · ${TEXT.heroVoiceUnset}`;
      heroTransferText.textContent = TEXT.heroTransferIndexTts;
      return;
    }

    const voice = (openAiVoice.value || snapshot.openAiVoice || "").trim() || "未填写";
    const model = (openAiModel.value || snapshot.openAiModel || "").trim();
    heroVoiceValue.textContent = model ? `OpenAI 兼容 · ${voice}（${model}）` : `OpenAI 兼容 · ${voice}`;
    heroTransferText.textContent = TEXT.heroTransferOpenAi;
  }

  function renderHeaderBadges() {
    if (!snapshot) return;
    if (!snapshot.enabled) {
      speechPill.dataset.tone = "neutral";
      speechPillText.textContent = TEXT.stateOff;
    } else if (snapshot.autoReadEnabled) {
      speechPill.dataset.tone = "ok";
      speechPillText.textContent = TEXT.stateOnAuto;
    } else {
      speechPill.dataset.tone = "ok";
      speechPillText.textContent = TEXT.stateOnManual;
    }

    const rateText = formatRate(snapshot.rate);
    const volText = formatVolume(snapshot.volume);
    const autoText = snapshot.autoReadEnabled
      ? formatText(TEXT.summaryAutoOn, { limit: snapshot.autoReadLimit })
      : TEXT.summaryAutoOff;
    advancedSummaryPill.textContent = `${rateText} · ${volText} · ${autoText}`;
  }

  function renderProviderCards() {
    if (!snapshot) return;
    openAiCard.hidden = !snapshot.isOpenAiCompatible;
    indexTtsCard.hidden = !snapshot.isIndexTts;
    channelPill.textContent = snapshot.isIndexTts ? TEXT.channelPillIndexTts : TEXT.channelPillOpenAi;
    channelPill.dataset.tone = "neutral";
    channelNote.textContent = snapshot.isIndexTts ? TEXT.providerNoteIndexTts : TEXT.providerNoteOpenAi;
  }

  function renderVoices() {
    if (!snapshot) return;
    const previous = voiceSelect.value;
    voiceCountPill.textContent = `${snapshot.voiceCount} / ${snapshot.voiceLimit}`;

    syncSelectOptions(voiceSelect, [
      { value: "", label: TEXT.noVoiceOption },
      ...snapshot.voices.map(voice => ({ value: voice.id, label: voice.name })),
    ]);

    const selected = snapshot.voices.some(v => v.id === snapshot.selectedVoiceId) ? snapshot.selectedVoiceId : "";
    if (voiceSelect.value !== selected) {
      voiceSelect.value = selected;
      voiceSelect.dispatchEvent(new Event("change"));
    }
    if (selected !== previous && deleting) exitDeleteConfirm();
    deleteVoiceButton.hidden = selected === "";
    deleteVoiceButton.disabled = mode !== "ready";

    voiceEmptyState.hidden = snapshot.voices.length > 0;
    voiceList.hidden = snapshot.voices.length === 0;
    voiceList.replaceChildren();
    for (const voice of snapshot.voices) {
      const item = document.createElement("button");
      item.type = "button";
      item.className = "sc-voice-item";
      item.setAttribute("role", "option");
      item.dataset.voiceId = voice.id;
      const isSelected = voice.id === selected;
      item.setAttribute("aria-selected", String(isSelected));
      item.disabled = mode !== "ready";

      const dot = document.createElement("span");
      dot.className = "sc-voice-radio";
      dot.setAttribute("aria-hidden", "true");

      const name = document.createElement("span");
      name.className = "sc-voice-name";
      name.textContent = voice.name;

      item.append(dot, name);
      if (isSelected) {
        const badge = document.createElement("span");
        badge.className = "sc-pill sc-pill--sm";
        badge.dataset.tone = "accent";
        badge.textContent = TEXT.voiceActiveTag;
        item.append(badge);
      }

      item.addEventListener("click", () => {
        if (mode !== "ready" || voice.id === snapshot?.selectedVoiceId) return;
        markDirty();
        if (deleting) exitDeleteConfirm();
        enqueueDraftCommand("speech.selectVoice", { voiceId: voice.id });
      });

      voiceList.append(item);
    }
  }

  function renderSnapshot() {
    if (!snapshot) return;
    status.textContent = ownerFeedback(snapshot.statusText);
    error.textContent = localError || ownerFeedback(snapshot.errorText) || styleError;

    syncSelectOptions(
      providerSelect,
      snapshot.providers.map(provider => ({
        value: provider.id,
        label: providerDisplayLabel(provider),
      }))
    );
    if (providerSelect.value !== snapshot.provider) {
      providerSelect.value = snapshot.provider;
      providerSelect.dispatchEvent(new Event("change"));
    }

    setInputValueIfUnfocused(openAiBase, snapshot.openAiBaseUrl);
    setInputValueIfUnfocused(openAiModel, snapshot.openAiModel);
    setInputValueIfUnfocused(openAiVoice, snapshot.openAiVoice);
    keyState.textContent = snapshot.isKeySaved ? TEXT.keySaved : TEXT.keyNotSaved;
    keyInput.placeholder = snapshot.isKeySaved ? TEXT.keyPlaceholderSaved : TEXT.keyPlaceholderEmpty;

    setInputValueIfUnfocused(indexTtsBase, snapshot.indexTtsBaseUrl);
    renderVoices();
    setInputValueIfUnfocused(voiceNameInput, snapshot.voiceName);

    const rate = clampRate(snapshot.rate);
    rateInput.value = String(rate);
    rateValue.textContent = formatRate(rate);
    resetRateButton.disabled = mode !== "ready" || Math.abs(rate - 1) < 0.05;

    const volume = clampVolume(snapshot.volume);
    volumeInput.value = String(volume);
    volumeValue.textContent = formatVolume(volume);

    enabledSwitch.checked = snapshot.enabled;
    autoReadSwitch.checked = snapshot.autoReadEnabled;
    doNotDisturbSwitch.checked = snapshot.doNotDisturb;

    if (document.activeElement !== limitInput && limitError.textContent === "") {
      limitInput.value = String(snapshot.autoReadLimit);
    }

    updatePresetHighlights();
    renderHeaderBadges();
    renderProviderCards();
    renderHeroSummary();
  }

  function renderDeleteConfirm() {
    if (!snapshot || !deleting) return;
    const voice = snapshot.voices.find(v => v.id === snapshot.selectedVoiceId);
    if (!voice) {
      exitDeleteConfirm();
      return;
    }
    deleteText.textContent = formatText(TEXT.deletePrompt, { name: voice.name });
    deleteVoiceButton.hidden = true;
    deleteConfirm.hidden = false;
  }

  function enterDeleteConfirm() {
    if (mode !== "ready" || !snapshot || !snapshot.selectedVoiceId) return;
    deleting = true;
    renderDeleteConfirm();
  }

  function exitDeleteConfirm() {
    deleting = false;
    deleteConfirm.hidden = true;
    deleteVoiceButton.hidden = !snapshot || snapshot.selectedVoiceId === "";
  }

  function presentFailure(message, command = null) {
    localError = message;
    retryCommand = command;
    if (snapshot) renderSnapshot();
    else error.textContent = message;
    setMode("ready");
  }

  async function readAuthoritativeSnapshot() {
    const result = await context.request("speech.get");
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
    if (deleting) exitDeleteConfirm();
    try {
      const current = await readAuthoritativeSnapshot();
      if (disposed) return;
      snapshot = current;
      renderSnapshot();
      renderDirty();
      setMode("ready");
    } catch {
      if (disposed) return;
      localError = TEXT.loadFailed;
      retryCommand = null;
      if (providerSelect.options.length === 1 && providerSelect.options[0].value === "") {
        providerSelect.options[0].textContent = "未能读取通道";
        providerSelect.dispatchEvent(new Event("change"));
      }
      if (snapshot) renderSnapshot();
      else error.textContent = localError;
      setMode("read-error");
    }
  }

  // 在执行保存 / 试听 / 导入前冲刷尚未失去焦点的文本输入，确保最新草稿先抵达后端。
  async function flushPendingInputsBeforeAction() {
    if (!snapshot) return true;
    if (limitInput.value !== String(snapshot.autoReadLimit)) {
      const parsed = parseAutoReadLimit(limitInput.value);
      if (parsed === null) {
        setLimitError(TEXT.limitInvalid);
        limitInput.focus({ preventScroll: true });
        return false;
      }
      clearLimitError();
      await applyDraftCommand("speech.setDraft", { field: "autoReadLimit", value: parsed });
    }
    const textDrafts = [
      ["openAiBaseUrl", openAiBase.value, snapshot.openAiBaseUrl],
      ["openAiModel", openAiModel.value, snapshot.openAiModel],
      ["openAiVoice", openAiVoice.value, snapshot.openAiVoice],
      ["indexTtsBaseUrl", indexTtsBase.value, snapshot.indexTtsBaseUrl],
      ["voiceName", voiceNameInput.value, snapshot.voiceName],
    ];
    for (const [field, currentValue, knownValue] of textDrafts) {
      if (currentValue !== knownValue) {
        await applyDraftCommand("speech.setDraft", { field, value: currentValue });
      }
    }
    return true;
  }

  async function sendCommand(type, payload = {}) {
    if (disposed || mode !== "ready") return;
    if (type === "speech.save") {
      const parsed = parseAutoReadLimit(limitInput.value);
      if (parsed === null) {
        advanced.open = true;
        setLimitError(TEXT.limitInvalid);
        limitInput.focus({ preventScroll: true });
        return;
      }
    }

    setMode("busy");
    localError = "";
    retryCommand = null;
    const isAudition = type === "speech.preview" || type === "speech.stopPreview";
    if (type === "speech.preview") setHeroFeedback(TEXT.heroPreviewBusy, "neutral");
    else if (!isAudition) setHeroFeedback("");
    await draftQueue;
    if (type === "speech.save" || type === "speech.preview" || type === "speech.importVoice") {
      await flushPendingInputsBeforeAction();
    }
    if (disposed) return;

    const previousSnapshot = snapshot;
    try {
      const result = await context.request(type, payload);
      const updated = normalizeSnapshot(result);
      if (!updated) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      if (disposed) return;
      snapshot = updated;
      if (type === "speech.save") dirty = false;
      if (type === "speech.clearKey") keyInput.value = "";
      renderSnapshot();
      renderDirty();
      if (isAudition) {
        const notice = ownerFeedback(updated.errorText || updated.statusText);
        setHeroFeedback(notice, updated.errorText ? "danger" : "ok");
      }
      setMode("ready");
    } catch (caught) {
      if (disposed) return;
      const message = TEXT.notCompleted;
      const failedSnapshot = normalizeSnapshot(caught?.details);
      if (failedSnapshot) {
        snapshot = failedSnapshot;
        renderSnapshot();
        renderDirty();
        const err = failedSnapshot.errorText || message;
        if (isAudition) setHeroFeedback(ownerFeedback(err), "danger");
        presentFailure(err, { type, payload });
        return;
      }
      snapshot = previousSnapshot;
      if (snapshot) renderSnapshot();
      else error.textContent = message;
      if (isAudition) setHeroFeedback(message, "danger");
      setMode("ready");
    }
  }

  function markDirty() {
    if (!dirty) {
      dirty = true;
      renderDirty();
    }
  }

  async function applyDraftCommand(type, payload = {}) {
    if (disposed) return;
    localError = "";
    try {
      const result = await context.request(type, payload);
      const updated = normalizeSnapshot(result);
      if (!updated) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      if (disposed) return;
      snapshot = updated;
      renderSnapshot();
      renderDirty();
    } catch (caught) {
      if (disposed) return;
      const failedSnapshot = normalizeSnapshot(caught?.details);
      if (failedSnapshot) {
        snapshot = failedSnapshot;
        renderSnapshot();
        renderDirty();
        localError = ownerFeedback(failedSnapshot.errorText || "");
        error.textContent = localError || ownerFeedback(snapshot.errorText);
      } else {
        error.textContent = TEXT.notCompleted;
      }
    }
  }

  function enqueueDraftCommand(type, payload = {}) {
    draftQueue = draftQueue.then(() => applyDraftCommand(type, payload));
    return draftQueue;
  }

  function enqueueDraft(field, value) {
    return enqueueDraftCommand("speech.setDraft", { field, value });
  }

  buildPresetChips();
  renderDirty();

  providerSelect.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = providerSelect.value;
    if (value !== snapshot?.provider) {
      markDirty();
      enqueueDraft("provider", value);
    }
  });

  openAiBase.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = openAiBase.value;
    if (value !== snapshot?.openAiBaseUrl) {
      markDirty();
      enqueueDraft("openAiBaseUrl", value);
    }
  });

  openAiModel.addEventListener("input", () => {
    updatePresetHighlights();
    renderHeroSummary();
  });
  openAiModel.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = openAiModel.value;
    if (value !== snapshot?.openAiModel) {
      markDirty();
      enqueueDraft("openAiModel", value);
    }
  });

  openAiVoice.addEventListener("input", () => {
    updatePresetHighlights();
    renderHeroSummary();
  });
  openAiVoice.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = openAiVoice.value;
    if (value !== snapshot?.openAiVoice) {
      markDirty();
      enqueueDraft("openAiVoice", value);
    }
  });

  // 密钥只写不读：输入即提交到后端待写入区，值永不存入页面快照或 DOM。
  keyInput.addEventListener("input", () => {
    if (mode !== "ready") return;
    markDirty();
    enqueueDraft("apiKey", keyInput.value);
  });

  clearKeyButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("speech.clearKey", {});
  });

  indexTtsBase.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = indexTtsBase.value;
    if (value !== snapshot?.indexTtsBaseUrl) {
      markDirty();
      enqueueDraft("indexTtsBaseUrl", value);
    }
  });

  voiceSelect.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = voiceSelect.value;
    if (value === snapshot?.selectedVoiceId) return;
    if (value === "") {
      deleteVoiceButton.hidden = true;
      if (deleting) exitDeleteConfirm();
      return;
    }
    markDirty();
    if (deleting) exitDeleteConfirm();
    enqueueDraftCommand("speech.selectVoice", { voiceId: value });
  });

  deleteVoiceButton.addEventListener("click", () => {
    if (mode !== "ready" || !snapshot?.selectedVoiceId) return;
    enterDeleteConfirm();
  });

  deleteCancel.addEventListener("click", () => {
    if (mode !== "ready") return;
    exitDeleteConfirm();
  });

  deleteConfirmButton.addEventListener("click", () => {
    if (!snapshot?.selectedVoiceId) return;
    const voiceId = snapshot.selectedVoiceId;
    deleting = false;
    deleteConfirm.hidden = true;
    void sendCommand("speech.deleteVoice", { voiceId });
  });

  voiceNameInput.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = voiceNameInput.value;
    if (value !== snapshot?.voiceName) {
      markDirty();
      enqueueDraft("voiceName", value);
    }
  });

  importVoiceButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("speech.importVoice", {});
  });

  enabledSwitch.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = enabledSwitch.checked;
    if (value !== snapshot?.enabled) {
      markDirty();
      enqueueDraft("enabled", value);
    }
  });

  autoReadSwitch.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = autoReadSwitch.checked;
    if (value !== snapshot?.autoReadEnabled) {
      markDirty();
      enqueueDraft("autoReadEnabled", value);
    }
  });

  doNotDisturbSwitch.addEventListener("change", () => {
    if (mode !== "ready") return;
    const value = doNotDisturbSwitch.checked;
    if (value !== snapshot?.doNotDisturb) {
      markDirty();
      enqueueDraft("doNotDisturb", value);
    }
  });

  rateInput.addEventListener("input", () => {
    if (mode !== "ready") return;
    const value = Number(rateInput.value);
    rateValue.textContent = formatRate(value);
    resetRateButton.disabled = Math.abs(value - 1) < 0.05;
    markDirty();
    enqueueDraft("rate", value);
  });

  resetRateButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    rateInput.value = "1";
    rateValue.textContent = formatRate(1);
    resetRateButton.disabled = true;
    if (snapshot && Math.abs(snapshot.rate - 1) >= 0.05) {
      markDirty();
      enqueueDraft("rate", 1);
    }
  });

  volumeInput.addEventListener("input", () => {
    if (mode !== "ready") return;
    const value = Number(volumeInput.value);
    volumeValue.textContent = formatVolume(value);
    markDirty();
    enqueueDraft("volume", value);
  });

  limitInput.addEventListener("input", () => {
    const parsed = parseAutoReadLimit(limitInput.value);
    if (parsed !== null) {
      clearLimitError();
    }
    updatePresetHighlights();
  });

  limitInput.addEventListener("change", () => {
    if (mode !== "ready") return;
    const parsed = parseAutoReadLimit(limitInput.value);
    if (parsed === null) {
      setLimitError(TEXT.limitInvalid);
      return;
    }
    clearLimitError();
    limitInput.value = String(parsed);
    updatePresetHighlights();
    if (parsed !== snapshot?.autoReadLimit) {
      markDirty();
      enqueueDraft("autoReadLimit", parsed);
    }
  });

  previewButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("speech.preview", {});
  });

  stopPreviewButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("speech.stopPreview", {});
  });

  saveButton.addEventListener("click", () => {
    if (mode !== "ready") return;
    void sendCommand("speech.save", {});
  });

  retry.addEventListener("click", () => {
    if (mode === "busy" || mode === "loading") return;
    if (retryCommand) void sendCommand(retryCommand.type, retryCommand.payload);
    else void refreshSnapshot();
  });

  const unsubscribeTheme = typeof context?.onThemeChanged === "function"
    ? context.onThemeChanged(() => { if (!disposed && mode === "ready") void refreshSnapshot(); })
    : () => {};

  function getState() {
    const parsedLimit = parseAutoReadLimit(limitInput.value);
    return {
      dirty,
      advancedOpen: advanced.open,
      // 注意：apiKey 不进入页面状态快照，避免凭据被临时缓存在内存态。
      draft: {
        enabled: enabledSwitch.checked,
        provider: providerSelect.value,
        openAiBaseUrl: openAiBase.value,
        openAiModel: openAiModel.value,
        openAiVoice: openAiVoice.value,
        indexTtsBaseUrl: indexTtsBase.value,
        voiceName: voiceNameInput.value,
        autoReadEnabled: autoReadSwitch.checked,
        doNotDisturb: doNotDisturbSwitch.checked,
        autoReadLimit: parsedLimit ?? limitInput.value,
        rate: Number(rateInput.value),
        volume: Number(volumeInput.value),
      },
    };
  }

  const dispose = () => {
    if (disposed) return;
    disposed = true;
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
    styleError = TEXT.styleFailed;
    error.textContent = styleError;
  }
  void refreshSnapshot(true);
  return dispose;
}
