const MARKUP = `
  <div class="web-access-page settings-page-body" aria-busy="true">
    <p class="web-access-lead">允许玛修在你提问时检索公开网页信息，或读取当前浏览器页面。</p>
    <section class="web-access-card settings-card settings-section" aria-labelledby="web-search-heading">
      <div class="web-access-heading settings-section-heading"><h2 id="web-search-heading">联网搜索</h2><span class="web-access-badge" data-search-state>正在读取…</span></div>
      <p class="web-access-hint" data-search-recipient></p>
      <p class="web-access-status" data-search-detail role="status" aria-live="polite"></p>
      <p class="web-access-hint" data-search-checked></p>
      <div class="web-access-actions settings-actions">
        <button class="web-access-button settings-primary" data-search-toggle type="button" disabled>启用网页搜索</button>
        <button class="web-access-button settings-secondary" data-search-test type="button" disabled>测试搜索</button>
      </div>
      <p class="web-access-hint">测试搜索会发送一条固定的非个人查询，以验证搜索服务可用。</p>
    </section>
    <section class="web-access-card settings-card settings-section" aria-labelledby="web-browser-heading">
      <div class="web-access-heading settings-section-heading"><h2 id="web-browser-heading">浏览器页面读取 (Chrome)</h2><span class="web-access-badge" data-browser-state>正在读取…</span></div>
      <p class="web-access-hint">允许玛修读取已连接 Chrome 会话（含已登录标签页）中的页面文本，并在需要时按任务读取单个渲染画面或视口。文本和截图可能发送给配置的模型。使用本地 Buddy 路由时，截图可能会在本地保存、重新编码、向上游转发或重试；已发送的图片无法撤回。请保持 Chrome 开启，启用 Chrome 远程调试，并在提示时允许连接。</p>
      <p class="web-access-status" data-browser-detail role="status" aria-live="polite"></p>
      <p class="web-access-hint" data-browser-checked></p>
      <div class="web-access-actions settings-actions">
        <button class="web-access-button settings-primary" data-browser-toggle type="button" disabled>允许读取浏览器页面</button>
        <button class="web-access-button settings-secondary" data-browser-test type="button" disabled>测试连接</button>
        <button class="web-access-button settings-secondary" data-browser-reconnect type="button" disabled>重新连接</button>
      </div>
      <p class="web-access-hint" data-visual-state></p>
      <details class="web-access-advanced settings-advanced">
        <summary>高级连接设置</summary>
        <p class="web-access-hint">默认使用内置浏览器组件。仅在使用自定义组件时修改以下路径。</p>
        <form data-browser-form aria-label="Chrome 连接设置">
          <label class="settings-label" for="web-browser-node">Node 可执行文件路径</label>
          <input id="web-browser-node" class="web-access-input settings-input" name="nodePath" maxlength="4096" autocomplete="off" spellcheck="false" required disabled>
          <label class="settings-label" for="web-browser-server">浏览器连接器路径</label>
          <input id="web-browser-server" class="web-access-input settings-input" name="serverPath" maxlength="4096" autocomplete="off" spellcheck="false" required disabled>
          <label class="settings-label" for="web-browser-profile">Chrome 用户数据目录 <span class="web-access-hint">(可选)</span></label>
          <input id="web-browser-profile" class="web-access-input settings-input" name="userDataDirectory" maxlength="4096" autocomplete="off" spellcheck="false" disabled>
          <p class="web-access-hint" data-dirty hidden>有未保存的更改。</p>
          <div class="web-access-actions settings-actions">
            <button class="web-access-button settings-secondary" type="submit" data-browser-save disabled>保存设置</button>
            <button class="web-access-button settings-secondary" type="button" data-browser-bundled disabled>使用内置组件并启用</button>
          </div>
        </form>
      </details>
    </section>
    <div class="web-access-feedback">
      <p class="web-access-status" data-feedback role="status" aria-live="polite"></p>
      <p class="web-access-error" data-error role="alert" hidden></p>
      <button class="web-access-button settings-secondary" data-reload type="button">刷新状态</button>
    </div>
  </div>`;

