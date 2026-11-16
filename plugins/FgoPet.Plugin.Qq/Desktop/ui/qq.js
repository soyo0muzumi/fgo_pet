const ICONS = {
  external: `<svg class="qq-icon qq-icon--sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M15 3h6v6"/><path d="M10 14 21 3"/><path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/></svg>`,
  eye: `<svg class="qq-icon qq-icon--sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7-10-7-10-7z"/><circle cx="12" cy="12" r="3"/></svg>`,
  eyeOff: `<svg class="qq-icon qq-icon--sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M10.7 5.1A10.9 10.9 0 0 1 12 5c6.5 0 10 7 10 7a16.8 16.8 0 0 1-3.3 4.3"/><path d="M6.6 6.6A17 17 0 0 0 2 12s3.5 7 10 7a10.4 10.4 0 0 0 5.4-1.6"/><path d="M2 2l20 20"/></svg>`,
  copy: `<svg class="qq-icon qq-icon--sm" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg>`
};

const PAIRING_WINDOW_MS = 5 * 60 * 1000;

const MARKUP = `
  <div class="qq-page settings-page-body" data-state="loading">
    <header class="qq-header">
      <p class="qq-lead" data-lead>通过 QQ 官方机器人私聊与桌宠继续同一段对话，无需自建公网服务器。</p>
      <div class="qq-header-meta" data-header-meta hidden>
        <span class="qq-badge qq-badge--brand" data-bot-badge></span>
      </div>
    </header>

    <div class="qq-banner qq-banner--error" role="alert" data-read-error hidden>
      <p class="qq-banner-text"><span class="qq-banner-title">读取失败</span>无法获取 QQ 连接状态，请确认桌宠服务已就绪。</p>
      <div class="qq-banner-actions">
        <button class="qq-btn qq-btn--sm" type="button" data-retry>重试读取</button>
      </div>
    </div>

    <div class="qq-banner" data-loading-banner>
      <p class="qq-banner-text">正在读取 QQ 连接配置…</p>
    </div>

    <div class="qq-steps-shell" data-steps hidden>
      <div class="qq-steps-compact" data-steps-compact>
        <span class="qq-steps-compact-count" data-steps-compact-label>第 1 步，共 3 步</span>
        <span class="qq-steps-compact-name" data-steps-compact-name>准备机器人</span>
        <span class="qq-steps-dots" aria-hidden="true">
          <span class="qq-steps-dot" data-step-dot="0"></span>
          <span class="qq-steps-dot" data-step-dot="1"></span>
          <span class="qq-steps-dot" data-step-dot="2"></span>
        </span>
      </div>
      <ol class="qq-stepper" aria-label="QQ 首次配置步骤" data-steps-list>
        <li class="qq-step-item" data-step-item="0">
          <button class="qq-step-btn" type="button" data-step-nav="0">
            <span class="qq-step-index" data-step-badge="0">1</span>
            <span class="qq-step-copy">
              <span class="qq-step-label">准备机器人</span>
              <span class="qq-step-state" data-step-state="0">开放平台获取</span>
            </span>
          </button>
        </li>
        <li class="qq-step-item" data-step-item="1">
          <button class="qq-step-btn" type="button" data-step-nav="1">
            <span class="qq-step-index" data-step-badge="1">2</span>
            <span class="qq-step-copy">
              <span class="qq-step-label">填写凭据</span>
              <span class="qq-step-state" data-step-state="1">本机安全存储</span>
            </span>
          </button>
        </li>
        <li class="qq-step-item" data-step-item="2">
          <button class="qq-step-btn" type="button" data-step-nav="2">
            <span class="qq-step-index" data-step-badge="2">3</span>
            <span class="qq-step-copy">
              <span class="qq-step-label">配对与连接</span>
              <span class="qq-step-state" data-step-state="2">私聊发送配对码</span>
            </span>
          </button>
        </li>
      </ol>
    </div>

    <section class="qq-panel" aria-labelledby="qq-prep-heading" data-preparation hidden>
      <div class="qq-panel-head">
        <div class="qq-panel-title-group">
          <h2 class="qq-panel-title" id="qq-prep-heading">第 1 步 · 准备 QQ 官方机器人</h2>
          <p class="qq-panel-sub">完成以下准备后，将 App ID 与 App Secret 加密写入本机 Windows 凭据管理器。</p>
        </div>
      </div>

      <ol class="qq-checklist">
        <li class="qq-check-item">
          <span class="qq-check-num" aria-hidden="true">01</span>
          <div class="qq-check-body">
            <span class="qq-check-title">在 QQ 开放平台创建或打开机器人应用</span>
            <span class="qq-check-desc">仅支持官方 QQ 机器人通道，桌宠会自动建立安全出站连接，无需配置公网 Webhook。</span>
          </div>
        </li>
        <li class="qq-check-item">
          <span class="qq-check-num" aria-hidden="true">02</span>
          <div class="qq-check-body">
            <span class="qq-check-title">在「开发 → 开发设置」复制 App ID 与 App Secret</span>
            <span class="qq-check-desc">App ID 为纯数字应用编号；App Secret 仅在首次生成或重置后显示一次，请妥善复制。</span>
          </div>
        </li>
        <li class="qq-check-item">
          <span class="qq-check-num" aria-hidden="true">03</span>
          <div class="qq-check-body">
            <span class="qq-check-title">确认你能在 QQ 中向机器人发送私聊消息</span>
            <span class="qq-check-desc">机器人处于开发测试阶段时，请先在开放平台「沙盒配置」将当前 QQ 号加入测试成员名单。</span>
          </div>
        </li>
      </ol>
      <div class="qq-actions">
        <button class="qq-btn qq-btn--primary" type="button" data-have-bot>
          <span data-btn-label>我已拿到凭据，去填写</span>
        </button>
        <a class="qq-btn" href="https://q.qq.com/" target="_blank" rel="noopener noreferrer">
          <span>打开 QQ 开放平台</span>${ICONS.external}
        </a>
      </div>
    </section>

    <section class="qq-panel" aria-labelledby="qq-cred-heading" data-credentials-step hidden>
      <div class="qq-panel-head">
        <div class="qq-panel-title-group">
          <h2 class="qq-panel-title" id="qq-cred-heading">第 2 步 · 填写并保存机器人凭据</h2>
          <p class="qq-panel-sub">在 QQ 开放平台「开发 → 开发设置」页面可找到这两项信息，密钥由 Windows 凭据管理器加密保存。</p>
        </div>
      </div>
      <div data-credentials-inline-slot>
        <form class="qq-form" data-credentials aria-label="QQ 机器人凭据" hidden novalidate>
          <div class="qq-field">
            <div class="qq-label-row">
              <label class="qq-label-title" for="qq-app-id">App ID</label>
              <span class="qq-label-hint">1~32 位纯数字</span>
            </div>
            <div class="qq-input-wrap">
              <input id="qq-app-id" class="qq-input qq-input--mono" name="appId" type="text" inputmode="numeric" maxlength="32" autocomplete="off" placeholder="例如 102030405" aria-describedby="qq-appid-help">
            </div>
            <p id="qq-appid-help" class="qq-help" data-appid-help>位于 QQ 开放平台「开发 → 开发设置 → 机器人 AppID」。</p>
          </div>

          <div class="qq-field">
            <div class="qq-label-row">
              <label class="qq-label-title" for="qq-app-secret">App Secret</label>
              <span class="qq-label-hint">只写不回显</span>
            </div>
            <div class="qq-input-wrap">
              <input id="qq-app-secret" class="qq-input qq-input--mono qq-input--with-action" name="appSecret" type="password" autocomplete="new-password" maxlength="4096" placeholder="粘贴机器人 App Secret" aria-describedby="qq-secret-state">
              <button class="qq-input-eye" type="button" data-toggle-secret aria-pressed="false" aria-label="显示输入的密钥">
                <span data-eye-open>${ICONS.eye}</span>
                <span data-eye-closed hidden>${ICONS.eyeOff}</span>
              </button>
            </div>
            <p id="qq-secret-state" class="qq-help" data-secret-state></p>
          </div>

          <div class="qq-banner qq-banner--warn" data-dirty hidden>
            <p class="qq-banner-text" data-dirty-text>保存凭据会停止当前连接；若更换 App ID，需重新完成配对。</p>
          </div>

          <div class="qq-banner qq-banner--error" role="alert" data-step-error="credentials" hidden>
            <p class="qq-banner-text" data-step-error-text="credentials"></p>
            <div class="qq-banner-actions" data-step-error-actions="credentials"></div>
          </div>

          <div class="qq-actions qq-actions--between">
            <button class="qq-btn" type="button" data-bot-back><span data-btn-label>上一步</span></button>
            <button class="qq-btn qq-btn--primary" type="submit" data-save disabled>
              <span data-btn-label>保存凭据并继续</span>
            </button>
          </div>
        </form>
      </div>
    </section>

    <section class="qq-panel qq-panel--hero" aria-labelledby="qq-connection-heading" data-connection-panel data-panel-paired="false" data-panel-enabled="false" hidden>
      <div class="qq-panel-head">
        <div class="qq-panel-title-group">
          <h2 class="qq-panel-title" id="qq-connection-heading" data-connection-heading>第 3 步 · 私聊配对与连接</h2>
          <p class="qq-panel-sub" data-connection-sub></p>
          <p class="qq-help" data-paired hidden></p>
        </div>
        <div class="qq-panel-head-actions">
          <span class="qq-status-pill" data-connection-pill data-tone="neutral" data-pulse="false">
            <span class="qq-dot" aria-hidden="true"></span>
            <span data-connection role="status" aria-live="polite">正在读取…</span>
          </span>
        </div>
      </div>

      <p class="qq-help" data-pairing-hint>请先在桌宠主界面选好想要对话的角色和项目；配对成功后，QQ 私聊将直接接入该角色。</p>

      <div class="qq-pairing" data-pairing hidden>
        <div class="qq-pairing-top">
          <label class="qq-pairing-label" for="qq-pairing-code">请在 QQ 私聊中发送下方配对码给机器人</label>
          <p class="qq-pairing-expiry" data-pairing-expiry></p>
        </div>
        <div class="qq-pairing-code-row">
          <output id="qq-pairing-code" class="qq-pairing-code" data-pairing-code></output>
          <button class="qq-btn" type="button" data-copy-code>${ICONS.copy}<span data-btn-label>复制配对码</span></button>
        </div>
        <div class="qq-expiry-track" aria-hidden="true">
          <div class="qq-expiry-fill" data-pairing-meter></div>
        </div>
        <ol class="qq-pairing-guide">
          <li>在 QQ 打开机器人私聊窗口（沙盒期需用白名单 QQ 号）。</li>
          <li>发送上方 <code>FGO-...</code> 配对码给机器人，无需指令前缀。</li>
          <li>验证通过后本页自动转为已连接（单码最多试 3 次）。</li>
        </ol>
      </div>

      <div class="qq-banner qq-banner--ok" role="status" aria-live="polite" data-step-feedback="connection" hidden>
        <p class="qq-banner-text" data-step-feedback-text="connection"></p>
      </div>

      <div class="qq-banner qq-banner--error" role="alert" data-step-error="connection" hidden>
        <p class="qq-banner-text" data-step-error-text="connection"></p>
        <div class="qq-banner-actions" data-step-error-actions="connection"></div>
      </div>

      <div class="qq-actions" data-connection-actions>
        <button class="qq-btn qq-btn--primary" type="button" data-pair disabled hidden>
          <span data-btn-label>生成配对码并连接</span>
        </button>
        <button class="qq-btn" type="button" data-toggle disabled hidden>
          <span data-btn-label>开启连接</span>
        </button>
        <button class="qq-btn" type="button" data-step-edit-cred hidden>
          <span data-btn-label>修改凭据</span>
        </button>
        <button class="qq-btn" type="button" data-edit-bot hidden>
          <span data-btn-label>修改机器人凭据</span>
        </button>
      </div>
    </section>

    <section class="qq-panel" aria-labelledby="qq-conversation-heading" data-conversation-panel hidden>
      <div class="qq-panel-head">
        <div class="qq-panel-title-group">
          <h2 class="qq-panel-title" id="qq-conversation-heading">当前对话绑定</h2>
          <p class="qq-panel-sub">QQ 私聊固定响应下方角色与项目；重新绑定会开启新对话，不影响历史记录。</p>
        </div>
      </div>

      <dl class="qq-meta-list" data-binding-meta>
        <div class="qq-meta-row">
          <dt class="qq-meta-key">绑定角色</dt>
          <dd class="qq-meta-val" data-meta-role>未绑定</dd>
        </div>
        <div class="qq-meta-row">
          <dt class="qq-meta-key">所属项目</dt>
          <dd class="qq-meta-val" data-meta-project>默认工作区</dd>
        </div>
        <div class="qq-meta-row">
          <dt class="qq-meta-key">会话模式</dt>
          <dd class="qq-meta-val"><span class="qq-badge" data-meta-mode>待绑定</span></dd>
        </div>
      </dl>

      <p class="qq-help" data-binding></p>

      <div class="qq-banner qq-banner--ok" role="status" aria-live="polite" data-step-feedback="conversation" hidden>
        <p class="qq-banner-text" data-step-feedback-text="conversation"></p>
      </div>

      <div class="qq-banner qq-banner--error" role="alert" data-step-error="conversation" hidden>
        <p class="qq-banner-text" data-step-error-text="conversation"></p>
        <div class="qq-banner-actions" data-step-error-actions="conversation"></div>
      </div>

      <div class="qq-actions">
        <button class="qq-btn" type="button" data-bind disabled>
          <span data-btn-label>绑定当前角色和项目</span>
        </button>
      </div>
    </section>

    <details class="qq-reset" hidden>
      <summary class="qq-reset-summary">配对变更与重置选项</summary>
      <div class="qq-reset-body">
        <div class="qq-maint-row" data-repair-row hidden>
          <div class="qq-maint-copy">
            <p class="qq-maint-title">重新配对 QQ 账号</p>
            <p class="qq-maint-desc">更换发送消息的 QQ 号或重新开始配对；会立即解除当前账号及对话绑定。</p>
          </div>
          <button class="qq-btn qq-btn--sm" type="button" data-repair-trigger disabled>重新配对</button>
        </div>
        <div class="qq-maint-row qq-maint-row--danger">
          <div class="qq-maint-copy">
            <p class="qq-maint-title">清除机器人配置与配对</p>
            <p class="qq-maint-desc">删除 Windows 凭据管理器中的 App Secret，并清除本机 App ID 与配对记录；本地对话记录会保留。</p>
          </div>
          <button class="qq-btn qq-btn--sm qq-btn--danger" type="button" data-reset disabled>清除设置与配对</button>
        </div>
      </div>
    </details>

    <dialog class="qq-dialog qq-dialog--drawer" aria-labelledby="qq-drawer-title" data-credentials-dialog>
      <div class="qq-dialog-head">
        <div>
          <h2 class="qq-dialog-title" id="qq-drawer-title">编辑 QQ 机器人凭据</h2>
          <p class="qq-dialog-sub">修改将加密写入本机 Windows 凭据管理器</p>
        </div>
        <button class="qq-dialog-close" type="button" aria-label="关闭抽屉" data-drawer-close>×</button>
      </div>
      <div class="qq-dialog-body" data-credentials-drawer-slot></div>
    </dialog>

    <dialog class="qq-dialog qq-dialog--confirm" aria-labelledby="qq-repair-title" data-repair-dialog>
      <div class="qq-dialog-head">
        <div>
          <h2 class="qq-dialog-title" id="qq-repair-title">确定要重新配对 QQ 账号吗？</h2>
          <p class="qq-dialog-sub">将立即失效旧账号授权并创建新配对码</p>
        </div>
        <button class="qq-dialog-close" type="button" aria-label="关闭弹窗" data-repair-close>×</button>
      </div>
      <div class="qq-dialog-body">
        <p class="qq-dialog-copy">继续后将立即执行以下变更：</p>
        <ul class="qq-dialog-list">
          <li>解除当前已配对 QQ 账号与机器人的授权关系。</li>
          <li>清空当前 QQ 对话绑定，并生成新的 5 分钟一次性配对码。</li>
          <li>请确保桌宠当前已选择希望绑定的目标角色与项目。</li>
        </ul>
      </div>
      <div class="qq-dialog-footer">
        <button class="qq-btn" type="button" data-repair-cancel>取消</button>
        <button class="qq-btn qq-btn--primary" type="button" data-repair-accept>继续并生成配对码</button>
      </div>
    </dialog>

    <dialog class="qq-dialog qq-dialog--confirm" aria-labelledby="qq-reset-title" data-reset-dialog>
      <div class="qq-dialog-head">
        <div>
          <h2 class="qq-dialog-title" id="qq-reset-title">确认清除 QQ 机器人设置？</h2>
          <p class="qq-dialog-sub">此操作将撤销本地凭据与已配对状态</p>
        </div>
        <button class="qq-dialog-close" type="button" aria-label="关闭弹窗" data-reset-close>×</button>
      </div>
      <div class="qq-dialog-body" data-reset-confirm>
        <p class="qq-dialog-copy">确认后将断开连接并清除以下本机状态（不会删除已保存的历史对话）：</p>
        <ul class="qq-dialog-list">
          <li>从 Windows 凭据管理器中删除已保存的 App Secret。</li>
          <li>清空当前机器人的 App ID 配置与已配对 QQ 账号。</li>
          <li>回到首次引导向导，之后需要重新填入凭据并配对。</li>
        </ul>
      </div>
      <div class="qq-dialog-footer">
        <button class="qq-btn" type="button" data-reset-cancel>取消</button>
        <button class="qq-btn qq-btn--danger-solid" type="button" data-reset-accept disabled>确认清除</button>
      </div>
    </dialog>
  </div>`;

