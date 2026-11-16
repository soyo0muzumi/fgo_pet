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

/// <summary>Production model settings module and root, with synthetic owners and no external IO.</summary>
public sealed class ModelConnectionSettingsWebTests
{
    [Fact]
    public async Task Provider_table_opens_a_side_dialog_and_keeps_the_active_model_until_saved()
    {
        await StaRunner.RunAsync(async () =>
        {
            var owner = new ModelOwner();
            owner.SeedProfiles();
            using var host = Factory(owner).CreateView("ModelConnection");
            var window = new Window { Content = host, Width = 1050, Height = 760, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Ready(web);
                Assert.Equal("1", await Script(web, "document.querySelectorAll('[data-create-profile]').length"));
                Assert.Equal("true", await Script(web, "document.querySelector('[data-profile-list]').rows.length === 2 && !document.querySelector('[data-provider-dialog]').open && !document.querySelector('#mc-model').getClientRects().length"));
                Assert.Equal("live-model", await Text(web, "document.querySelector('[data-active-model]').previousElementSibling.textContent"));
                await Capture(web, "provider-table");

                await Script(web, "document.querySelector('[data-edit-profile][data-profile-id=backup]').click()");
                await Wait(async () => await Script(web, "document.querySelector('[data-provider-dialog]').open && document.querySelector('#mc-model').value === 'backup-model'") == "true");
                Assert.Equal("live-model", await Text(web, "document.querySelector('[data-active-model]').previousElementSibling.textContent"));
                Assert.Equal("保存并使用", await Text(web, "document.querySelector('[data-save]').textContent"));
                Assert.DoesNotContain("modelConnection.save", owner.Calls);
                await Wait(async () => await Script(web, "getComputedStyle(document.querySelector('[data-provider-dialog]')).opacity === '1'") == "true");
                await Capture(web, "provider-edit");
                using var darkTheme = new ThemeService(new FixtureThemeStore(), new ResourceDictionary());
                darkTheme.Initialize();
                host.SetThemeVersion(2, MarginVisualResources.CaptureWebPalette(darkTheme));
                await Wait(async () => await Script(web, "document.documentElement.dataset.theme === 'dark' && getComputedStyle(document.querySelector('#mc-profile-name')).backgroundColor === 'rgb(41, 38, 41)'") == "true");
                await Ready(web);
                await Capture(web, "provider-edit-dark");
                host.SetThemeVersion(3, MarginVisualResources.WebPalette);
                await Wait(async () => await Script(web, "document.documentElement.dataset.theme === 'light'") == "true");
                await Ready(web);

                await Script(web, "document.querySelector('[data-close-editor]').click()");
                Assert.Equal("true", await Script(web, "!document.querySelector('[data-provider-dialog]').open && document.activeElement.matches('[data-edit-profile][data-profile-id=backup]')"));
                await Script(web, "document.querySelector('[data-delete-profile][data-profile-id=main]').click()");
                Assert.Equal("true", await Script(web, "document.querySelector('[data-delete-confirm]').open"));
                await Script(web, "document.querySelector('[data-delete-cancel]').click()");
                Assert.DoesNotContain("modelConnection.deleteProfile", owner.Calls);

                window.Width = 360;
                await Wait(async () => await Script(web, "innerWidth<=360") == "true");
                await Capture(web, "provider-table-narrow");
                await Script(web, "document.querySelector('[data-edit-profile][data-profile-id=backup]').click()");
                await Wait(async () => await Script(web, "getComputedStyle(document.querySelector('[data-provider-dialog]')).opacity === '1'") == "true");
                Assert.Equal("true", await Script(web, "(()=>{const d=document.querySelector('[data-provider-dialog]'); return d.open && d.scrollWidth <= d.clientWidth && d.getBoundingClientRect().right <= innerWidth && document.querySelector('[data-save]').getBoundingClientRect().bottom <= innerHeight})()"));
                await Capture(web, "provider-edit-narrow");
                await Script(web, "document.querySelector('[data-save]').click()");
                await Wait(async () => await Script(web, "!document.querySelector('[data-provider-dialog]').open && document.querySelector('[data-active-model]').previousElementSibling.textContent === 'backup-model'") == "true");

                window.Width = 1050;
                await Wait(async () => await Script(web, "innerWidth>900") == "true");
                await Script(web, "document.querySelector('[data-create-profile]').click()");
                Assert.Equal("true", await Script(web, "document.querySelector('[data-provider-dialog]').open && document.querySelector('[data-preset-select]').value === ''"));
                Assert.DoesNotContain("modelConnection.createProfile", owner.Calls);
                await Script(web, "const select = document.querySelector('[data-preset-select]'); select.value = 'custom'; select.dispatchEvent(new Event('change', { bubbles: true }));");
                await Wait(async () => await Script(web, "document.querySelector('[data-basic-endpoint] #mc-base')?.getBoundingClientRect().height > 0 && document.querySelector('[data-save]').textContent === '新增'") == "true");
                Assert.Equal("backup-model", await Text(web, "document.querySelector('[data-active-model]').previousElementSibling.textContent"));
                Assert.Equal(1, owner.Calls.Count(call => call == "modelConnection.createProfile"));
                await Wait(async () => await Script(web, "getComputedStyle(document.querySelector('[data-provider-dialog]')).opacity === '1'") == "true");
                await Capture(web, "provider-add");
                await Input(web, "#mc-profile-name", "新建测试配置");
                await Input(web, "#mc-base", "https://example.invalid/custom");
                await Input(web, "#mc-model", "synthetic-added");
                await Input(web, "#mc-key", "synthetic-never-persisted");
                Assert.False(owner.KeyReceived);
                await Script(web, "document.querySelector('[data-save]').click()");
                await Wait(async () => await Script(web, "!document.querySelector('[data-provider-dialog]').open") == "true");
                Assert.True(owner.KeyReceived);
                Assert.Equal("新建测试配置", owner.LastSavedProfileName);
                Assert.Equal("https://example.invalid/custom", owner.LastSavedBaseUrl);
                Assert.Equal("synthetic-added", owner.LastSavedModelId);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Connection_commands_preserve_drafts_report_failure_and_clear_write_only_keys()
    {
        await StaRunner.RunAsync(async () =>
        {
            var owner = new ModelOwner();
            using var host = Factory(owner).CreateView("ModelConnection");
            var window = new Window { Content = host, Width = 1050, Height = 760, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Ready(web);
                Assert.Equal("2", await Text(web, "String(getComputedStyle(document.querySelector('.mc-fields')).gridTemplateColumns.split(' ').length)"));
                Assert.Contains("modelConnection.refreshModels", owner.Calls);
                Assert.DoesNotContain("modelConnection.save", owner.Calls);
                Assert.Equal("manual-fixture", await Text(web, "document.querySelector('[data-field=modelId]').value"));
                Assert.Equal("true", await Script(web, "document.querySelector('input[type=password]').autocomplete === 'new-password'"));
                await Script(web, "document.querySelector('[data-model-toggle]').click()");
                await Wait(async () => await Script(web, "!!document.querySelector('[data-model-id]')") == "true");
                await Script(web, "document.querySelector('[data-model-id]').click()");
                await Wait(async () => await Text(web, "document.querySelector('[data-field=modelId]').value") == "fixture-model");

                await Input(web, "input[type=password]", "synthetic-never-persisted");
                await Wait(() => Task.FromResult(owner.KeyReceived));
                Assert.Equal("false", await Script(web, "document.body.innerText.includes('synthetic-never-persisted') || JSON.stringify(localStorage).includes('synthetic-never-persisted')"));
                owner.FailSave = true;
                await Script(web, "document.querySelector('[data-save]').click()");
                await Wait(async () => await Text(web, "document.querySelector('.mc-error').textContent") is var text && text.Contains("Synthetic save failure"));
                Assert.Equal("alert", await Text(web, "document.querySelector('.mc-error').getAttribute('role')"));
                Assert.Equal("synthetic-never-persisted", await Text(web, "document.querySelector('input[type=password]').value"));
                Assert.Equal("false", await Script(web, "!!document.querySelector('.mc-error b')"));
                owner.FailSave = false;
                await Script(web, "document.querySelector('[data-save]').click()");
                await Wait(async () => await Text(web, "document.querySelector('input[type=password]').value") == "");
                Assert.Contains("Saved", await Text(web, "document.querySelector('[data-status]').textContent"));
                await Script(web, "document.querySelector('[data-clear-key]').click()");
                await Wait(() => Task.FromResult(owner.Calls.Contains("modelConnection.clearKey")));
                await Ready(web);
                Assert.Equal("true", await Script(web, "document.querySelector('[data-clear-key]').disabled"));

                await Script(web, "document.querySelector('.mc-advanced').open=true");
                Assert.Equal("true", await Script(web, "document.querySelector('.mc-advanced input').getBoundingClientRect().height>0"));
                await Script(web, "document.querySelector('[data-test]').click()");
                await Wait(() => Task.FromResult(owner.Calls.Contains("modelConnection.test")));
                await Ready(web);
                Assert.Equal("2", owner.Calls.Count(c => c == "modelConnection.save").ToString());

                await Capture(web, "model-normal");

                window.Width = 360;
                await Wait(async () => await Script(web, "innerWidth<=360") == "true");
                Assert.Equal("1", await Text(web, "String(getComputedStyle(document.querySelector('.mc-fields')).gridTemplateColumns.split(' ').length)"));
                Assert.Equal("true", await Script(web, "document.documentElement.scrollWidth<=innerWidth && document.querySelector('main').scrollWidth<=document.querySelector('main').clientWidth"));
                await Script(web, "document.querySelector('[data-save]').scrollIntoView({block:'center'})");
                Assert.Equal("true", await Script(web, "(()=>{const r=document.querySelector('[data-save]').getBoundingClientRect();return r.left>=0&&r.right<=innerWidth&&r.top>=0&&r.bottom<=innerHeight})()"));
                await Capture(web, "model-narrow");
                await Navigate(web, "Theme");
                await Wait(async () => await Script(web, "!!document.querySelector('#profile-display-name')") == "true");
                await Navigate(web, "ModelConnection");
                await Ready(web);
                Assert.Equal("", await Text(web, "document.querySelector('input[type=password]').value"));
                Assert.Equal("fixture-model", await Text(web, "document.querySelector('[data-field=modelId]').value"));
                Assert.Equal("1", await Script(web, "document.querySelectorAll('link[data-settings-owner=model-connection]').length"));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Failed_initial_read_can_retry_without_dispatching_save()
    {
        await StaRunner.RunAsync(async () =>
        {
            var owner = new ModelOwner { FailRead = true };
            using var host = Factory(owner).CreateView("ModelConnection");
            var window = new Window { Content = host, Width = 824, Height = 740, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            try
            {
                window.Show();
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(async () => await Script(web, "document.querySelector('.mc-page')?.dataset.state==='read-error' && !document.querySelector('[data-retry]').hidden") == "true");
                Assert.DoesNotContain("modelConnection.save", owner.Calls);
                owner.FailRead = false;
                await Script(web, "document.querySelector('[data-retry]').click()");
                await Ready(web);
                Assert.DoesNotContain("modelConnection.save", owner.Calls);
            }
            finally { window.Close(); }
        });
    }

    private static SettingsWebRootFactory Factory(ISettingsWebPage owner) => new(
        new SettingsPageCatalog([new SettingsPageViewFactory("ModelConnection", _ => throw new InvalidOperationException(), "Model", order: 10),
            new SettingsPageViewFactory("Theme", _ => throw new InvalidOperationException(), "Theme", order: 20)]),
        [owner, new ThemeOwner()], Path.Combine(Path.GetTempPath(), "margin-react-settings-" + Guid.NewGuid().ToString("N")));
    private static Task<string> Script(WebView2 web, string script) => web.CoreWebView2.ExecuteScriptAsync(script);
    private static async Task<string> Text(WebView2 web, string script) => JsonSerializer.Deserialize<string>(await Script(web, script)) ?? "";
    private static Task Input(WebView2 web, string selector, string value) => Script(web,
        $"(()=>{{const e=document.querySelector({JsonSerializer.Serialize(selector)});Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set.call(e,{JsonSerializer.Serialize(value)});e.dispatchEvent(new Event('input',{{bubbles:true}}));}})()");
    private static Task Ready(WebView2 web) => Wait(async () => await Script(web,
        "document.querySelector('.mc-page')?.dataset.state === 'ready'") == "true");
    private static Task Navigate(WebView2 web, string pageId) => SettingsSearch.Open(web, pageId);
    private sealed class FixtureThemeStore : IThemeSettingsStore
    {
        private ThemeSettings _settings = new(AppTheme.FgoDark);
        public ThemeSettings Load() => _settings;
        public void Save(ThemeSettings settings) => _settings = settings;
    }
    private sealed class ThemeOwner : ISettingsWebPage
    {
        public string SettingsPageId => "Theme";
        public string ModulePath => "pages/user-profile.js";
        public IReadOnlyList<string> Commands => ["getProfile", "saveProfile", "resetProfile"];
        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken token)
            => ValueTask.FromResult(new WebSurfaceCommandResult(true, new { displayName = "Fixture" }));
    }
    private static async Task Wait(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!await condition() && DateTime.UtcNow < until) await Task.Delay(25);
        Assert.True(await condition(), "Synthetic model settings did not settle.");
    }
    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_MARGIN_SERVICE_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }
    private sealed class ModelOwner : ISettingsWebPage
    {
        public string SettingsPageId => "ModelConnection";
        public string ModulePath => "pages/model-connection.js";
        public IReadOnlyList<string> Commands => ["modelConnection.get", "modelConnection.setDraft", "modelConnection.setShowReasoning", "modelConnection.test", "modelConnection.refreshModels", "modelConnection.save", "modelConnection.clearKey", "modelConnection.selectProfile", "modelConnection.deleteProfile", "modelConnection.createProfile"];
        public List<string> Calls { get; } = [];
        public bool FailSave { get; set; }
        public bool FailRead { get; set; }
        public bool KeyReceived { get; private set; }
        public string? LastSavedProfileName { get; private set; }
        public string? LastSavedBaseUrl { get; private set; }
        public string? LastSavedModelId { get; private set; }
        private readonly Dictionary<string, object?> snapshot = new()
        {
            ["providerId"] = "fixture", ["providers"] = new[] { new { id = "fixture", displayName = "Fixture", defaultBaseUrl = "https://example.invalid/v1" } },
            ["baseUrl"] = "https://example.invalid/v1", ["modelId"] = "manual-fixture",
            ["availableModels"] = new[] { new { id = "fixture-model", displayName = "Fixture model" } },
            ["contextWindowOverrideText"] = "", ["maxOutputTokensText"] = "2048", ["contextLimitText"] = "", ["providerStatusText"] = "", ["modelStatusText"] = "",
            ["keyStateText"] = "已保存密钥", ["isKeySaved"] = true, ["showReasoning"] = false, ["isBusy"] = false, ["statusText"] = "", ["errorText"] = "",
        };
        public void SeedProfiles()
        {
            snapshot["profiles"] = new[] {
                new { id = "main", displayName = "日常对话", providerId = "fixture", presetId = "deepseek", selectedModelId = "live-model", isSaved = true, isActive = true },
                new { id = "backup", displayName = "备用配置", providerId = "fixture", presetId = "openai", selectedModelId = "backup-model", isSaved = true, isActive = false }
            };
            snapshot["presets"] = new[]
            {
                new { id = "deepseek", displayName = "DeepSeek", kind = "fixture", group = "official", defaultBaseUrl = "https://example.invalid/v1", defaultModelId = "live-model" },
                new { id = "openai", displayName = "OpenAI", kind = "fixture", group = "official", defaultBaseUrl = "https://example.invalid/v1", defaultModelId = "backup-model" },
                new { id = "ollama", displayName = "Ollama", kind = "fixture", group = "local", defaultBaseUrl = "http://127.0.0.1:11434/v1", defaultModelId = "local-model" },
                new { id = "custom", displayName = "自定义服务商", kind = "custom", group = "custom", defaultBaseUrl = "", defaultModelId = "" }
            };
            snapshot["selectedProfileId"] = "main";
            snapshot["activeProfileId"] = "main";
            snapshot["activeModelId"] = "live-model";
            snapshot["profileDisplayName"] = "日常对话";
            snapshot["presetId"] = "deepseek";
            snapshot["modelId"] = "live-model";
        }

        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Calls.Add(message.Type);
            var failed = message.Type == "modelConnection.save" && FailSave || message.Type == "modelConnection.get" && FailRead;
            if (Environment.GetEnvironmentVariable("FGO_PET_MARGIN_SERVICE_CAPTURE_DIR") is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "react-settings.jsonl"), JsonSerializer.Serialize(new {
                    time = DateTimeOffset.UtcNow, request = "synthetic-settings", stage = message.Type,
                    result = failed ? "failed" : "confirmed", errorCode = failed ? "SETTINGS_UNAVAILABLE" : null }) + Environment.NewLine);
            }
            if (message.Type == "modelConnection.get" && FailRead) return ValueTask.FromResult(new WebSurfaceCommandResult(false, ErrorCode: "SETTINGS_UNAVAILABLE"));
            snapshot["errorText"] = "";
            if (message.Type == "modelConnection.selectProfile")
            {
                snapshot["selectedProfileId"] = "backup";
                snapshot["profileDisplayName"] = "备用配置";
                snapshot["presetId"] = "openai";
                snapshot["modelId"] = "backup-model";
            }
            if (message.Type == "modelConnection.createProfile")
            {
                Assert.Equal("custom", message.Payload.GetProperty("presetId").GetString());
                snapshot["selectedProfileId"] = "custom-draft";
                snapshot["presetId"] = "custom";
                snapshot["profileDisplayName"] = "自定义服务商";
                snapshot["modelId"] = "";
                snapshot["baseUrl"] = "";
                snapshot["statusText"] = "";
                snapshot["isKeySaved"] = false;
            }
            if (message.Type == "modelConnection.setDraft")
            {
                var field = message.Payload.GetProperty("field").GetString()!;
                if (field == "apiKey") KeyReceived = true;
                else snapshot[field == "displayName" ? "profileDisplayName" : field] = message.Payload.GetProperty("value").GetString();
            }
            if (message.Type == "modelConnection.save")
            {
                if (FailSave)
                {
                    snapshot["errorText"] = "Synthetic save failure <b>literal</b>";
                    return ValueTask.FromResult(new WebSurfaceCommandResult(false, new { snapshot }, "SETTINGS_SAVE_FAILED"));
                }
                snapshot["statusText"] = "已保存 · Fixture";
                LastSavedProfileName = snapshot.GetValueOrDefault("profileDisplayName") as string;
                LastSavedBaseUrl = snapshot["baseUrl"] as string;
                LastSavedModelId = snapshot["modelId"] as string;
                if (snapshot.TryGetValue("selectedProfileId", out var profileId))
                {
                    snapshot["activeProfileId"] = profileId;
                    snapshot["activeModelId"] = snapshot["modelId"];
                }
            }
            if (message.Type == "modelConnection.clearKey") snapshot["isKeySaved"] = false;
            return ValueTask.FromResult(new WebSurfaceCommandResult(true, snapshot));
        }
    }
}
