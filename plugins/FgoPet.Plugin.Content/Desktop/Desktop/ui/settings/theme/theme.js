const zhCN = {
  "appearance.heading": "色彩外观",
  "appearance.lead": "选择后立即生效；设为「跟随系统」时会随 Windows 浅色或深色模式自动切换。",
  "appearance.choose": "选择界面外观",
  "appearance.systemAria": "跟随 Windows 浅色或深色外观",
  "appearance.system": "跟随系统",
  "appearance.systemHint": "随 Windows 外观自动切换",
  "appearance.lightAria": "浅色主题（FGO Light）",
  "appearance.darkAria": "深色主题（FGO Dark）",
  "appearance.lightHint": "FGO Light · 暖白纸面与樱粉色",
  "appearance.darkHint": "FGO Dark · 柔和暗夜与淡粉点缀",
  "appearance.light": "浅色主题",
  "appearance.dark": "深色主题",
  "appearance.miniLight": "浅色",
  "appearance.miniDark": "深色",
  "appearance.miniSampleTitle": "玛修",
  "appearance.selectedTag": "使用中",
  "appearance.reload": "重新加载",
  "appearance.closed": "设置窗口已关闭。",
  "appearance.changed": "当前页面已切换，请重新选择外观。",
  "appearance.invalid": "外观选项无效，请重新选择。",
  "appearance.failed": "未能确认外观切换结果，请重试。",
  "appearance.readFailed": "无法读取外观设置，请重试。",
  "appearance.readAfterFailed": "切换未完成，且无法读取当前外观状态，请重试。",
  "appearance.retrying": "重试中…",
  "appearance.styleFailed": "页面样式加载失败，请重试。",
  "appearance.retry": "重试",
  "appearance.effectiveDark": "深色（FGO Dark）",
  "appearance.effectiveLight": "浅色（FGO Light）",
  "appearance.effective": "当前生效：{name}"
};

const t = (key, values = {}) => (zhCN[key] || key).replace(
  /\{(\w+)\}/g,
  (match, name) => (values[name] === undefined ? match : String(values[name])));

const THEMES = ["System", "FgoLight", "FgoDark"];

const CHECK_ICON = `<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="m3.5 8.2 3 3 6-6.2"/></svg>`;
const RELOAD_ICON = `<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M13.5 8a5.5 5.5 0 1 0-1.6 3.9"/><path d="M13.5 3.5v3.2h-3.2"/></svg>`;

function renderMiniWindow(variant, label) {
  return `
    <span class="theme-preview-window theme-preview-window--${variant}" aria-hidden="true">
      <span class="theme-preview-bar"><i></i><i></i></span>
      <span class="theme-preview-body">
        <span class="theme-preview-line is-long"></span>
        <span class="theme-preview-line is-short"></span>
        <span class="theme-preview-pill"></span>
      </span>
      ${label ? `<span class="theme-preview-caption">${label}</span>` : ""}
    </span>`;
}