const STATES = {
  unconfigured: "需要配置机器人",
  disabled: "已断开",
  disconnected: "已断开",
  unpaired: "待配对",
  pairing: "等待 QQ 消息",
  connecting: "正在连接…",
  reconnecting: "正在重连…",
  connected: "已连接",
  ready: "已连接",
  faulted: "连接失败",
  stopped: "已断开"
};

function snapshotFrom(value) {
  if (!value || typeof value !== "object" || Array.isArray(value)
      || typeof value.appId !== "string" || typeof value.hasSecret !== "boolean"
      || typeof value.enabled !== "boolean" || typeof value.isPaired !== "boolean"
      || typeof value.state !== "string"
      || (value.errorCode != null && typeof value.errorCode !== "string")
      || (value.pairingCode != null && typeof value.pairingCode !== "string")
      || (value.pairingExpiresAt != null && typeof value.pairingExpiresAt !== "string")
      || (value.binding != null && (typeof value.binding !== "object" || Array.isArray(value.binding))))
    throw new Error("QQ_SETTINGS_UNAVAILABLE");
  return value;
}

function stateTone(state, readFailed, hasError) {
  if (readFailed || state === "faulted" || hasError) return { tone: "danger", pulse: false };
  if (state === "connected" || state === "ready") return { tone: "ok", pulse: false };
  if (state === "pairing" || state === "connecting" || state === "reconnecting") return { tone: "warn", pulse: true };
  return { tone: "neutral", pulse: false };
}

