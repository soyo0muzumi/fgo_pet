const SCALE_META = new Map([
  [0.5, { text: "50%", label: "精致小巧" }],
  [0.6, { text: "60%", label: "标准推荐" }],
  [0.75, { text: "75%", label: "更大清晰" }],
]);

const THEME_LABELS = new Map([
  ["System", "跟随系统"],
  ["FgoLight", "暖纸浅色"],
  ["FgoDark", "夜色纸面"],
]);

const ICONS = {
  sparkles: `<svg class="pf-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M11.017 2.814a1 1 0 0 1 1.966 0l1.051 5.558a2 2 0 0 0 1.594 1.594l5.558 1.051a1 1 0 0 1 0 1.966l-5.558 1.051a2 2 0 0 0-1.594 1.594l-1.051 5.558a1 1 0 0 1-1.966 0l-1.051-5.558a2 2 0 0 0-1.594-1.594l-5.558-1.051a1 1 0 0 1 0-1.966l5.558-1.051a2 2 0 0 0 1.594-1.594z"/><path d="M20 2v4"/><path d="M22 4h-4"/></svg>`,
  userRound: `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><circle cx="12" cy="8" r="4.2"/><path d="M4.5 20a7.5 7.5 0 0 1 15 0"/></svg>`,
  arrowRight: `<svg class="pf-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M5 12h14"/><path d="m13 6 6 6-6 6"/></svg>`,
  rotateCcw: `<svg class="pf-icon" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M3 12a9 9 0 1 0 3-6.7L3 8"/><path d="M3 3v5h5"/></svg>`,
};

function isRecord(value) {
  return Boolean(value) && typeof value === "object" && !Array.isArray(value);
}

function unwrapSnapshot(value) {
  const candidate = isRecord(value) && isRecord(value.snapshot) ? value.snapshot : value;
  if (!isRecord(candidate)) return null;
  return candidate;
}

function formatScaleText(value) {
  const number = Number(value);
  for (const [candidate, meta] of SCALE_META.entries()) {
    if (Math.abs(number - candidate) < 0.001) return meta.text;
  }
  return Number.isFinite(number) ? `${Math.round(number * 100)}%` : "50%";
}

function scaleKey(value) {
  const number = Number(value);
  for (const candidate of SCALE_META.keys()) {
    if (Math.abs(number - candidate) < 0.001) return String(candidate);
  }
  return "0.5";
}

