const i18n = {
  "profile.title": "你的称呼",
  "profile.name": "日常称呼",
  "profile.reload": "重新加载",
  "profile.cancel": "取消更改",
  "profile.reset": "清空",
  "profile.save": "保存",
  "profile.loading": "正在读取称呼…",
  "profile.draft": "已保留未保存的草稿。",
  "profile.unsaved": "有尚未保存的更改。",
  "profile.loadFailed": "读取称呼失败，请重试。",
  "profile.saved": "已保存。",
  "profile.saveFailed": "保存失败，已保留输入内容。",
  "profile.cancelled": "已取消更改。",
  "profile.resetDone": "已清空。",
  "profile.resetFailed": "清空失败，已保留输入内容。",
  "profile.explanation": "玛修在日常对话中对你的称呼方式。每个角色的称呼方式可在各自角色设置中单独配置。"
};
const t = key => i18n[key] || key;

export function mount(container, context) {
  return mountProfile(container, context, { inline: false });
}

export function mountInline(container, context) {
  return mountProfile(container, context, { inline: true });
}

function mountProfile(container, context, options = {}) {
  const inline = options.inline === true;
  const style = document.createElement("link");
  style.rel = "stylesheet";
  style.href = new URL("./user-profile.css", import.meta.url).href;
  document.head.append(style);

  let disposed = false;
  let loaded = false;
  let loadFailed = false;
  let savedName = "";
  let busy = false;
  let expanded = inline ? Boolean(context.openExpanded || context.state?.expanded || context.state?.dirty) : true;
  let pendingFocus = inline ? Boolean(context.openExpanded) : true;
  const canModelConnection = context.canNavigate?.("ModelConnection") !== false;
  const canRolePackages = context.canNavigate?.("RolePackages") !== false;

  const formMarkup = `
    <form id="profile-form" class="profile-panel settings-page-body up-form" aria-label="${t("profile.title")}">
      ${inline
        ? `<p class="profile-explanation settings-help">${t("profile.explanation")}</p>`
        : `<div class="up-card-head">
            <h2 class="up-card-title">${t("profile.title")}</h2>
            <p class="profile-explanation settings-help">${t("profile.explanation")}</p>
          </div>`}
      <div class="up-field settings-field">
        <label class="settings-label" for="profile-display-name">${inline ? t("profile.title") : t("profile.name")}</label>
        <input id="profile-display-name" class="profile-name settings-input" data-action="display-name" maxlength="80" autocomplete="off" placeholder="例如：前辈、御主，或留空使用默认称呼…" disabled>
        <div class="up-preview" aria-live="off">
          <span class="up-avatar" aria-hidden="true">玛</span>
          <div class="up-preview-body">
            <span class="up-preview-caption">对话称呼预览</span>
            <p class="up-preview-text" data-up-preview>「早安。今天想从哪里开始？」</p>
          </div>
        </div>
      </div>
      ${inline ? `<div class="up-inline-note" ${canRolePackages ? "" : "hidden"}>
        <span>默认称呼会作为所有角色的基线；单个角色包里的专属称呼设置会优先覆盖它。</span>
        <button class="up-inline-link" data-up-role-packages type="button">前往角色包 ›</button>
      </div>` : ""}
      <p class="profile-status settings-status" role="status" aria-live="polite"></p>
      <div class="profile-actions settings-actions">
        <div class="up-actions-group">
          <button id="reset" class="profile-button settings-secondary up-btn" data-action="reset" type="button" disabled>${t("profile.reset")}</button>
          <button id="cancel" class="profile-button settings-secondary up-btn" data-action="cancel" type="button" disabled>${t("profile.cancel")}</button>
          <button class="profile-button settings-secondary up-btn" data-action="retry" type="button" hidden>${t("profile.reload")}</button>
        </div>
        <button id="save" class="profile-button profile-button--primary settings-secondary settings-primary up-btn" data-action="save" type="submit" disabled>${t("profile.save")}</button>
      </div>
    </form>`;

  container.innerHTML = inline
    ? `<section id="daily-name" class="up-inline-card up-root" data-settings-inline="UserProfile" data-expanded="${expanded}" data-state="loading">
        <div class="up-inline-header" data-action="inline-header">
          <div class="up-inline-summary">
            <div class="up-inline-title-row">
              <span class="up-inline-title">${t("profile.name")}</span>
              <span class="up-pill up-pill--inline" data-up-current-pill>正在读取…</span>
            </div>
            <p class="up-inline-desc">设置她在日常对话与界面中对你的称呼</p>
          </div>
          <button class="up-btn up-btn--sm up-inline-toggle" data-action="toggle-inline" type="button" aria-expanded="${expanded}" aria-controls="inline-profile-body">${expanded ? "收起" : "编辑"}</button>
        </div>
        <div id="inline-profile-body" class="up-inline-body" ${expanded ? "" : "hidden"}>
          ${formMarkup}
        </div>
      </section>`
    : `<div class="up-page up-root">
        <div class="up-topbar">
          <div class="up-topbar-left">
            <span class="up-pill" data-up-current-pill>正在读取当前称呼…</span>
          </div>
          <button class="up-btn up-btn--sm" data-up-model-connection type="button" ${canModelConnection ? "" : "hidden"}>‹ 返回对话模型</button>
        </div>
        <div class="up-card settings-card">${formMarkup}</div>
        <aside class="up-callout" ${canRolePackages ? "" : "hidden"}>
          <div class="up-callout-copy">
            <strong>需要为特定角色单独设置称呼？</strong>
            <span>默认称呼会作为所有角色的基线；单个角色包里的专属称呼设置会优先覆盖它。</span>
          </div>
          <button class="up-btn up-btn--sm" data-up-role-packages type="button">前往角色包 ›</button>
        </aside>
      </div>`;

  const inlineRoot = container.querySelector("[data-settings-inline]");
  const inlineHeader = container.querySelector('[data-action="inline-header"]');
  const inlineToggle = container.querySelector('[data-action="toggle-inline"]');
  const inlineBody = container.querySelector("#inline-profile-body");
  const form = container.querySelector("form");
  const input = container.querySelector(".profile-name");
  const explanation = container.querySelector(".profile-explanation");
  const status = container.querySelector(".profile-status");
  const retry = container.querySelector('[data-action="retry"]');
  const cancel = container.querySelector('[data-action="cancel"]');
  const reset = container.querySelector('[data-action="reset"]');
  const save = container.querySelector('[data-action="save"]');
  const preview = container.querySelector("[data-up-preview]");
  const currentPill = container.querySelector("[data-up-current-pill]");
  const modelBtn = container.querySelector("[data-up-model-connection]");
  const roleBtn = container.querySelector("[data-up-role-packages]");

  function focusEditableControl() {
    if (disposed || !expanded) return;
    if (!input.disabled) {
      pendingFocus = false;
      input.focus({ preventScroll: true });
    } else if (!retry.hidden) {
      pendingFocus = false;
      retry.focus({ preventScroll: true });
    } else {
      pendingFocus = true;
    }
  }

  function setExpanded(next, { focus = false, scroll = false } = {}) {
    if (!inline || disposed) return;
    expanded = Boolean(next);
    if (inlineRoot) inlineRoot.dataset.expanded = String(expanded);
    if (inlineBody) inlineBody.hidden = !expanded;
    if (inlineToggle) {
      inlineToggle.textContent = expanded ? "收起" : "编辑";
      inlineToggle.setAttribute("aria-expanded", String(expanded));
    }
    if (expanded) {
      if (scroll) inlineRoot?.scrollIntoView({ block: "nearest", behavior: "smooth" });
      if (focus) focusEditableControl();
    } else {
      pendingFocus = false;
    }
  }

  function updateSummary() {
    if (disposed) return;
    const draft = input.value.trim();
    preview.textContent = draft
      ? `「早安，${draft}。今天有什么想一起处理的事情吗？」`
      : "「早安。今天有什么想一起处理的事情吗？」（留空将沿用角色包默认称呼）";
    if (!loaded) {
      currentPill.textContent = loadFailed
        ? "读取失败"
        : inline ? "正在读取…" : "正在读取当前称呼…";
      if (loadFailed) currentPill.dataset.tone = "warn";
      else delete currentPill.dataset.tone;
      return;
    }
    if (input.value !== savedName) {
      currentPill.textContent = inline ? "未保存更改" : "有尚未保存的更改";
      currentPill.dataset.tone = "warn";
    } else if (savedName.trim()) {
      currentPill.textContent = inline ? `当前：${savedName}` : `当前称呼：${savedName}`;
      currentPill.dataset.tone = "accent";
    } else {
      currentPill.textContent = inline ? "默认称呼" : "未自定义 · 使用默认称呼";
      delete currentPill.dataset.tone;
    }
  }

  function report(message, isError = false) {
    if (disposed) return;
    status.textContent = message;
    status.classList.toggle("is-error", isError);
    if (isError) delete status.dataset.tone;
    else if (message === t("profile.saved") || message === t("profile.resetDone")) status.dataset.tone = "ok";
    else if (message === t("profile.unsaved") || message === t("profile.draft")) status.dataset.tone = "warn";
    else delete status.dataset.tone;
  }

  function setBusy(value) {
    busy = value;
    const dirty = loaded && input.value !== savedName;
    if (inlineRoot) inlineRoot.dataset.state = value ? "saving" : loadFailed ? "error" : loaded ? "ready" : "loading";
    input.disabled = busy || !loaded;
    cancel.disabled = save.disabled = busy || !loaded || !dirty;
    reset.disabled = busy || !loaded;
    retry.disabled = busy;
    updateSummary();
    context.onDirtyChanged?.(dirty);
  }

  function apply(snapshot) {
    loaded = true;
    loadFailed = false;
    savedName = typeof snapshot.displayName === "string" ? snapshot.displayName : "";
    input.value = savedName;
    explanation.textContent = t("profile.explanation");
    updateSummary();
  }

  function restoreDraft(draft, errorText) {
    input.value = draft;
    setBusy(false);
    report(errorText, true);
    if (expanded) input.focus({ preventScroll: true });
  }

  async function load() {
    retry.hidden = true;
    loadFailed = false;
    setBusy(true);
    if (loaded) report(t("profile.loading"));
    try {
      const snapshot = await context.request("getProfile");
      if (disposed) return;
      apply(snapshot);
      const draft = context.state;
      const restoredDraft = draft && draft.dirty === true && typeof draft.displayName === "string";
      if (restoredDraft) {
        input.value = draft.displayName;
        report(t("profile.draft"));
      }
      setBusy(false);
      if (!restoredDraft) report("");
      if (expanded && (pendingFocus || (!inline && !restoredDraft))) {
        pendingFocus = false;
        input.focus({ preventScroll: true });
      }
    } catch {
      if (!disposed) {
        loadFailed = true;
        setBusy(false);
        retry.hidden = false;
        report(t("profile.loadFailed"), true);
        if (expanded && (pendingFocus || !inline)) {
          pendingFocus = false;
          retry.focus({ preventScroll: true });
        }
      }
    }
  }

  inlineHeader?.addEventListener("click", () => {
    if (disposed) return;
    const next = !expanded;
    setExpanded(next, { focus: next });
  });

  form.addEventListener("submit", async event => {
    event.preventDefault();
    if (disposed || busy || !loaded || input.value === savedName) return;
    const draft = input.value;
    setBusy(true);
    try {
      const snapshot = await context.request("saveProfile", { displayName: draft });
      if (disposed) return;
      apply(snapshot);
      setBusy(false);
      report(t("profile.saved"));
      input.focus({ preventScroll: true });
    } catch {
      if (!disposed) restoreDraft(draft, t("profile.saveFailed"));
    }
  });

  cancel.addEventListener("click", () => {
    if (disposed || busy || !loaded) return;
    input.value = savedName;
    setBusy(false);
    report(t("profile.cancelled"));
    input.focus({ preventScroll: true });
  });

  retry.addEventListener("click", () => { if (!disposed && !busy) void load(); });

  reset.addEventListener("click", async () => {
    if (disposed || busy || !loaded) return;
    const draft = input.value;
    setBusy(true);
    try {
      const snapshot = await context.request("resetProfile");
      if (disposed) return;
      apply(snapshot);
      setBusy(false);
      report(t("profile.resetDone"));
      input.focus({ preventScroll: true });
    } catch {
      if (!disposed) restoreDraft(draft, t("profile.resetFailed"));
    }
  });

  input.addEventListener("keydown", event => {
    if (disposed) return;
    if (event.key === "Escape") {
      event.preventDefault();
      if (inline && input.value === savedName && expanded) {
        setExpanded(false);
        inlineToggle?.focus({ preventScroll: true });
      } else {
        cancel.click();
      }
    }
    if (event.key === "Enter" && (event.isComposing || event.keyCode === 229)) event.preventDefault();
  });
  input.addEventListener("input", () => {
    if (disposed || busy || !loaded) return;
    setBusy(false);
    report(input.value === savedName ? "" : t("profile.unsaved"));
  });

  modelBtn?.addEventListener("click", () => {
    if (!disposed) void context.navigate?.("ModelConnection");
  });
  roleBtn?.addEventListener("click", () => {
    if (!disposed) void context.navigate?.("RolePackages");
  });

  function disposePage() {
    disposed = true;
    style.remove();
  }
  if (context.signal) {
    if (context.signal.aborted) disposePage();
    else context.signal.addEventListener("abort", disposePage, { once: true });
  }
  void load();
  return {
    getState: () => {
      if (!loaded) return context.state;
      const dirty = input.value !== savedName;
      const base = dirty
        ? { baseline: savedName, displayName: input.value, dirty: true }
        : { baseline: savedName, displayName: input.value, dirty: false };
      return inline ? { ...base, expanded } : base;
    },
    openAndFocus: ({ scroll = true, focus = true } = {}) => setExpanded(true, { scroll, focus }),
    dispose: disposePage,
  };
}
