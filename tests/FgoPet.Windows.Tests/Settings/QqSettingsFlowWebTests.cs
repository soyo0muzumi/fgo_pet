using System.IO;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Settings;
using FgoPet.App.Theming;
using FgoPet.Core.Settings;
using FgoPet.Extensibility;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

/// <summary>End-to-end WebView2 UI flow, error recovery, focus restoration, narrow width, and dark mode tests for QQ settings.</summary>
public sealed class QqSettingsFlowWebTests
{
    [Fact]
    public async Task Onboarding_step_errors_pairing_and_recovery_flow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var owner = new QqInteractiveOwner();
            using var host = CreateFactory(owner).CreateView("Qq");
            var window = new Window { Content = host, Width = 1050, Height = 760, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await WaitReady(web);

                // Step 1: onboarding preparation, no premature status clutter or horizontal overflow.
                Assert.Equal("true", await Js(web, "!document.querySelector('[data-preparation]').hidden && document.querySelector('[data-have-bot]').offsetHeight > 0"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-credentials]').hidden && document.querySelector('[data-connection-panel]').hidden"));
                Assert.Equal("0", await Text(web, "document.querySelector('[aria-current=\"step\"]').dataset.stepItem"));
                await Capture(web, "qq-01-step1-onboarding");

                // Click to Step 2 and verify focus moves to #qq-app-id.
                await Js(web, "document.querySelector('[data-have-bot]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-credentials]').hidden && document.activeElement?.id === 'qq-app-id'"));

                // Inline App ID validation keeps Save disabled cleanly without shifting layout.
                await SetInput(web, "#qq-app-id", "bot-abc");
                await Wait(() => IsTrue(web, "document.querySelector('#qq-app-id').getAttribute('aria-invalid') === 'true' && document.querySelector('[data-save]').disabled"));

                // Simulated authentication rejection on configure renders inside Step 2 and focuses App Secret.
                owner.NextConfigureError = "QQ_AUTHENTICATION_FAILED";
                await SetInput(web, "#qq-app-id", "102030405");
                await SetInput(web, "#qq-app-secret", "synthetic-secret");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-save]').disabled"));
                await Js(web, "document.querySelector('[data-save]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-step-error=\"credentials\"]').hidden && document.activeElement?.id === 'qq-app-secret'"));
                Assert.Contains("QQ 开放平台鉴权失败", await Text(web, "document.querySelector('[data-step-error-text=\"credentials\"]').textContent"));
                await Capture(web, "qq-02-step2-credentials-error");

                // Fix credential error and advance to Step 3.
                owner.NextConfigureError = null;
                await SetInput(web, "#qq-app-secret", "synthetic-secret-v2");
                await Js(web, "document.querySelector('[data-save]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[aria-current=\"step\"]')?.dataset.stepItem === '2' && !document.querySelector('[data-connection-panel]').hidden"));
                Assert.Equal("", await Text(web, "document.querySelector('#qq-app-secret').value"));

                // Trigger conversation-required pairing error and verify step-local recovery button inside Step 3.
                owner.NextPairingError = "QQ_CONVERSATION_REQUIRED";
                await Js(web, "document.querySelector('[data-pair]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-step-error=\"connection\"]').hidden && document.querySelector('[data-step-error-actions=\"connection\"] button')?.textContent.includes('重试')"));
                await Capture(web, "qq-03-step3-pairing-error");

                // Retry directly from the inline recovery button after desktop role is available.
                owner.NextPairingError = null;
                await Js(web, "document.querySelector('[data-step-error-actions=\"connection\"] button').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-pairing]').hidden && document.querySelector('[data-pairing-code]').textContent === 'FGO-87654321'"));
                Assert.Equal("等待 QQ 消息", await Text(web, "document.querySelector('[data-connection]').textContent"));
                await Capture(web, "qq-04-step3-pairing-code");

                // Narrow 360px & 320px during pairing collapse the stepper to a single line so code, copy button, and guide fit above the fold.
                window.Width = 360;
                await Wait(() => IsTrue(web, "innerWidth <= 360 && getComputedStyle(document.querySelector('[data-steps-compact]')).display === 'flex'"));
                Assert.Equal("第 3 步，共 3 步", await Text(web, "document.querySelector('[data-steps-compact-label]').textContent"));
                Assert.Equal("none", await Text(web, "getComputedStyle(document.querySelector('[data-steps-list]')).display"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-pairing-code]').getBoundingClientRect().bottom <= innerHeight && document.querySelector('[data-copy-code]').getBoundingClientRect().bottom <= innerHeight && document.querySelector('.qq-pairing-guide').getBoundingClientRect().bottom <= innerHeight"));

                window.Width = 320;
                await Wait(() => IsTrue(web, "innerWidth <= 320"));
                await Wait(() => IsTrue(web, "document.documentElement.scrollWidth <= innerWidth && document.querySelector('[data-pairing-code]').getBoundingClientRect().right <= innerWidth"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-pairing-code]').getBoundingClientRect().bottom <= innerHeight && document.querySelector('[data-copy-code]').getBoundingClientRect().bottom <= innerHeight && document.querySelector('.qq-pairing-guide').getBoundingClientRect().bottom <= innerHeight"));
                await Capture(web, "qq-08b-narrow-step3");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Connected_dashboard_drawer_modals_focus_narrow_and_dark_mode()
    {
        await StaRunner.RunAsync(async () =>
        {
            var owner = new QqInteractiveOwner();
            owner.SeedConnected();
            using var host = CreateFactory(owner).CreateView("Qq");
            var window = new Window { Content = host, Width = 1050, Height = 760, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await WaitReady(web);

                // Connected Dashboard hides Stepper and shows Live Status + Binding Metadata.
                Assert.Equal("true", await Js(web, "document.querySelector('[data-steps]').hidden && !document.querySelector('[data-conversation-panel]').hidden"));
                Assert.Equal("已连接", await Text(web, "document.querySelector('[data-connection]').textContent"));
                Assert.Equal("mash", await Text(web, "document.querySelector('[data-meta-role]').textContent"));
                Assert.Equal("moon-cell", await Text(web, "document.querySelector('[data-meta-project]').textContent"));
                await Capture(web, "qq-05-connected-dashboard");

                // Rebind error anchors right inside [data-conversation-panel], keeps connection pill ok, and fits above fold.
                owner.NextBindError = "QQ_CONVERSATION_REQUIRED";
                await Js(web, "document.querySelector('[data-bind]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-step-error=\"conversation\"]').hidden"));
                Assert.Equal("ok", await Text(web, "document.querySelector('[data-connection-pill]').dataset.tone"));
                Assert.Equal("true", await Js(web, "document.querySelector('[data-step-error=\"conversation\"]').getBoundingClientRect().bottom <= innerHeight && document.querySelector('[data-bind]').getBoundingClientRect().bottom <= innerHeight"));
                await Capture(web, "qq-05b-connected-bind-error");

                owner.NextBindError = null;
                owner.NextBindRole = "altria";
                owner.NextBindProject = "chaldea-v2";
                await Js(web, "document.querySelector('[data-step-error-actions=\"conversation\"] button').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-step-error=\"conversation\"]').hidden && document.querySelector('[data-meta-role]').textContent === 'altria'"));

                // Edit Credentials slide-over drawer opens, focuses secret, restores focus on cancel/Escape.
                await Js(web, "document.querySelector('[data-edit-bot]').focus(); document.querySelector('[data-edit-bot]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-credentials-dialog]').open && getComputedStyle(document.querySelector('[data-credentials-dialog]')).opacity === '1' && document.activeElement?.id === 'qq-app-secret'"));
                await Capture(web, "qq-06-connected-edit-drawer");
                await Js(web, "document.querySelector('[data-bot-back]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-credentials-dialog]').open && document.activeElement?.hasAttribute('data-edit-bot')"));

                // Dark mode (FgoDark) verification for Connected Dashboard and Slide-over Drawer.
                using var darkTheme = new ThemeService(new FixtureThemeStore(), new ResourceDictionary());
                darkTheme.Initialize();
                host.SetThemeVersion(2, MarginVisualResources.CaptureWebPalette(darkTheme));
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark' && getComputedStyle(document.querySelector('[data-toggle]')).backgroundColor === 'rgb(41, 38, 41)'"));
                await Capture(web, "qq-09-dark-connected");

                await Js(web, "document.querySelector('[data-edit-bot]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-credentials-dialog]').open && getComputedStyle(document.querySelector('[data-credentials-dialog]')).opacity === '1'"));
                await Capture(web, "qq-09b-dark-drawer");
                await Js(web, "document.querySelector('[data-bot-back]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-credentials-dialog]').open"));

                // Light mode restored + narrow viewport check (<=320px).
                host.SetThemeVersion(3, MarginVisualResources.WebPalette);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                window.Width = 320;
                await Wait(() => IsTrue(web, "innerWidth <= 320 && document.documentElement.scrollWidth <= innerWidth"));
                await Capture(web, "qq-08-narrow-connected");

                // Restore standard width, test maintenance Re-pair & Reset confirm modals + focus restoration + full reset.
                window.Width = 1050;
                await Wait(() => IsTrue(web, "innerWidth > 900"));
                await Js(web, "document.querySelector('.qq-reset').open = true");

                await Js(web, "document.querySelector('[data-repair-trigger]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-repair-dialog]').open"));
                Assert.DoesNotContain("qq.beginPairing", owner.Writes);
                await Js(web, "document.querySelector('[data-repair-cancel]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-repair-dialog]').open && document.activeElement?.hasAttribute('data-repair-trigger')"));

                await Js(web, "document.querySelector('[data-reset]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-reset-dialog]').open && getComputedStyle(document.querySelector('[data-reset-dialog]')).opacity === '1'"));
                await Capture(web, "qq-07-reset-confirm-modal");

                await Js(web, "document.querySelector('[data-reset-cancel]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-reset-dialog]').open && document.activeElement?.hasAttribute('data-reset')"));

                await Js(web, "document.querySelector('[data-reset]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-reset-dialog]').open"));
                await Js(web, "document.querySelector('[data-reset-accept]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-reset-dialog]').open && !document.querySelector('[data-preparation]').hidden"));
                Assert.Contains("qq.reset", owner.Writes);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static SettingsWebRootFactory CreateFactory(ISettingsWebPage owner) => new(
        new SettingsPageCatalog([
            new SettingsPageViewFactory("Qq", _ => throw new InvalidOperationException(), "QQ", group: "connections", order: 1)
        ]),
        [owner],
        Path.Combine(Path.GetTempPath(), "fgopet-qq-flow-" + Guid.NewGuid().ToString("N")));

    private static Task<string> Js(WebView2 web, string script) => web.CoreWebView2.ExecuteScriptAsync(script);

    private static async Task<bool> IsTrue(WebView2 web, string expr) => await Js(web, $"Boolean({expr})") == "true";

    private static async Task<string> Text(WebView2 web, string expr) => JsonSerializer.Deserialize<string>(await Js(web, expr)) ?? "";

    private static Task WaitReady(WebView2 web) => Wait(() => IsTrue(web, "document.querySelector('.qq-page')?.dataset.state === 'ready'"));

    private static Task SetInput(WebView2 web, string selector, string value) => Js(web,
        $"(()=>{{const e=document.querySelector({JsonSerializer.Serialize(selector)});Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,{JsonSerializer.Serialize(value)});e.dispatchEvent(new Event('input',{{bubbles:true}}));}})()");

    private static async Task Wait(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!await condition() && DateTime.UtcNow < until) await Task.Delay(25);
        Assert.True(await condition(), "QQ settings flow did not reach the expected state.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_QQ_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(40);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class FixtureThemeStore : IThemeSettingsStore
    {
        private ThemeSettings _settings = new(AppTheme.FgoDark);
        public ThemeSettings Load() => _settings;
        public void Save(ThemeSettings settings) => _settings = settings;
    }

    private sealed class QqInteractiveOwner : ISettingsWebPage
    {
        private string _appId = "";
        private bool _hasSecret;
        private bool _enabled;
        private bool _paired;
        private string _state = "Unconfigured";
        private string? _errorCode;
        private string? _pairingCode;
        private DateTimeOffset? _pairingExpiresAt;
        private object? _binding;

        public string? NextConfigureError { get; set; }
        public string? NextPairingError { get; set; }
        public string? NextBindError { get; set; }
        public string NextBindRole { get; set; } = "mash";
        public string NextBindProject { get; set; } = "moon-cell";
        public List<string> Writes { get; } = [];

        public string SettingsPageId => "Qq";
        public string ModulePath => "pages/qq.js";
        public IReadOnlyList<string> Commands =>
            ["qq.get", "qq.configure", "qq.beginPairing", "qq.setEnabled", "qq.bindCurrentConversation", "qq.reset"];

        public void SeedConnected()
        {
            _appId = "102030405";
            _hasSecret = true;
            _enabled = true;
            _paired = true;
            _state = "Connected";
            _binding = new { roleId = "mash", conversationId = "qq-session-seed", projectId = "moon-cell", independent = true };
        }

        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (message.Type == "qq.configure")
            {
                Writes.Add(message.Type);
                if (NextConfigureError is { Length: > 0 } err)
                {
                    return ValueTask.FromResult(new WebSurfaceCommandResult(false, new { errorCode = err }, ErrorCode: err));
                }
                var newAppId = message.Payload.GetProperty("appId").GetString() ?? "";
                if (!string.Equals(newAppId, _appId, StringComparison.Ordinal))
                {
                    _paired = false;
                    _binding = null;
                    _state = "Unpaired";
                }
                else if (_paired)
                {
                    _state = "Disconnected";
                }
                _appId = newAppId;
                _hasSecret = true;
                _enabled = false;
                _errorCode = null;
                _pairingCode = null;
                _pairingExpiresAt = null;
                if (!_paired) _state = "Unpaired";
            }
            else if (message.Type == "qq.beginPairing")
            {
                Writes.Add(message.Type);
                if (NextPairingError is { Length: > 0 } err)
                {
                    return ValueTask.FromResult(new WebSurfaceCommandResult(false, new { errorCode = err }, ErrorCode: err));
                }
                _paired = false;
                _binding = null;
                _enabled = true;
                _errorCode = null;
                _state = "Pairing";
                _pairingCode = "FGO-87654321";
                _pairingExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
            }
            else if (message.Type == "qq.setEnabled")
            {
                Writes.Add(message.Type);
                var want = message.Payload.GetProperty("enabled").GetBoolean();
                _enabled = want;
                _pairingCode = null;
                _pairingExpiresAt = null;
                _state = want ? (_paired ? "Connected" : "Unpaired") : "Disconnected";
            }
            else if (message.Type == "qq.bindCurrentConversation")
            {
                Writes.Add(message.Type);
                if (NextBindError is { Length: > 0 } err)
                {
                    return ValueTask.FromResult(new WebSurfaceCommandResult(false, new { errorCode = err }, ErrorCode: err));
                }
                _binding = new { roleId = NextBindRole, conversationId = "qq-session-rebound", projectId = NextBindProject, independent = true };
            }
            else if (message.Type == "qq.reset")
            {
                Writes.Add(message.Type);
                _appId = "";
                _hasSecret = false;
                _enabled = false;
                _paired = false;
                _state = "Unconfigured";
                _errorCode = null;
                _pairingCode = null;
                _pairingExpiresAt = null;
                _binding = null;
            }

            return ValueTask.FromResult(new WebSurfaceCommandResult(true, Snapshot()));
        }

        private object Snapshot() => new
        {
            appId = _appId,
            hasSecret = _hasSecret,
            enabled = _enabled,
            isPaired = _paired,
            state = _state,
            errorCode = _errorCode,
            binding = _binding,
            pairingCode = _pairingCode,
            pairingExpiresAt = _pairingExpiresAt
        };
    }
}