const ERROR_TEXT = {
  WEB_SEARCH_NOT_CONFIGURED: "启用网页搜索即可使用，无需额外配置或账号。",
  WEB_SEARCH_NOT_ENABLED: "网页搜索已关闭。",
  WEB_SEARCH_PROVIDER_CHANGED: "请重新启用搜索以授权当前来源。",
  WEB_SEARCH_AGENT_REACH_MISSING: "未找到通过 uv 安装的 Agent Reach。",
  WEB_SEARCH_AGENT_REACH_UNSUPPORTED: "当前只支持 Agent Reach 1.6.1，请检查本机安装版本。",
  WEB_SEARCH_CONFIG_INVALID: "保存的搜索设置无效。请重新启用以重新授权。",
  WEB_SEARCH_CONFIG_UNREADABLE: "无法读取搜索设置。请检查应用本地数据访问权限后刷新。",
  WEB_SEARCH_CONFIG_WRITE_FAILED: "无法保存搜索设置。请检查应用本地数据访问权限后重试。",
  WEB_SEARCH_CONFIG_CHANGED: "搜索设置已在其他窗口被修改。请先刷新后再试。",
  WEB_SEARCH_RUNTIME_MISSING: "缺少搜索组件，请修复或替换后刷新。",
  WEB_SEARCH_RUNTIME_INVALID: "搜索组件无法启动，请检查环境。",
  WEB_SEARCH_RUNTIME_FAILED: "搜索组件运行异常，请重试。",
  WEB_SEARCH_DSH_BRIDGE_MISSING: "未连接本机搜索插件。请使用搜索插件入口重新打开桌宠。",
  WEB_SEARCH_DSH_BRIDGE_UNAVAILABLE: "无法连接本机搜索插件。请确认插件正在运行。",
  WEB_SEARCH_DSH_BRIDGE_AUTH_FAILED: "本机搜索插件拒绝连接。请通过插件入口重新打开桌宠。",
  WEB_SEARCH_DSH_SCOPE_UNAVAILABLE: "搜索账号尚未就绪，请检查插件中的账号状态。",
  WEB_SEARCH_ACCOUNT_REQUIRED: "CodeBuddy 登录已失效，请通过搜索插件重新登录。",
  WEB_SEARCH_CREDENTIAL_STORE_FAILED: "无法读取安全保存的搜索账号，请检查 Windows 凭据管理器后重试。",
  WEB_SEARCH_NETWORK_FAILED: "无法连接到搜索服务。请检查网络或代理设置后重试。",
  WEB_SEARCH_TIMEOUT: "搜索请求超时，请检查网络连接后重试。",
  WEB_SEARCH_RATE_LIMITED: "搜索请求频率超限，请稍后再试。",
  WEB_SEARCH_BLOCKED: "搜索请求被拦截，请稍后再试。",
  WEB_SEARCH_RESPONSE_INVALID: "搜索服务返回异常响应，请稍后再试。",
  WEB_SEARCH_AUTHORIZATION_CHANGED: "测试期间搜索授权发生改变，请刷新状态。",
  WEB_SEARCH_STOPPED: "搜索服务未运行，请重启应用后重试。",
  BROWSER_NOT_CONFIGURED: "启用浏览器以使用内置连接器，或在高级连接设置中指定组件。",
  BROWSER_NOT_ENABLED: "浏览器访问已关闭。",
  BROWSER_SETTINGS_INVALID: "保存的浏览器设置无效，请检查高级连接设置或使用内置组件。",
  BROWSER_SETTINGS_UNREADABLE: "无法读取浏览器设置，请检查本地数据权限后刷新。",
  BROWSER_SETTINGS_WRITE_FAILED: "无法保存浏览器设置，已保留你的输入。",
  BROWSER_SETTINGS_CHANGED: "浏览器设置已在其他位置修改，请刷新后再试。",
  BROWSER_DEPENDENCY_MISSING: "缺少浏览器组件，请在高级连接设置中配置有效路径。",
  BROWSER_PROFILE_MISSING: "指定的 Chrome 配置目录不存在，请检查高级设置。",
  BROWSER_SETUP_REQUIRED: "请在高级连接设置中检查浏览器组件与配置目录。",
  BROWSER_CONNECTION_FAILED: "无法连接到 Chrome。请保持 Chrome 开启并允许远程调试，同意连接提示后重新连接。",
  BROWSER_CONNECTION_TIMEOUT: "Chrome 响应超时，请确认连接提示后重连。",
  BROWSER_CONNECTION_CLOSED: "与 Chrome 的连接已断开，请重新连接。",
  BROWSER_SERVER_VERSION_UNSUPPORTED: "浏览器连接器版本与当前应用不匹配，请使用随附组件。",
  BROWSER_SERVER_TOOLS_MISSING: "浏览器连接器不完整，请修复或替换。",
  BROWSER_AUTHORIZATION_CHANGED: "测试期间浏览器授权改变，请刷新状态。",
  BROWSER_STOPPED: "浏览器服务未运行，请重启应用。",
  SETTINGS_INVALID_INPUT: "请检查连接路径后重试。",
  SETTINGS_TIMEOUT: "操作超时，请刷新状态后重试。",
  WEB_ACCESS_SETTINGS_UNAVAILABLE: "无法读取或保存网络访问设置，请刷新重试。",
};

function explanation(code, fallback) {
  return code ? ERROR_TEXT[code] || fallback : "";
}