function classifyErrorScope(code, command, snapshot) {
  if (!code) return null;
  if (code === "SETTINGS_INVALID_INPUT"
      || code === "QQ_CONFIG_INVALID"
      || code === "QQ_CONFIGURATION_INVALID"
      || code === "QQ_APP_ID_INVALID"
      || code === "QQ_SECRET_REQUIRED"
      || code.includes("CREDENTIAL")
      || code.includes("SECRET")
      || code.includes("AUTH")
      || code.includes("TOKEN")
      || code === "QQ_GATEWAY_ACCESS_DENIED"
      || code === "QQ_GATEWAY_CONFIGURATION_INVALID") {
    return "credentials";
  }
  if (command === "qq.bindCurrentConversation") return "conversation";
  if (!snapshot?.isPaired) return "pairing";
  return "connection";
}

function errorText(code) {
  if (!code) return "";
  if (code === "SETTINGS_INVALID_INPUT" || code === "QQ_CONFIG_INVALID"
      || code === "QQ_CONFIGURATION_INVALID" || code === "QQ_APP_ID_INVALID")
    return "请检查 App ID（1~32 位纯数字）与 App Secret 格式后重试。";
  if (code === "QQ_SECRET_REQUIRED")
    return "当前缺少有效密钥：新填或更换 App ID 时必须同时提供 App Secret。";
  if (code === "QQ_CREDENTIAL_MISSING")
    return "本机 Windows 凭据管理器中未找到该 App Secret，请重新输入并保存。";
  if (code === "QQ_CREDENTIAL_UNAVAILABLE")
    return "无法访问 Windows 凭据管理器，请检查系统凭据服务后重试。";
  if (code === "QQ_AUTHENTICATION_FAILED" || code === "QQ_GATEWAY_ACCESS_DENIED"
      || code === "QQ_GATEWAY_CONFIGURATION_INVALID" || code.includes("TOKEN"))
    return "QQ 开放平台鉴权失败：请核对 App ID 与 App Secret 是否一致，并确认机器人处于可用状态。";
  if (code === "QQ_CONVERSATION_REQUIRED" || code === "QQ_SCOPE_CHANGED" || code === "QQ_HOST_NOT_READY")
    return "请先在 FGO Pet 桌面主界面选中要对话的角色和项目，再点击重试。";
  if (code === "QQ_PAIRING_EXPIRED")
    return "配对码已超过 5 分钟有效期，请重新生成配对码。";
  if (code === "QQ_PAIRING_ATTEMPTS_EXCEEDED")
    return "连续配对失败已达上限（3 次），请重新生成新的配对码。";
  if (code === "QQ_PAIRING_REQUIRED")
    return "尚未完成 QQ 账号配对，请先用配对码完成绑定。";
  if (code === "QQ_RATE_LIMITED")
    return "请求过于频繁，已被 QQ 平台短暂限流，请稍后再试。";
  if (code.includes("GATEWAY") || code.includes("CONNECT") || code.includes("TRANSPORT")
      || code.includes("SEND") || code.includes("TIMEOUT"))
    return "连接 QQ 开放平台网关失败，请检查本机网络或代理设置后重试。";
  if (code.includes("STORAGE") || code.includes("STATE"))
    return "无法读写本机 QQ 配置状态，请检查应用数据目录权限。";
  if (code.includes("PAIR"))
    return "配对操作未能完成，请重新生成配对码后重试。";
  return "QQ 操作未能完成，请检查机器人设置与网络连接后重试。";
}