function friendlyErrorText(error, fallback) {
  const message = typeof error?.message === "string" ? error.message.trim() : "";
  if (!message) return fallback;
  if (/^[A-Z0-9_]+$/.test(message)) return fallback;
  return message;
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

function buildMarkup(overview) {
  return `
    <div class="pref-page settings-page-body" data-state="loading">
      <header class="pf-header">
        <p class="pf-lead">管理当前桌面陪伴的角色、立绘显示大小与置顶交互方式；各项调整会立即应用到桌面。</p>
        <div class="pf-header-meta">
          <span class="pf-pill" data-state-pill data-tone="neutral">
            <span class="pf-dot" aria-hidden="true"></span>
            <span data-state-pill-text>正在读取…</span>
          </span>
          <span class="pf-pill pf-pill--sm" data-tone="accent">${ICONS.sparkles}<span>即时生效</span></span>
        </div>
      </header>

      <section class="pf-error-box" data-error-box hidden>
        <p class="pf-error-text" data-error role="alert"></p>
        <button class="pf-btn pf-btn--sm" type="button" data-retry hidden>重试</button>
      </section>

      <section class="pf-panel" aria-labelledby="pf-role-heading">
        <div class="pf-panel-head">
          <div class="pf-panel-heading">
            <h2 class="pf-panel-title" id="pf-role-heading">当前陪伴角色</h2>
            <p class="pf-panel-sub">切换角色、导入新角色包或修改专属称呼请前往「角色包」页面。</p>
          </div>
          <span class="pf-pill pf-pill--sm" data-role-badge data-tone="neutral">未选择</span>
        </div>

        <div class="pf-role-card" data-has-role="false">
          <div class="pf-avatar" data-role-avatar>
            <img data-role-image alt="" hidden>
            <div class="pref-avatar-fallback" data-role-fallback>
              ${ICONS.userRound}
              <span>暂无立绘</span>
            </div>
          </div>
          <div class="pf-role-body">
            <div class="pf-role-name-row">
              <p class="pf-role-name" data-role-name>尚未选择桌面角色</p>
            </div>
            <p class="pf-role-help" data-role-help>前往「角色包」选择已导入的角色后，桌面即可展示立绘并开始日常陪伴。</p>
            <div class="pf-role-actions">
              <button class="pf-btn pf-btn--primary" type="button" data-role-change>
                <span data-role-cta-text>选择角色</span>
                ${ICONS.arrowRight}
              </button>
            </div>
            <div class="pf-migration-note" id="pref-role-migration" data-role-migration hidden>
              请在左侧导航进入「桌宠 → 角色包」切换桌面角色、更换立绘服装或导入新的 \`.fgopetpack\` 角色包。
            </div>
          </div>
        </div>
      </section>

      <section class="pf-panel" aria-labelledby="pf-scale-heading">
        <div class="pf-panel-head">
          <div class="pf-panel-heading">
            <h2 class="pf-panel-title" id="pf-scale-heading">立绘缩放</h2>
            <p class="pf-panel-sub">控制角色立绘在桌面的默认展示比例，随时可按窗口和屏幕分辨率切换。</p>
          </div>
          <span class="pf-pill pf-pill--sm" data-scale-badge data-tone="accent">当前 · 50%</span>
        </div>

        <div class="pf-scale-control">
          <div class="pf-scale-ruler" data-scale-preview data-scale="0.5" aria-hidden="true">
            <div class="pf-scale-rail"><div class="pf-scale-fill"></div></div>
            <button type="button" class="pf-scale-stop" tabindex="-1" data-scale-stop="0.5"><span class="pf-stop-dot pf-stop-dot--sm"></span></button>
            <button type="button" class="pf-scale-stop" tabindex="-1" data-scale-stop="0.6"><span class="pf-stop-dot pf-stop-dot--md"></span></button>
            <button type="button" class="pf-scale-stop" tabindex="-1" data-scale-stop="0.75"><span class="pf-stop-dot pf-stop-dot--lg"></span></button>
          </div>

          <div class="pref-scale-options" role="radiogroup" aria-labelledby="pf-scale-heading">
            <label class="pref-scale-choice" data-scale-choice="0.5">
              <input type="radio" name="pref-scale" value="0.5" data-field="scale">
              <span>50%</span>
              <small>精致小巧</small>
            </label>
            <label class="pref-scale-choice" data-scale-choice="0.6">
              <input type="radio" name="pref-scale" value="0.6" data-field="scale">
              <span>60%</span>
              <small>标准推荐</small>
            </label>
            <label class="pref-scale-choice" data-scale-choice="0.75">
              <input type="radio" name="pref-scale" value="0.75" data-field="scale">
              <span>75%</span>
              <small>更大清晰</small>
            </label>
          </div>
        </div>
      </section>

      <section class="pf-panel" aria-labelledby="pf-presence-heading">
        <div class="pf-panel-head">
          <div class="pf-panel-heading">
            <h2 class="pf-panel-title" id="pf-presence-heading">桌面陪伴行为</h2>
            <p class="pf-panel-sub">调整立绘窗口层级与闲置收起方式，兼顾随时互动与屏幕留白。</p>
          </div>
        </div>

        <div class="pf-switch-list">
          <label class="pf-switch-row">
            <span class="pf-switch-copy">
              <span class="pf-switch-title">始终置顶显示</span>
              <span class="pf-switch-desc">让角色停留在其他应用窗口上方，方便随时点击对话或拖拽摆放。</span>
            </span>
            <input class="pf-switch" type="checkbox" role="switch" data-field="topmost" aria-label="始终置顶显示">
          </label>
          <label class="pf-switch-row">
            <span class="pf-switch-copy">
              <span class="pf-switch-title">闲置时自动收起快捷面板</span>
              <span class="pf-switch-desc">鼠标离开桌面立绘并保持闲置时，自动收起展开栏以减少遮挡。</span>
            </span>
            <input class="pf-switch" type="checkbox" role="switch" data-field="autoCollapseExpandedPanel" aria-label="闲置时自动收起快捷面板">
          </label>
        </div>
      </section>

      <details class="companion-more settings-advanced">
        <summary>
          <span class="pf-more-title">更多偏好</span>
          <span class="pf-more-summary-hint" data-more-summary>恢复默认外观</span>
        </summary>
        <div class="pf-more-body">
          <div class="pf-theme-group" data-theme-section ${overview ? "hidden" : ""}>
            <div class="pf-theme-head">
              <span class="pf-sub-label">界面配色</span>
              <span class="pf-pill pf-pill--sm" data-theme-status>跟随系统</span>
            </div>
            <p class="pf-panel-sub">选择设置页与桌面浮动面板的纸面配色，也可前往「界面主题」页调整。</p>
            <div class="pf-theme-grid" role="radiogroup" aria-label="界面配色">
              <label class="pref-theme-choice" data-theme-choice="System">
                <input type="radio" name="pref-theme" value="System">
                <span class="pf-theme-swatch pf-theme-swatch--system" aria-hidden="true">
                  <span class="pf-swatch-rail"></span>
                  <span class="pf-swatch-canvas">
                    <span class="pf-swatch-bar"></span>
                    <span class="pf-swatch-line"></span>
                  </span>
                </span>
                <span class="pf-theme-name">跟随系统</span>
                <span class="pf-theme-desc">随 Windows 浅色/深色自动切换</span>
              </label>

              <label class="pref-theme-choice" data-theme-choice="FgoLight">
                <input type="radio" name="pref-theme" value="FgoLight">
                <span class="pf-theme-swatch pf-theme-swatch--light" aria-hidden="true">
                  <span class="pf-swatch-rail"></span>
                  <span class="pf-swatch-canvas">
                    <span class="pf-swatch-bar"></span>
                    <span class="pf-swatch-line"></span>
                  </span>
                </span>
                <span class="pf-theme-name">暖纸浅色</span>
                <span class="pf-theme-desc">柔和暖白底色与淡粉点缀</span>
              </label>

              <label class="pref-theme-choice" data-theme-choice="FgoDark">
                <input type="radio" name="pref-theme" value="FgoDark">
                <span class="pf-theme-swatch pf-theme-swatch--dark" aria-hidden="true">
                  <span class="pf-swatch-rail"></span>
                  <span class="pf-swatch-canvas">
                    <span class="pf-swatch-bar"></span>
                    <span class="pf-swatch-line"></span>
                  </span>
                </span>
                <span class="pf-theme-name">夜色纸面</span>
                <span class="pf-theme-desc">深灰柔光纸面，夜间更护眼</span>
              </label>
            </div>
          </div>

          <div class="pf-reset-row">
            <div class="pf-reset-copy">
              <span class="pf-reset-title">恢复默认个性化设置</span>
              <span class="pf-reset-desc">将立绘缩放、始终置顶与闲置收起恢复为默认设置，不影响已导入角色和对话记忆。</span>
            </div>
            <button class="pf-btn pf-btn--sm" type="button" data-reset>
              ${ICONS.rotateCcw}
              <span>恢复默认</span>
            </button>
          </div>
        </div>
      </details>

      <p class="pf-status-bar" data-status role="status" aria-live="polite"></p>
    </div>`;
}

export async function mount(container, context) {
  const signal = context?.signal;
  const overview = Boolean(context?.overview);

  const stylesheet = document.createElement("link");
  stylesheet.rel = "stylesheet";
  stylesheet.href = new URL("personalization.css", import.meta.url).href;

  let disposed = false;
  let authoritativeSnapshot = null;
  let mode = "loading";
  let pendingAction = null;
  let writeQueue = Promise.resolve();
  let unsubscribeTheme = () => {};

  container.innerHTML = buildMarkup(overview);

  const root = container.querySelector(".pref-page");
  const statePill = container.querySelector("[data-state-pill]");
  const statePillText = container.querySelector("[data-state-pill-text]");
  const errorBox = container.querySelector("[data-error-box]");
  const errorNode = container.querySelector("[data-error]");
  const retryButton = container.querySelector("[data-retry]");
  const statusNode = container.querySelector("[data-status]");

  const roleCard = container.querySelector(".pf-role-card");
  const roleBadge = container.querySelector("[data-role-badge]");
  const roleImage = container.querySelector("[data-role-image]");
  const roleFallback = container.querySelector("[data-role-fallback]");
  const roleName = container.querySelector("[data-role-name]");
  const roleHelp = container.querySelector("[data-role-help]");
  const roleChangeButton = container.querySelector("[data-role-change]");
  const roleCtaText = container.querySelector("[data-role-cta-text]");
  const roleMigration = container.querySelector("[data-role-migration]");

  const scaleBadge = container.querySelector("[data-scale-badge]");
  const scalePreview = container.querySelector("[data-scale-preview]");
  const scaleStops = Array.from(container.querySelectorAll(".pf-scale-stop"));
  const scaleChoices = Array.from(container.querySelectorAll(".pref-scale-choice"));
  const scaleInputs = Array.from(container.querySelectorAll("input[data-field='scale']"));
  const topmostInput = container.querySelector("input[data-field='topmost']");
  const autoCollapseInput = container.querySelector("input[data-field='autoCollapseExpandedPanel']");

  const moreDetails = container.querySelector(".companion-more");
  const moreSummaryHint = container.querySelector("[data-more-summary]");
  const themeStatusNode = container.querySelector("[data-theme-status]");
  const themeInputs = Array.from(container.querySelectorAll("input[name='pref-theme']"));
  const resetButton = container.querySelector("[data-reset]");

  if (context?.state?.moreOpen === true) {
    moreDetails.open = true;
  }

  function applyStatePill() {
    if (mode === "loading") {
      statePill.dataset.tone = "neutral";
      statePillText.textContent = "正在读取…";
    } else if (mode === "busy") {
      statePill.dataset.tone = "accent";
      statePillText.textContent = "正在应用…";
    } else if (mode === "read-error") {
      statePill.dataset.tone = "danger";
      statePillText.textContent = "读取失败";
    } else {
      statePill.dataset.tone = "ok";
      statePillText.textContent = "已同步桌面";
    }
  }

  function applyInteractivity() {
    const locked = mode !== "ready";
    const controlsLocked = mode === "loading" || mode === "read-error" || mode === "busy";
    root.dataset.state = mode;
    root.setAttribute("aria-busy", String(mode === "loading" || mode === "busy"));
    for (const stop of scaleStops) stop.disabled = controlsLocked;
    for (const input of scaleInputs) input.disabled = controlsLocked;
    topmostInput.disabled = controlsLocked;
    autoCollapseInput.disabled = controlsLocked;
    for (const input of themeInputs) input.disabled = controlsLocked;
    resetButton.disabled = locked;
    roleChangeButton.disabled = mode === "loading" || mode === "busy";
    applyStatePill();
  }

  function applyFeedback(statusText, errorText, showRetry) {
    const status = typeof statusText === "string" ? statusText.trim() : "";
    const error = typeof errorText === "string" ? errorText.trim() : "";
    statusNode.textContent = status;
    errorNode.textContent = error;
    retryButton.hidden = !showRetry;
    errorBox.hidden = !error && !showRetry;
  }

  function renderRole(currentRole) {
    const hasRole = Boolean(currentRole && typeof currentRole.displayName === "string" && currentRole.displayName.trim());
    roleCard.dataset.hasRole = hasRole ? "true" : "false";
    if (hasRole) {
      roleName.textContent = currentRole.displayName;
      roleBadge.textContent = "陪伴中";
      roleBadge.dataset.tone = "ok";
      roleHelp.textContent = "已启用为当前桌面立绘；若要切换角色、更换服装或编辑专属称呼，可打开角色包。";
      roleCtaText.textContent = "更换角色";
      roleChangeButton.classList.remove("pf-btn--primary");
    } else {
      roleName.textContent = "尚未选择桌面角色";
      roleBadge.textContent = "未选择";
      roleBadge.dataset.tone = "neutral";
      roleHelp.textContent = "前往「角色包」选择已导入的角色后，桌面即可展示立绘并开始日常陪伴。";
      roleCtaText.textContent = "选择角色";
      roleChangeButton.classList.add("pf-btn--primary");
    }

    const preview = currentRole && typeof currentRole.previewDataUrl === "string" ? currentRole.previewDataUrl : "";
    if (preview.startsWith("data:image/")) {
      roleImage.src = preview;
      roleImage.alt = hasRole ? currentRole.displayName : "当前角色预览";
      roleImage.hidden = false;
      roleFallback.hidden = true;
    } else {
      roleImage.removeAttribute("src");
      roleImage.hidden = true;
      roleFallback.hidden = false;
    }
  }

  function renderScale(scaleValue) {
    const key = scaleKey(scaleValue);
    const target = Number(key);
    scaleBadge.textContent = `当前 · ${formatScaleText(scaleValue)}`;
    scalePreview.dataset.scale = key;
    for (const stop of scaleStops) {
      const stopValue = Number(stop.dataset.scaleStop);
      stop.classList.toggle("is-passed", stopValue <= target + 0.001);
      stop.classList.toggle("is-current", Math.abs(stopValue - target) < 0.001);
    }
    for (const input of scaleInputs) {
      const checked = Math.abs(Number(input.value) - Number(scaleValue)) < 0.001;
      input.checked = checked;
    }
    for (const choice of scaleChoices) {
      const input = choice.querySelector("input");
      choice.classList.toggle("is-selected", Boolean(input?.checked));
    }
  }

  function renderTheme(theme) {
    const selected = theme?.selected || "System";
    const effective = theme?.effective || "FgoLight";
    const themeName = THEME_LABELS.get(selected) || selected;
    const effectiveName = effective === "FgoDark" ? "深色" : "浅色";

    if (selected === "System") {
      themeStatusNode.textContent = `${themeName}（当前${effectiveName}）`;
    } else {
      themeStatusNode.textContent = theme?.statusText || themeName;
    }

    moreSummaryHint.textContent = overview
      ? "恢复默认外观"
      : `${themeName} · 恢复默认`;

    for (const input of themeInputs) {
      input.checked = input.value === selected;
      input.closest(".pref-theme-choice")?.classList.toggle("is-selected", input.checked);
    }
  }

  function applySnapshot(snapshot, overrideStatusText = null, overrideErrorText = null, showRetry = false) {
    authoritativeSnapshot = snapshot;
    renderRole(snapshot.currentRole);
    renderScale(snapshot.scale);
    topmostInput.checked = Boolean(snapshot.topmost);
    autoCollapseInput.checked = Boolean(snapshot.autoCollapseExpandedPanel);
    renderTheme(snapshot.theme);

    const finalStatus = overrideStatusText !== null ? overrideStatusText : (snapshot.statusText || "");
    const finalError = overrideErrorText !== null ? overrideErrorText : (snapshot.errorText || "");
    applyFeedback(finalStatus, finalError, showRetry || Boolean(finalError && pendingAction));
  }

  async function loadAuthoritative(showRetryOnError = true) {
    mode = "loading";
    applyInteractivity();
    try {
      const snapshot = unwrapSnapshot(await context.request("personalization.get", {}));
      if (disposed || signal?.aborted) return;
      if (!snapshot) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      mode = "ready";
      pendingAction = null;
      applySnapshot(snapshot, snapshot.statusText || "", snapshot.errorText || "", false);
      applyInteractivity();
    } catch (error) {
      if (disposed || signal?.aborted) return;
      mode = "read-error";
      pendingAction = { type: "load" };
      applyFeedback("", friendlyErrorText(error, "读取桌宠外观设置失败，请重试。"), showRetryOnError);
      applyInteractivity();
    }
  }

  function enqueueWrite(action, runner) {
    writeQueue = writeQueue.then(async () => {
      if (disposed || signal?.aborted) return;
      mode = "busy";
      pendingAction = action;
      applyInteractivity();
      try {
        const snapshot = unwrapSnapshot(await runner());
        if (disposed || signal?.aborted) return;
        if (!snapshot) throw new Error("SETTINGS_INVALID_SNAPSHOT");
        mode = "ready";
        pendingAction = null;
        applySnapshot(snapshot, snapshot.statusText || "", snapshot.errorText || "", false);
        applyInteractivity();
      } catch (error) {
        if (disposed || signal?.aborted) return;
        mode = authoritativeSnapshot ? "ready" : "read-error";
        const message = friendlyErrorText(error, "未能保存刚才的更改，已恢复到上一次有效状态。");
        if (authoritativeSnapshot) {
          applySnapshot(authoritativeSnapshot, "", message, true);
        } else {
          applyFeedback("", message, true);
        }
        applyInteractivity();
      }
    });
    return writeQueue;
  }

  function sendScale(value) {
    const numeric = Number(value);
    return enqueueWrite(
      { type: "setField", field: "scale", value: numeric },
      () => context.request("personalization.set", { field: "scale", value: numeric }));
  }

  function sendSwitch(field, checked) {
    return enqueueWrite(
      { type: "setField", field, value: checked },
      () => context.request("personalization.set", { field, value: checked }));
  }

  function sendTheme(theme) {
    return enqueueWrite(
      { type: "setTheme", theme },
      () => context.request("personalization.setTheme", { theme }));
  }

  function sendReset() {
    return enqueueWrite(
      { type: "reset" },
      () => context.request("personalization.reset", {}));
  }

  for (const stop of scaleStops) {
    stop.addEventListener("click", () => {
      const targetScale = stop.dataset.scaleStop;
      if (mode === "ready" && targetScale && (!currentState || Math.abs(Number(targetScale) - Number(currentState.scale)) >= 0.001)) {
        void sendScale(targetScale);
      }
    });
  }

  for (const input of scaleInputs) {
    input.addEventListener("change", () => {
      if (mode === "ready" && input.checked) void sendScale(input.value);
    });
  }

  topmostInput.addEventListener("change", () => {
    if (mode === "ready") void sendSwitch("topmost", topmostInput.checked);
  });

  autoCollapseInput.addEventListener("change", () => {
    if (mode === "ready") void sendSwitch("autoCollapseExpandedPanel", autoCollapseInput.checked);
  });

  for (const input of themeInputs) {
    input.addEventListener("change", () => {
      if (mode === "ready" && input.checked) void sendTheme(input.value);
    });
  }

  resetButton.addEventListener("click", () => {
    if (mode === "ready") void sendReset();
  });

  roleChangeButton.addEventListener("click", () => {
    if (typeof context?.canNavigate === "function" && context.canNavigate("RolePackages") && typeof context.navigate === "function") {
      void context.navigate("RolePackages");
      return;
    }
    roleMigration.hidden = false;
  });

  retryButton.addEventListener("click", () => {
    if (mode === "loading" || mode === "busy") return;
    const retryTarget = pendingAction;
    if (!retryTarget || retryTarget.type === "load") {
      void loadAuthoritative(true);
    } else if (retryTarget.type === "setField") {
      void enqueueWrite(retryTarget, () => context.request("personalization.set", {
        field: retryTarget.field,
        value: retryTarget.value,
      }));
    } else if (retryTarget.type === "setTheme") {
      void sendTheme(retryTarget.theme);
    } else if (retryTarget.type === "reset") {
      void sendReset();
    }
  });

  unsubscribeTheme = typeof context?.onThemeChanged === "function"
    ? context.onThemeChanged(() => {
      if (!disposed && mode === "ready") void loadAuthoritative(true);
    })
    : () => {};

  const dispose = () => {
    if (disposed) return;
    disposed = true;
    unsubscribeTheme();
    signal?.removeEventListener("abort", dispose);
    stylesheet.remove();
  };
  dispose.getState = () => ({ moreOpen: moreDetails.open });
  signal?.addEventListener("abort", dispose, { once: true });
  if (signal?.aborted) {
    dispose();
    return dispose;
  }

  await waitForStylesheet(stylesheet, signal);
  if (disposed) return dispose;
  await loadAuthoritative(true);
  return dispose;
}