function statusText(state, service) {
  if (!state) return "正在读取…";
  if (state.errorCode && state.errorCode !== "WEB_SEARCH_NOT_ENABLED" && state.errorCode !== "BROWSER_NOT_ENABLED"
      && state.errorCode !== "WEB_SEARCH_NOT_CONFIGURED" && state.errorCode !== "BROWSER_NOT_CONFIGURED") return "需要关注";
  if (!state.configured) return "未配置";
  if (!state.enabled) return "已关闭";
  if (state.checkSucceeded === true) return service === "browser" ? "上次测试连接正常" : "上次测试通过";
  return state.ready ? "可进行测试" : "需要配置";
}

function readSnapshot(value) {
  if (!value || typeof value !== "object" || Array.isArray(value)) throw new Error("WEB_ACCESS_SETTINGS_UNAVAILABLE");
  for (const item of [value.search, value.browser]) {
    if (!item || typeof item !== "object" || typeof item.configured !== "boolean" || typeof item.enabled !== "boolean"
        || typeof item.ready !== "boolean" || (item.errorCode != null && typeof item.errorCode !== "string")
        || (item.checkSucceeded != null && typeof item.checkSucceeded !== "boolean")) throw new Error("WEB_ACCESS_SETTINGS_UNAVAILABLE");
  }
  if (typeof value.browser.nodePath !== "string" || typeof value.browser.serverPath !== "string"
      || (value.browser.userDataDirectory != null && typeof value.browser.userDataDirectory !== "string"))
    throw new Error("WEB_ACCESS_SETTINGS_UNAVAILABLE");
  if (!["duckduckgo", "agent-reach-exa", "duckduckgo-with-exa-fallback", "dsh-codebuddy"].includes(value.search.provider))
    throw new Error("WEB_ACCESS_SETTINGS_UNAVAILABLE");
  return value;
}