const MARKUP = `
  <section class="theme-page settings-page-body" data-state="loading" aria-labelledby="theme-card-heading">
    <article class="theme-card">
      <header class="theme-card-head">
        <div class="theme-card-copy">
          <h2 class="theme-section-title" id="theme-card-heading">${t("appearance.heading")}</h2>
          <p class="theme-section-desc">${t("appearance.lead")}</p>
        </div>
        <span class="theme-effective-pill" data-theme-effective hidden></span>
      </header>

      <fieldset class="theme-options">
        <legend class="theme-visually-hidden">${t("appearance.choose")}</legend>

        <label class="theme-choice" data-theme-choice="System">
          <input type="radio" name="theme-choice" value="System" aria-label="${t("appearance.systemAria")}">
          <span class="theme-swatch theme-swatch--system" aria-hidden="true">
            ${renderMiniWindow("light", t("appearance.miniLight"))}
            <span class="theme-system-switch">⇄</span>
            ${renderMiniWindow("dark", t("appearance.miniDark"))}
          </span>
          <span class="theme-choice-body">
            <span class="theme-choice-top">
              <span class="theme-choice-title">${t("appearance.system")}</span>
              <span class="theme-check" aria-hidden="true">${CHECK_ICON}</span>
            </span>
            <span class="theme-choice-description">${t("appearance.systemHint")}</span>
          </span>
        </label>

        <label class="theme-choice" data-theme-choice="FgoLight">
          <input type="radio" name="theme-choice" value="FgoLight" aria-label="${t("appearance.lightAria")}">
          <span class="theme-swatch theme-swatch--light" aria-hidden="true">
            ${renderMiniWindow("light-full", "")}
          </span>
          <span class="theme-choice-body">
            <span class="theme-choice-top">
              <span class="theme-choice-title">${t("appearance.light")}</span>
              <span class="theme-check" aria-hidden="true">${CHECK_ICON}</span>
            </span>
            <span class="theme-choice-description">${t("appearance.lightHint")}</span>
          </span>
        </label>

        <label class="theme-choice" data-theme-choice="FgoDark">
          <input type="radio" name="theme-choice" value="FgoDark" aria-label="${t("appearance.darkAria")}">
          <span class="theme-swatch theme-swatch--dark" aria-hidden="true">
            ${renderMiniWindow("dark-full", "")}
          </span>
          <span class="theme-choice-body">
            <span class="theme-choice-top">
              <span class="theme-choice-title">${t("appearance.dark")}</span>
              <span class="theme-check" aria-hidden="true">${CHECK_ICON}</span>
            </span>
            <span class="theme-choice-description">${t("appearance.darkHint")}</span>
          </span>
        </label>
      </fieldset>

      <footer class="theme-footer" data-theme-footer>
        <p class="theme-status settings-status" data-theme-status role="status" aria-live="polite"></p>
        <p class="theme-error settings-status is-error" data-theme-error role="alert" aria-live="assertive"></p>
        <button class="theme-retry settings-secondary" type="button" data-retry hidden>
          ${RELOAD_ICON}<span data-retry-label>${t("appearance.reload")}</span>
        </button>
      </footer>
    </article>
  </section>`;

function isRecord(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}

function normalizeSnapshot(value) {
  if (!isRecord(value)
      || !THEMES.includes(value.selected)
      || !["FgoLight", "FgoDark"].includes(value.effective)
      || typeof value.statusText !== "string") return null;
  return {
    selected: value.selected,
    effective: value.effective,
    statusText: value.statusText,
  };
}