function formatRemaining(expiresMs) {
  const remaining = Math.max(0, Math.ceil((expiresMs - Date.now()) / 1000));
  const mins = Math.floor(remaining / 60);
  const secs = String(remaining % 60).padStart(2, "0");
  return `剩余 ${mins}:${secs} · 请勿分享配对码`;
}

function setBtnLabel(btn, text) {
  const span = btn?.querySelector("[data-btn-label]");
  if (span) span.textContent = text;
  else if (btn) btn.textContent = text;
}

export async function mount(container, context) {
  const style = document.createElement("link");
  style.rel = "stylesheet";
  style.href = new URL("./qq.css", import.meta.url).href;
  document.head.append(style);
  container.innerHTML = MARKUP;

  const root = container.querySelector(".qq-page");
  const find = selector => root.querySelector(selector);
  const form = find("[data-credentials]");
  const appId = form.elements.appId;
  const appSecret = form.elements.appSecret;
  const toggleSecretBtn = find("[data-toggle-secret]");
  const save = find("[data-save]");
  const pair = find("[data-pair]");
  const toggle = find("[data-toggle]");
  const bind = find("[data-bind]");
  const reset = find("[data-reset]");
  const repairTrigger = find("[data-repair-trigger]");
  const haveBot = find("[data-have-bot]");
  const editBotBtn = find("[data-edit-bot]");
  const stepEditCredBtn = find("[data-step-edit-cred]");
  const inlineSlot = find("[data-credentials-inline-slot]");
  const drawerSlot = find("[data-credentials-drawer-slot]");
  const credDialog = find("[data-credentials-dialog]");
  const repairDialog = find("[data-repair-dialog]");
  const resetDialog = find("[data-reset-dialog]");

  let disposed = false;
  let reading = false;
  let busy = false;
  let dirty = false;
  let readFailed = false;
  let explicitStep = null;
  let drawerOpen = false;
  let drawerOpener = null;
  let repairOpener = null;
  let resetOpener = null;
  let lastCommand = "";
  let actionErrorCode = "";
  let dismissedSnapshotError = "";
  let feedbackScope = "";
  let feedback = "";
  let lastExpiry = 0;
  let pairingExpired = false;
  let copyingCode = null;
  let copied = false;
  let generation = 0;
  let pollTimer = 0;
  let countdownTimer = 0;
  let snapshot = null;

  function setSecretVisible(visible) {
    appSecret.type = visible ? "text" : "password";
    toggleSecretBtn.setAttribute("aria-pressed", visible ? "true" : "false");
    toggleSecretBtn.setAttribute("aria-label", visible ? "隐藏输入的密钥" : "显示输入的密钥");
    find("[data-eye-open]").hidden = visible;
    find("[data-eye-closed]").hidden = !visible;
  }

  function clearSecretDraft() {
    appSecret.value = "";
    setSecretVisible(false);
  }

  function activeWizardStep(available) {
    if (!available || snapshot.isPaired) return -1;
    if (explicitStep === 0 || explicitStep === 1) return explicitStep;
    if (explicitStep === 2 && snapshot.hasSecret) return 2;
    return snapshot.hasSecret ? 2 : 0;
  }

  function currentExpiresMs() {
    const ms = Date.parse(snapshot?.pairingExpiresAt || "");
    return Number.isFinite(ms) ? ms : 0;
  }

  function closeModalSafe(dialog, opener) {
    if (dialog.open) dialog.close();
    if (!disposed && opener && opener.isConnected && !opener.hidden && !opener.disabled) {
      opener.focus();
    }
  }

  function syncFormContainer() {
    const targetParent = drawerOpen ? drawerSlot : inlineSlot;
    if (form.parentElement !== targetParent) targetParent.append(form);
  }

  function clearStepBanner(scope) {
    const box = find(`[data-step-error="${scope}"]`);
    if (box) box.hidden = true;
    const actions = find(`[data-step-error-actions="${scope}"]`);
    if (actions) actions.replaceChildren();
  }

  function renderStepError(scope, message, buttons) {
    const box = find(`[data-step-error="${scope}"]`);
    const text = find(`[data-step-error-text="${scope}"]`);
    const actions = find(`[data-step-error-actions="${scope}"]`);
    if (!box || !text || !actions) return;
    if (!message) {
      box.hidden = true;
      text.textContent = "";
      actions.replaceChildren();
      return;
    }
    text.textContent = "";
    const lead = document.createElement("span");
    lead.className = "qq-banner-title";
    lead.textContent = "无法继续";
    text.append(lead, document.createTextNode(message));
    actions.replaceChildren(...buttons);
    box.hidden = false;
  }

  function makeActionButton(label, onClick, primary = false) {
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = primary ? "qq-btn qq-btn--sm qq-btn--primary" : "qq-btn qq-btn--sm";
    btn.textContent = label;
    btn.disabled = busy;
    btn.addEventListener("click", onClick);
    return btn;
  }

  function openCredentialsEditor(opener, focusField = "appId") {
    feedback = "";
    feedbackScope = "";
    actionErrorCode = "";
    if (snapshot?.isPaired) {
      drawerOpener = opener || editBotBtn;
      drawerOpen = true;
      syncFormContainer();
      render();
      if (credDialog.isConnected && !credDialog.open) credDialog.showModal();
    } else {
      explicitStep = 1;
      render();
    }
    const target = focusField === "appSecret" ? appSecret : appId;
    target.focus();
  }

  function dismissCredentialsEditor(restoreFocus = true) {
    const hadDrawer = drawerOpen;
    const opener = drawerOpener;
    drawerOpen = false;
    drawerOpener = null;
    explicitStep = null;
    dirty = false;
    clearSecretDraft();
    actionErrorCode = "";
    if (hadDrawer && credDialog.open) credDialog.close();
    syncFormContainer();
    render();
    if (restoreFocus) {
      const target = opener?.isConnected && !opener.hidden ? opener
        : snapshot?.isPaired ? editBotBtn
        : snapshot?.hasSecret ? stepEditCredBtn
        : haveBot;
      if (target && !target.hidden && !target.disabled) target.focus();
    }
  }

  function stopCountdown() {
    if (countdownTimer) {
      window.clearInterval(countdownTimer);
      countdownTimer = 0;
    }
  }

  function updateExpiryUI(expiresMs) {
    find("[data-pairing-expiry]").textContent = formatRemaining(expiresMs);
    const pct = Math.max(4, Math.min(100, Math.round(((expiresMs - Date.now()) / PAIRING_WINDOW_MS) * 100)));
    find("[data-pairing-meter]").style.setProperty("--qq-expiry-pct", `${pct}%`);
  }

  function syncCountdown(activeCode, expiresMs) {
    if (!activeCode) {
      stopCountdown();
      return;
    }
    updateExpiryUI(expiresMs);
    if (!countdownTimer && !disposed) {
      countdownTimer = window.setInterval(() => {
        if (disposed) { stopCountdown(); return; }
        const ms = currentExpiresMs();
        if (!snapshot?.pairingCode || !ms || ms <= Date.now()) {
          stopCountdown();
          render();
          void refresh();
          return;
        }
        updateExpiryUI(ms);
      }, 1000);
    }
  }

  function render() {
    const available = !readFailed && !!snapshot;
    const step = activeWizardStep(available);
    const isPaired = available && snapshot.isPaired;
    const rawState = snapshot?.state?.toLowerCase() || "";
    const expiresMs = currentExpiresMs();
    const activeCode = !!snapshot?.pairingCode && expiresMs > Date.now();
    if (snapshot?.pairingCode !== copyingCode) {
      copyingCode = snapshot?.pairingCode ?? null;
      copied = false;
    }
    if (activeCode) lastExpiry = expiresMs;
    pairingExpired = available && !isPaired && lastExpiry > 0 && lastExpiry <= Date.now();

    const effectiveErrorCode = actionErrorCode
      || (snapshot?.errorCode && snapshot.errorCode !== dismissedSnapshotError ? snapshot.errorCode : "");
    const errorScope = readFailed ? null : classifyErrorScope(effectiveErrorCode, lastCommand, snapshot);

    root.dataset.state = busy ? "busy" : readFailed ? "read-error" : snapshot ? "ready" : "loading";
    find("[data-loading-banner]").hidden = !!snapshot || readFailed;
    find("[data-read-error]").hidden = !readFailed;
    find("[data-retry]").hidden = !readFailed;
    find("[data-retry]").disabled = busy || reading;

    if (!isPaired && credDialog.open) {
      drawerOpen = false;
      credDialog.close();
    }
    if (!isPaired && repairDialog.open) repairDialog.close();
    if (!available && resetDialog.open) resetDialog.close();

    // Header App ID pill
    const headerMeta = find("[data-header-meta]");
    const botBadge = find("[data-bot-badge]");
    if (available && snapshot.hasSecret && snapshot.appId) {
      headerMeta.hidden = false;
      botBadge.className = isPaired ? "qq-badge qq-badge--ok" : "qq-badge qq-badge--brand";
      botBadge.textContent = `App ID ${snapshot.appId}`;
    } else {
      headerMeta.hidden = true;
      botBadge.textContent = "";
    }

    // Stepper (Onboarding only)
    const stepper = find("[data-steps]");
    const stepList = find("[data-steps-list]");
    const stepNames = ["准备机器人", "填写凭据", "配对与连接"];
    stepper.hidden = !available || isPaired;
    if (!stepper.hidden) {
      find("[data-steps-compact-label]").textContent = `第 ${step + 1} 步，共 3 步`;
      find("[data-steps-compact-name]").textContent = stepNames[step] || "";
      const stepsMeta = [
        { completed: step > 0 || snapshot.hasSecret, label: snapshot.hasSecret || step > 0 ? "已就绪" : "查看指引", enabled: true },
        { completed: snapshot.hasSecret && step !== 1, label: snapshot.hasSecret ? "已保存" : "待填写", enabled: true },
        { completed: false, label: activeCode ? "等待消息" : snapshot.hasSecret ? "可配对" : "需先填凭据", enabled: snapshot.hasSecret }
      ];
      for (const dot of stepper.querySelectorAll("[data-step-dot]")) {
        const idx = Number(dot.dataset.stepDot);
        dot.dataset.current = String(idx === step);
        dot.dataset.done = String(idx !== step && stepsMeta[idx].completed);
      }
      for (const item of stepList.children) {
        const idx = Number(item.dataset.stepItem);
        const meta = stepsMeta[idx];
        const btn = item.querySelector("[data-step-nav]");
        const badge = item.querySelector("[data-step-badge]");
        const stateEl = item.querySelector("[data-step-state]");
        const current = idx === step;
        if (current) item.setAttribute("aria-current", "step");
        else item.removeAttribute("aria-current");
        item.dataset.completed = String(!current && meta.completed);
        item.dataset.stepError = String(
          (idx === 1 && errorScope === "credentials" && step === 1)
          || (idx === 2 && (errorScope === "pairing" || errorScope === "credentials") && step === 2)
        );
        btn.disabled = busy || !meta.enabled;
        badge.textContent = !current && meta.completed ? "✓" : String(idx + 1);
        stateEl.textContent = meta.label;
      }
    }

    // Panel visibility
    find("[data-preparation]").hidden = !available || isPaired || step !== 0;
    find("[data-credentials-step]").hidden = !available || isPaired || step !== 1;
    const showCredForm = available && (drawerOpen || (!isPaired && step === 1));
    syncFormContainer();
    form.hidden = !showCredForm;
    const connPanel = find("[data-connection-panel]");
    connPanel.hidden = !available || (!isPaired && step !== 2);
    connPanel.dataset.panelPaired = String(isPaired);
    connPanel.dataset.panelEnabled = String(!!snapshot?.enabled);
    find("[data-conversation-panel]").hidden = !available || !isPaired;
    find(".qq-reset").hidden = !available || !snapshot.hasSecret || (!isPaired && step !== 2);
    find("[data-repair-row]").hidden = !isPaired;

    // Sync credential draft & hints
    if (!dirty && snapshot) {
      appId.value = snapshot.appId;
    }
    const trimmedAppId = appId.value.trim();
    const validAppId = /^[0-9]{1,32}$/.test(trimmedAppId);
    const hasDraftSecret = appSecret.value.length > 0;
    const isSameAppId = !!snapshot && trimmedAppId === snapshot.appId;
    const canKeepSecret = !!snapshot?.hasSecret && isSameAppId;
    const showAppIdInvalid = dirty && trimmedAppId.length > 0 && !validAppId;

    appId.setAttribute("aria-invalid", showAppIdInvalid ? "true" : "false");
    const appIdHelp = find("[data-appid-help]");
    appIdHelp.classList.toggle("qq-help--error", showAppIdInvalid);
    appIdHelp.textContent = showAppIdInvalid
      ? "App ID 格式无效：只能包含 1~32 位纯数字（无空格或字母）。"
      : "位于 QQ 开放平台「开发 → 开发设置 → 机器人 AppID」。";

    const secretState = find("[data-secret-state]");
    const changingPairedAppId = !!snapshot?.hasSecret && dirty && validAppId && !isSameAppId;
    if (changingPairedAppId && !hasDraftSecret) {
      secretState.classList.add("qq-help--error");
      secretState.textContent = "已更改 App ID，保存时必须输入新机器人对应的 App Secret。";
    } else {
      secretState.classList.remove("qq-help--error");
      secretState.textContent = snapshot?.hasSecret
        ? "本机已保存密钥，留空会保留现有密钥；填写新值则会覆盖。"
        : "密钥仅存入 Windows 凭据管理器，保存后输入栏会自动清空。";
    }

    const dirtyBanner = find("[data-dirty]");
    dirtyBanner.hidden = !dirty || !snapshot?.hasSecret;
    if (!dirtyBanner.hidden) {
      find("[data-dirty-text]").textContent = isSameAppId
        ? "更新密钥时会先暂停连接，但会保留现有 QQ 配对与对话绑定。"
        : "更换 App ID 会清除已配对 QQ 账号与对话绑定，保存后需要重新配对。";
    }

    const backBtn = find("[data-bot-back]");
    setBtnLabel(backBtn, drawerOpen ? "取消" : snapshot?.hasSecret ? "返回配对" : "上一步");
    setBtnLabel(save, drawerOpen ? "保存凭据" : "保存凭据并继续");
    save.disabled = !available || busy || !dirty || !validAppId || (!hasDraftSecret && !canKeepSecret);
    backBtn.disabled = busy;
    appId.disabled = !available || busy;
    appSecret.disabled = !available || busy;
    toggleSecretBtn.disabled = !available || busy;

    // Status Pill & Connection Card
    const connTitle = find("[data-connection-heading]");
    const connSub = find("[data-connection-sub]");
    const connPill = find("[data-connection-pill]");
    const connText = find("[data-connection]");
    const pairedHint = find("[data-paired]");

    connTitle.textContent = isPaired ? "连接状态" : "第 3 步 · 私聊配对与连接";
    if (isPaired) {
      connSub.textContent = snapshot.enabled
        ? "已配对并在桌宠运行期间保持在线监听，收到 QQ 私聊后将转发给绑定角色。"
        : "已暂停 QQ 消息监听；点击「重新连接」即可立即恢复在线。";
      pairedHint.hidden = true;
      pairedHint.textContent = "";
    } else {
      connSub.textContent = "生成一次性 5 分钟配对码，在 QQ 中私聊发送给机器人即可完成绑定。";
      pairedHint.hidden = true;
      pairedHint.textContent = "";
    }

    const displayStatus = readFailed
      ? "无法读取状态"
      : snapshot
        ? (STATES[rawState] || "未连接")
        : "正在读取…";
    connText.textContent = displayStatus;
    const hasConnectionFault = !!effectiveErrorCode
      && errorScope !== "conversation"
      && !(errorScope === "pairing" && effectiveErrorCode === "QQ_CONVERSATION_REQUIRED");
    const toneMeta = stateTone(rawState, readFailed, hasConnectionFault && !showCredForm);
    connPill.dataset.tone = toneMeta.tone;
    connPill.dataset.pulse = String(toneMeta.pulse);

    // Pairing box
    find("[data-pairing-hint]").hidden = !available || isPaired || activeCode;
    find("[data-pairing]").hidden = !activeCode;
    find("[data-pairing-code]").textContent = activeCode ? snapshot.pairingCode : "";
    setBtnLabel(find("[data-copy-code]"), copied ? "已复制" : "复制配对码");
    find("[data-copy-code]").disabled = busy || !activeCode;
    syncCountdown(activeCode, expiresMs);

    // Connection / Pairing controls
    const canDisconnect = !!snapshot && (snapshot.enabled || !!snapshot.pairingCode);
    pair.hidden = !available || isPaired || activeCode;
    setBtnLabel(pair, pairingExpired ? "重新生成配对码" : "生成配对码并连接");
    pair.disabled = !available || busy || dirty || !snapshot.hasSecret;

    toggle.hidden = !available || (!isPaired && !canDisconnect);
    setBtnLabel(toggle, activeCode ? "取消配对" : canDisconnect ? "断开连接" : "重新连接");
    toggle.className = !isPaired || canDisconnect ? "qq-btn" : "qq-btn qq-btn--primary";
    toggle.disabled = !available || busy || dirty || (!snapshot.hasSecret && !activeCode);

    stepEditCredBtn.hidden = !available || isPaired;
    stepEditCredBtn.disabled = busy || activeCode;
    editBotBtn.hidden = !available || !isPaired;
    editBotBtn.disabled = busy || activeCode;

    // Binding metadata
    const b = snapshot?.binding;
    const roleName = b?.roleId || "未绑定角色";
    const projectName = b?.projectId || "默认工作区";
    find("[data-meta-role]").textContent = roleName;
    find("[data-meta-project]").textContent = projectName;

    const modeEl = find("[data-meta-mode]");
    if (b?.independent === true) {
      modeEl.className = "qq-badge qq-badge--ok";
      modeEl.textContent = "独立 QQ 会话（支持上下文与图片）";
    } else if (b) {
      modeEl.className = "qq-badge";
      modeEl.textContent = "旧版桌面关联";
    } else {
      modeEl.className = "qq-badge";
      modeEl.textContent = "待绑定";
    }
    find("[data-binding]").textContent = b
      ? b.independent === true
        ? "QQ 拥有独立连续上下文（支持图文消息）。点击下方按钮可将后续消息切换到桌面当前选定的角色与项目。"
        : "当前仍沿用旧版共享关联。重新绑定一次即可启用独立 QQ 对话与图片收发。"
      : "请先在桌面选好角色与项目，首条 QQ 消息将创建独立对话。";
    bind.disabled = !available || busy || !snapshot.isPaired;

    // Maintenance & modals
    repairTrigger.disabled = !available || busy || !isPaired || activeCode;
    reset.disabled = !available || busy;
    find("[data-reset-accept]").disabled = !available || busy;
    find("[data-reset-cancel]").disabled = busy;
    find("[data-repair-accept]").disabled = !available || busy;
    find("[data-repair-cancel]").disabled = busy;

    // Feedback banners
    const fbConn = find('[data-step-feedback="connection"]');
    const fbConv = find('[data-step-feedback="conversation"]');
    fbConn.hidden = !(feedback && feedbackScope === "connection");
    find('[data-step-feedback-text="connection"]').textContent = feedbackScope === "connection" ? feedback : "";
    fbConv.hidden = !(feedback && feedbackScope === "conversation");
    find('[data-step-feedback-text="conversation"]').textContent = feedbackScope === "conversation" ? feedback : "";

    // Step-anchored error rendering
    clearStepBanner("credentials");
    clearStepBanner("connection");
    clearStepBanner("conversation");

    if (effectiveErrorCode && errorScope) {
      const msg = errorText(effectiveErrorCode);
      if (errorScope === "credentials") {
        if (showCredForm) {
          renderStepError("credentials", msg, []);
        } else {
          const credButtons = [
            makeActionButton("检查并修改凭据", () => openCredentialsEditor(
              isPaired ? editBotBtn : stepEditCredBtn,
              effectiveErrorCode.includes("APP_ID") ? "appId" : "appSecret"
            ), true)
          ];
          if (isPaired) {
            credButtons.push(makeActionButton("重试连接", () => { void act("qq.setEnabled", { enabled: true }); }));
          }
          renderStepError("connection", msg, credButtons);
        }
      } else if (errorScope === "pairing") {
        renderStepError("connection", msg, [
          makeActionButton(activeCode || pairingExpired ? "重新生成配对码" : "重试配对", () => {
            void act("qq.beginPairing");
          }, true)
        ]);
      } else if (errorScope === "conversation") {
        renderStepError("conversation", msg, [
          makeActionButton("重试绑定", () => { void act("qq.bindCurrentConversation"); }, true)
        ]);
      } else {
        renderStepError("connection", msg, [
          makeActionButton("重试连接", () => { void act("qq.setEnabled", { enabled: true }); }, true)
        ]);
      }
    }
  }

  function schedulePoll() {
    window.clearTimeout(pollTimer);
    if (disposed) return;
    const raw = snapshot?.state?.toLowerCase() || "";
    const fast = raw === "pairing" || raw === "connecting" || raw === "reconnecting" || !!snapshot?.pairingCode;
    const delay = fast ? 1000 : 2500;
    pollTimer = window.setTimeout(() => { void refresh(); }, delay);
  }

  async function refresh() {
    if (disposed) return;
    if (busy || reading) { schedulePoll(); return; }
    reading = true;
    const requestedGeneration = generation;
    try {
      const next = snapshotFrom(await context.request("qq.get"));
      if (!disposed && !busy && requestedGeneration === generation) {
        snapshot = next;
        readFailed = false;
      }
    } catch {
      if (!disposed && requestedGeneration === generation) readFailed = true;
    } finally {
      reading = false;
      if (!disposed) {
        render();
        schedulePoll();
      }
    }
  }

  async function act(command, payload = {}) {
    if (disposed || busy || !snapshot || readFailed) return;
    const wasPaired = snapshot.isPaired;
    const openerBeforeAction = drawerOpen ? drawerOpener : null;
    busy = true;
    generation++;
    lastCommand = command;
    actionErrorCode = "";
    dismissedSnapshotError = "";
    feedback = "";
    feedbackScope = "";
    render();
    try {
      const next = snapshotFrom(await context.request(command, payload));
      if (disposed) return;
      snapshot = next;
      if (!next.errorCode) {
        if (command === "qq.configure" || command === "qq.reset") {
          clearSecretDraft();
          dirty = false;
          drawerOpen = false;
          explicitStep = null;
          lastExpiry = 0;
          if (credDialog.open) credDialog.close();
          syncFormContainer();
        }
        if (command === "qq.beginPairing") {
          explicitStep = 2;
          if (repairDialog.open) repairDialog.close();
        }
        if (command === "qq.setEnabled" && payload.enabled === false) {
          lastExpiry = 0;
        }
        if (resetDialog.open) resetDialog.close();

        if (command === "qq.configure") {
          feedbackScope = "connection";
          feedback = next.isPaired
            ? "机器人密钥已更新，连接已暂停；点击「重新连接」即可恢复。"
            : "凭据已安全保存，现在可以生成配对码。";
        } else if (command === "qq.bindCurrentConversation") {
          feedbackScope = "conversation";
          feedback = "已将 QQ 私聊切换到桌面当前选定的角色与项目。";
        } else if (command === "qq.reset") {
          feedbackScope = "";
          feedback = "";
        } else if (command === "qq.setEnabled") {
          feedbackScope = "connection";
          feedback = payload.enabled
            ? "已发起连接请求。"
            : wasPaired ? "已断开 QQ 机器人连接。" : "已取消本次配对。";
        }
      }
    } catch (error) {
      if (!disposed) {
        actionErrorCode = typeof error?.message === "string" && error.message
          ? error.message
          : "QQ_SETTINGS_UNAVAILABLE";
      }
    } finally {
      busy = false;
      if (!disposed) {
        render();
        schedulePoll();
        if (!actionErrorCode && !snapshot?.errorCode) {
          if (command === "qq.configure" && wasPaired && !snapshot?.isPaired) {
            pair.focus();
          } else if (command === "qq.configure" && wasPaired && openerBeforeAction?.isConnected) {
            toggle.focus();
          } else if (command === "qq.configure" && !wasPaired) {
            pair.focus();
          } else if (command === "qq.reset") {
            haveBot.focus();
          }
        } else if (actionErrorCode && classifyErrorScope(actionErrorCode, command, snapshot) === "credentials" && !form.hidden) {
          if (actionErrorCode.includes("APP_ID")) appId.focus();
          else appSecret.focus();
        }
      }
    }
  }

  toggleSecretBtn.addEventListener("click", () => {
    if (!toggleSecretBtn.disabled) setSecretVisible(appSecret.type === "password");
  });

  form.addEventListener("input", () => {
    dirty = true;
    actionErrorCode = "";
    dismissedSnapshotError = snapshot?.errorCode || "";
    feedback = "";
    feedbackScope = "";
    render();
  });

  form.addEventListener("submit", event => {
    event.preventDefault();
    if (!save.disabled) {
      void act("qq.configure", { appId: appId.value.trim(), appSecret: appSecret.value || null });
    }
  });

  haveBot.addEventListener("click", () => openCredentialsEditor(haveBot, "appId"));
  stepEditCredBtn.addEventListener("click", () => openCredentialsEditor(stepEditCredBtn, "appId"));
  editBotBtn.addEventListener("click", () => openCredentialsEditor(editBotBtn, "appSecret"));
  find("[data-bot-back]").addEventListener("click", () => {
    if (drawerOpen) {
      dismissCredentialsEditor(true);
    } else {
      const returnToStep = snapshot?.hasSecret ? 2 : 0;
      explicitStep = returnToStep;
      dirty = false;
      clearSecretDraft();
      actionErrorCode = "";
      render();
      const target = returnToStep === 2 ? stepEditCredBtn : haveBot;
      if (target && !target.hidden && !target.disabled) target.focus();
    }
  });

  for (const btn of root.querySelectorAll("[data-step-nav]")) {
    btn.addEventListener("click", () => {
      const idx = Number(btn.dataset.stepNav);
      if (busy || !snapshot || snapshot.isPaired) return;
      if (idx === 2 && !snapshot.hasSecret) return;
      explicitStep = idx;
      if (idx !== 1) {
        dirty = false;
        clearSecretDraft();
      }
      actionErrorCode = "";
      render();
    });
  }

  find("[data-drawer-close]").addEventListener("click", () => dismissCredentialsEditor(true));
  credDialog.addEventListener("cancel", event => {
    event.preventDefault();
    if (!busy) dismissCredentialsEditor(true);
  });
  credDialog.addEventListener("click", event => {
    if (event.target === credDialog && !busy) dismissCredentialsEditor(true);
  });

  find("[data-copy-code]").addEventListener("click", async () => {
    const code = snapshot?.pairingCode;
    if (!code) return;
    copyingCode = code;
    try {
      await navigator.clipboard.writeText(code);
      if (!disposed && copyingCode === code) {
        copied = true;
        render();
      }
    } catch {
      if (!disposed && copyingCode === code) {
        const range = document.createRange();
        range.selectNodeContents(find("[data-pairing-code]"));
        const selection = window.getSelection();
        selection?.removeAllRanges();
        selection?.addRange(range);
        setBtnLabel(find("[data-copy-code]"), "配对码已选中");
      }
    }
  });

  pair.addEventListener("click", () => { if (!pair.disabled) void act("qq.beginPairing"); });
  toggle.addEventListener("click", () => {
    if (!toggle.disabled) void act("qq.setEnabled", { enabled: !(snapshot.enabled || !!snapshot.pairingCode) });
  });
  bind.addEventListener("click", () => { if (!bind.disabled) void act("qq.bindCurrentConversation"); });

  repairTrigger.addEventListener("click", () => {
    if (repairTrigger.disabled) return;
    repairOpener = repairTrigger;
    if (repairDialog.isConnected && !repairDialog.open) repairDialog.showModal();
  });
  find("[data-repair-accept]").addEventListener("click", () => {
    if (!find("[data-repair-accept]").disabled) void act("qq.beginPairing");
  });
  for (const selector of ["[data-repair-cancel]", "[data-repair-close]"]) {
    find(selector).addEventListener("click", () => closeModalSafe(repairDialog, repairOpener));
  }
  repairDialog.addEventListener("cancel", event => {
    event.preventDefault();
    if (!busy) closeModalSafe(repairDialog, repairOpener);
  });
  repairDialog.addEventListener("click", event => {
    if (event.target === repairDialog && !busy) closeModalSafe(repairDialog, repairOpener);
  });

  reset.addEventListener("click", () => {
    if (reset.disabled) return;
    resetOpener = reset;
    if (resetDialog.isConnected && !resetDialog.open) resetDialog.showModal();
  });
  find("[data-reset-accept]").addEventListener("click", () => {
    if (!find("[data-reset-accept]").disabled) void act("qq.reset");
  });
  for (const selector of ["[data-reset-cancel]", "[data-reset-close]"]) {
    find(selector).addEventListener("click", () => closeModalSafe(resetDialog, resetOpener));
  }
  resetDialog.addEventListener("cancel", event => {
    event.preventDefault();
    if (!busy) closeModalSafe(resetDialog, resetOpener);
  });
  resetDialog.addEventListener("click", event => {
    if (event.target === resetDialog && !busy) closeModalSafe(resetDialog, resetOpener);
  });

  find("[data-retry]").addEventListener("click", () => { void refresh(); });

  function dispose() {
    if (disposed) return;
    disposed = true;
    generation++;
    window.clearTimeout(pollTimer);
    stopCountdown();
    clearSecretDraft();
    find("[data-pairing-code]").textContent = "";
    for (const dlg of [credDialog, repairDialog, resetDialog]) {
      if (dlg.open) dlg.close();
    }
    syncFormContainer();
    for (const control of root.querySelectorAll("input,button")) control.disabled = true;
    context.signal?.removeEventListener("abort", dispose);
    style.remove();
  }

  // Credential secret stays strictly transient; keep only non-secret draft and layout state.
  dispose.getState = () => ({
    appId: appId.value,
    dirty,
    resetOpen: find(".qq-reset").open,
    explicitStep
  });
  context.signal?.addEventListener("abort", dispose, { once: true });
  if (context.signal?.aborted) dispose();

  render();
  await refresh();

  if (!disposed && context.state) {
    if (context.state.dirty === true && typeof context.state.appId === "string") {
      appId.value = context.state.appId;
      dirty = true;
    }
    if (typeof context.state.explicitStep === "number") {
      explicitStep = context.state.explicitStep;
    }
    find(".qq-reset").open = context.state.resetOpen === true;
    render();
  }

  return dispose;
}