export async function mount(container, context) {
  const style = document.createElement("link");
  style.rel = "stylesheet";
  style.href = new URL("./web-access.css", import.meta.url).href;
  document.head.append(style);
  container.innerHTML = MARKUP;
  const root = container.querySelector(".web-access-page");
  const find = selector => root.querySelector(selector);
  const form = find("[data-browser-form]");
  let snapshot = null, disposed = false, busy = false, dirty = false, feedback = "", actionError = "";
  const advanced = find(".web-access-advanced");
  advanced.open = context.state?.advancedOpen === true;

  function render() {
    if (disposed) return;
    root.setAttribute("aria-busy", String(busy));
    for (const control of root.querySelectorAll("button,input")) control.disabled = busy || !snapshot;
    find("[data-reload]").disabled = busy;
    for (const name of ["search", "browser"]) {
      const state = snapshot?.[name];
      const badge = find(`[data-${name}-state]`);
      badge.textContent = statusText(state, name);
      badge.dataset.tone = state?.checkSucceeded === true && !state.errorCode ? "good" : state?.errorCode && state.enabled ? "attention" : "neutral";
      find(`[data-${name}-detail]`).textContent = state ? explanation(state.errorCode,
        "服务无法完成请求。请刷新状态后重试。")
        || (state.ready && state.checkSucceeded == null ? "配置已就绪。可以运行测试以检查当前连接。"
          : name === "browser" && state.checkSucceeded === true ? "Chrome 在上次测试时响应正常。如果会话已关闭，请重新连接。" : "") : "正在读取设置…";
      const checked = Date.parse(state?.checkedAtUtc || "");
      find(`[data-${name}-checked]`).textContent = Number.isFinite(checked)
        ? `上次测试于 ${new Date(checked).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" })}。` : "";
      find(`[data-${name}-test]`).disabled = busy || !state?.ready || (name === "browser" && dirty);
      find(`[data-${name}-toggle]`).textContent = name === "browser" && state?.enabled && !state?.visualEnabled
        ? "升级浏览器访问权限" : state?.enabled ? "关闭" : name === "search" ? "启用网页搜索" : "允许读取浏览器页面";
      if (name === "search" && state?.errorCode === "WEB_SEARCH_CONFIG_INVALID")
        find("[data-search-toggle]").textContent = "修复配置并启用";
    }
    if (snapshot) {
      const { enabled, enableProvider } = snapshot.search;
      const provider = enabled ? snapshot.search.provider : enableProvider || snapshot.search.provider;
      const dsh = provider === "dsh-codebuddy";
      const legacy = enabled && provider !== "duckduckgo-with-exa-fallback";
      find("[data-search-recipient]").textContent = dsh
        ? "本机搜索插件 · 搜索词会发给腾讯 CodeBuddy。请只搜索公开信息。"
        : legacy
        ? `当前仅授权 ${provider === "agent-reach-exa" ? "Exa" : "DuckDuckGo"}。关闭后重新启用，可授权${enableProvider === "dsh-codebuddy" ? "本机 CodeBuddy 搜索" : "自动备用搜索"}。`
        : "搜索词会先发给 DuckDuckGo。遇到限流或拦截时，会通过本机 Agent Reach 再向 Exa 搜索一次。";
      if (dsh && !enabled && snapshot.search.errorCode === "WEB_SEARCH_NOT_CONFIGURED")
        find("[data-search-detail]").textContent = "启用后可测试本机 CodeBuddy 搜索。";
    }
    find("[data-browser-reconnect]").disabled = busy || !snapshot?.browser.ready || dirty;
    find("[data-browser-toggle]").disabled = busy || !snapshot || dirty;
    if (snapshot && !dirty) {
      form.elements.nodePath.value = snapshot.browser.nodePath;
      form.elements.serverPath.value = snapshot.browser.serverPath;
      form.elements.userDataDirectory.value = snapshot.browser.userDataDirectory || "";
    }
    find("[data-browser-save]").disabled = busy || !snapshot || !dirty;
    find("[data-dirty]").hidden = !dirty;
    find("[data-visual-state]").textContent = snapshot?.browser.enabled && !snapshot.browser.visualEnabled
      ? "当前浏览器授权仅涵盖文本。升级后可包含图像；已有授权和变更的连接不会自动扩展。"
      : "浏览器访问包含文本和按需画面。Chrome 可能会另行提示确认连接。";
    find("[data-feedback]").textContent = feedback;
    find("[data-error]").textContent = actionError;
    find("[data-error]").hidden = !actionError;
  }

  async function act(command, payload = {}) {
    if (disposed || busy) return;
    busy = true;
    actionError = "";
    feedback = command.endsWith("check") || command.endsWith("reconnect") ? "正在测试连接…" : "";
    render();
    try {
      const next = readSnapshot(await context.request(command, payload));
      if (disposed) return;
      snapshot = next;
      if (command === "webAccess.browser.save" || command === "webAccess.browser.useBundled") dirty = false;
      feedback = command === "webAccess.browser.save" ? "连接设置已保存。"
        : command === "webAccess.browser.useBundled" ? "已选用内置浏览器组件。"
        : command.endsWith("setEnabled") ? "设置已保存。"
        : command.endsWith("check") || command.endsWith("reconnect") ? "连接检查完成。" : "";
    } catch (error) {
      if (!disposed) {
        actionError = explanation(error?.message, "操作无法完成。已保留你的输入；请刷新后重试。");
        feedback = "";
      }
    } finally {
      busy = false;
      render();
    }
  }

  find("[data-search-toggle]").addEventListener("click", () => {
    if (snapshot) void act("webAccess.search.setEnabled", { enabled: !snapshot.search.enabled });
  });
  find("[data-search-test]").addEventListener("click", () => { void act("webAccess.search.check"); });
  find("[data-browser-toggle]").addEventListener("click", () => {
    if (!snapshot || dirty) return;
    if (!snapshot.browser.configured) void act("webAccess.browser.useBundled");
    else void act("webAccess.browser.setEnabled", { enabled: !snapshot.browser.enabled || !snapshot.browser.visualEnabled });
  });
  find("[data-browser-test]").addEventListener("click", () => { void act("webAccess.browser.check"); });
  find("[data-browser-reconnect]").addEventListener("click", () => { void act("webAccess.browser.reconnect"); });
  find("[data-browser-bundled]").addEventListener("click", () => { void act("webAccess.browser.useBundled"); });
  find("[data-reload]").addEventListener("click", () => { void act("webAccess.get"); });
  form.addEventListener("input", () => { dirty = true; feedback = ""; render(); });
  form.addEventListener("submit", event => {
    event.preventDefault();
    if (dirty && !busy) void act("webAccess.browser.save", {
      nodePath: form.elements.nodePath.value.trim(), serverPath: form.elements.serverPath.value.trim(),
      userDataDirectory: form.elements.userDataDirectory.value.trim() || null,
    });
  });

  function dispose() {
    if (disposed) return;
    disposed = true;
    context.signal?.removeEventListener("abort", dispose);
    for (const control of root.querySelectorAll("button,input")) control.disabled = true;
    style.remove();
  }
  dispose.getState = () => ({
    advancedOpen: advanced.open,
    ...(dirty ? { nodePath: form.elements.nodePath.value, serverPath: form.elements.serverPath.value,
      userDataDirectory: form.elements.userDataDirectory.value, dirty: true } : {}),
  });
  context.signal?.addEventListener("abort", dispose, { once: true });
  if (context.signal?.aborted) dispose();
  render();
  await act("webAccess.get");
  if (!disposed && context.state?.dirty === true) {
    for (const field of ["nodePath", "serverPath", "userDataDirectory"])
      if (typeof context.state[field] === "string") form.elements[field].value = context.state[field];
    dirty = true;
    render();
  }
  return dispose;
}