function bridgeErrorText(error) {
  switch (error && error.message) {
    case "WEB_SURFACE_CLOSED": return t("appearance.closed");
    case "SETTINGS_PAGE_CHANGED": return t("appearance.changed");
    case "SETTINGS_INVALID_INPUT": return t("appearance.invalid");
    default: return t("appearance.failed");
  }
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
  const stylesheet = document.createElement("link");
  stylesheet.rel = "stylesheet";
  stylesheet.href = new URL("./theme.css", import.meta.url).href;
  stylesheet.dataset.settingsOwner = "theme";
  container.innerHTML = MARKUP;

  let disposed = false;
  let mode = "loading";
  let snapshot = null;
  let localError = "";
  let themeRefreshPending = false;
  let refreshScheduled = false;
  let stylesheetFailed = false;
  const root = container.querySelector(".theme-page");
  const effective = container.querySelector("[data-theme-effective]");
  const status = container.querySelector("[data-theme-status]");
  const errorText = container.querySelector("[data-theme-error]");
  const retry = container.querySelector("[data-retry]");
  const retryLabel = container.querySelector("[data-retry-label]");
  const footer = container.querySelector("[data-theme-footer]");

  function render() {
    root.dataset.state = mode;
    const disabled = mode !== "ready";
    for (const input of container.querySelectorAll("input[name=theme-choice]"))
      input.disabled = disabled;
    retry.hidden = mode !== "read-error";

    if (snapshot) {
      for (const input of container.querySelectorAll("input[name=theme-choice]")) {
        input.checked = input.value === snapshot.selected;
        input.closest(".theme-choice")?.classList.toggle("is-selected", input.checked);
      }
      const label = snapshot.effective === "FgoDark" ? t("appearance.effectiveDark") : t("appearance.effectiveLight");
      effective.textContent = t("appearance.effective", { name: label });
      effective.hidden = false;
      status.textContent = snapshot.statusText;
    } else {
      for (const choice of container.querySelectorAll(".theme-choice"))
        choice.classList.remove("is-selected");
      effective.textContent = "";
      effective.hidden = true;
      status.textContent = "";
    }
    errorText.textContent = localError;
    footer.hidden = !status.textContent && !localError && retry.hidden;
  }

  async function readLatestSnapshot() {
    let current = null;
    let attempts = 0;
    do {
      themeRefreshPending = false;
      current = normalizeSnapshot(await context.request("theme.get"));
      if (!current) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      attempts++;
    } while (themeRefreshPending && attempts < 3);
    return current;
  }

  function schedulePendingRefresh() {
    if (!themeRefreshPending || refreshScheduled || disposed || mode !== "ready") return;
    refreshScheduled = true;
    queueMicrotask(() => {
      refreshScheduled = false;
      if (themeRefreshPending && !disposed && mode === "ready") void refreshSnapshot();
    });
  }

  async function refreshSnapshot() {
    if (disposed || stylesheetFailed) return;
    if (mode === "busy") {
      themeRefreshPending = true;
      return;
    }

    mode = "busy";
    localError = "";
    render();
    try {
      const current = await readLatestSnapshot();
      if (disposed) return;
      snapshot = current;
      mode = "ready";
      localError = "";
    } catch {
      if (disposed) return;
      mode = "read-error";
      localError = t("appearance.readFailed");
    }
    render();
    schedulePendingRefresh();
  }

  async function selectTheme(value) {
    if (disposed || mode !== "ready" || !THEMES.includes(value)) return;
    mode = "busy";
    localError = "";
    themeRefreshPending = false;
    render();
    try {
      const selected = normalizeSnapshot(await context.request("theme.select", { theme: value }));
      if (!selected) throw new Error("SETTINGS_INVALID_SNAPSHOT");
      if (disposed) return;
      snapshot = themeRefreshPending ? await readLatestSnapshot() : selected;
      if (disposed) return;
      mode = "ready";
      localError = "";
    } catch (error) {
      if (disposed) return;
      localError = bridgeErrorText(error);
      try {
        snapshot = await readLatestSnapshot();
        if (disposed) return;
        mode = "ready";
      } catch {
        if (disposed) return;
        mode = "read-error";
        localError = t("appearance.readAfterFailed");
      }
    }
    render();
    schedulePendingRefresh();
  }

  container.addEventListener("click", event => {
    const input = event.target;
    if (input instanceof HTMLInputElement && input.name === "theme-choice")
      void selectTheme(input.value);
  });

  container.addEventListener("change", event => {
    const input = event.target;
    if (input instanceof HTMLInputElement && input.name === "theme-choice" && input.checked)
      void selectTheme(input.value);
  });

  retry.addEventListener("click", async () => {
    if (mode === "busy" || mode === "loading") return;
    if (stylesheetFailed) {
      mode = "busy";
      localError = "";
      retryLabel.textContent = t("appearance.retrying");
      render();
      stylesheet.href = new URL(`./theme.css?retry=${Date.now()}`, import.meta.url).href;
      stylesheetFailed = !(await waitForStylesheet(stylesheet, signal));
      if (disposed) return;
      if (stylesheetFailed) {
        mode = "read-error";
        localError = t("appearance.styleFailed");
        retryLabel.textContent = t("appearance.retry");
        render();
        return;
      }
      mode = "read-error";
      localError = "";
      retryLabel.textContent = t("appearance.reload");
      render();
    }
    void refreshSnapshot();
  });

  const unsubscribeTheme = typeof context?.onThemeChanged === "function"
    ? context.onThemeChanged(() => {
      if (disposed || stylesheetFailed) return;
      if (mode === "busy" || mode === "loading") themeRefreshPending = true;
      else void refreshSnapshot();
    })
    : () => {};

  const dispose = () => {
    if (disposed) return;
    disposed = true;
    unsubscribeTheme();
    signal?.removeEventListener("abort", dispose);
    stylesheet.remove();
  };
  signal?.addEventListener("abort", dispose, { once: true });
  if (signal?.aborted) dispose();

  const stylesheetLoaded = await waitForStylesheet(stylesheet, signal);
  if (disposed) return dispose;
  if (!stylesheetLoaded) {
    stylesheetFailed = true;
    mode = "read-error";
    localError = t("appearance.styleFailed");
    retryLabel.textContent = t("appearance.retry");
    render();
    return dispose;
  }

  void refreshSnapshot();
  return dispose;
}
