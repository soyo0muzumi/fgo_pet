using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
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

/// <summary>End-to-end WebView2 verification and screenshot capture for Batch 3 Page 5: Theme (界面主题).</summary>
public sealed class ThemeFlowWebTests
{
    [Fact]
    public async Task Theme_redesign_covers_error_retry_light_dark_system_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch3-theme-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var store = new MemoryThemeStore(new ThemeSettings(AppTheme.FgoLight));
            var systemSource = new MutableSystemThemeSource(AppTheme.FgoLight);
            using var theme = CreateTheme(store, systemSource);

            var gate = new ReadFailureGate { FailReads = true };
            var owner = new GateThemePage(new ThemeWebPage(theme), gate);

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory(nameof(SettingsSection.Theme), _ => throw new InvalidOperationException(),
                    "界面主题", group: "app", order: 1),
            ]);
            var factory = new SettingsWebRootFactory(catalog, [owner], Path.Combine(root, "webview"), theme);
            using var host = factory.CreateView(nameof(SettingsSection.Theme));
            var window = new Window { Content = host, Width = 1050, Height = 780, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());

                // 1. Read failure state & retry recovery
                await Wait(() => IsTrue(web, "document.querySelector('.theme-page')?.dataset.state === 'read-error'"));
                Assert.False(await IsTrue(web, "document.querySelector('[data-retry]').hidden"));
                Assert.True(await IsTrue(web, "Array.from(document.querySelectorAll('input[name=theme-choice]')).every(i => i.disabled)"));
                await Capture(web, "theme-01-read-error-light");

                gate.FailReads = false;
                await Js(web, "document.querySelector('[data-retry]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('.theme-page')?.dataset.state === 'ready'"));

                // 2. Light selected state + localized title check
                Assert.Equal("界面主题", await Text(web, "document.querySelector('#page-title').textContent"));
                Assert.Equal("", await Text(web, "document.querySelector('#page-description').textContent"));
                Assert.Equal("FgoLight", await Text(web, "document.querySelector('input[name=theme-choice]:checked')?.value ?? ''"));
                Assert.Contains("浅色（FGO Light）", await Text(web, "document.querySelector('[data-theme-effective]').textContent"));
                Assert.Equal("light", await Text(web, "getComputedStyle(document.documentElement).colorScheme"));
                await Capture(web, "theme-02-light-selected");

                // 3. Switch to Dark theme
                await Js(web, "document.querySelector('.theme-choice[data-theme-choice=FgoDark]').click()");
                await Wait(() => Task.FromResult(store.Load().Theme == AppTheme.FgoDark));
                await Wait(() => IsTrue(web, "document.querySelector('input[name=theme-choice]:checked')?.value === 'FgoDark' && getComputedStyle(document.documentElement).colorScheme === 'dark'"));
                Assert.Contains("深色（FGO Dark）", await Text(web, "document.querySelector('[data-theme-effective]').textContent"));
                await Capture(web, "theme-03-dark-selected");

                // 4. Switch to Follow Windows (light first, then dark OS broadcast)
                await Js(web, "document.querySelector('.theme-choice[data-theme-choice=System]').click()");
                await Wait(() => Task.FromResult(store.Load().Theme == AppTheme.System));
                await Wait(() => IsTrue(web, "document.querySelector('input[name=theme-choice]:checked')?.value === 'System' && getComputedStyle(document.documentElement).colorScheme === 'light'"));
                Assert.Contains("浅色（FGO Light）", await Text(web, "document.querySelector('[data-theme-effective]').textContent"));
                await Capture(web, "theme-04-system-light");

                systemSource.Change(AppTheme.FgoDark);
                await Wait(() => IsTrue(web, "getComputedStyle(document.documentElement).colorScheme === 'dark'"));
                Assert.Contains("深色（FGO Dark）", await Text(web, "document.querySelector('[data-theme-effective]').textContent"));
                await Capture(web, "theme-05-system-dark");

                // 5. Switch back to Light & verify narrow 360px & 280px viewports have zero overflow
                await Js(web, "document.querySelector('.theme-choice[data-theme-choice=FgoLight]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('input[name=theme-choice]:checked')?.value === 'FgoLight' && getComputedStyle(document.documentElement).colorScheme === 'light'"));

                window.Width = 360;
                window.Height = 780;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth <= 360 && document.documentElement.clientWidth >= 300"));
                Assert.True(await IsTrue(web, "document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                Assert.True(await IsTrue(web, "document.querySelector('main').scrollWidth <= document.querySelector('main').clientWidth"));
                await Capture(web, "theme-06-narrow-360");

                window.Width = 280;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth <= 280"));
                Assert.True(await IsTrue(web, "document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                Assert.True(await IsTrue(web, "document.querySelector('main').scrollWidth <= document.querySelector('main').clientWidth"));
                await Capture(web, "theme-07-narrow-280");
            }
            finally
            {
                window.Close();
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Closed));
                try { Directory.Delete(root, recursive: true); } catch { /* Best-effort temp cleanup. */ }
            }
        });
    }

    private static ThemeService CreateTheme(IThemeSettingsStore store, ISystemThemeSource systemTheme)
    {
        var service = new ThemeService(store, new ResourceDictionary(), selected =>
        {
            var dark = selected == AppTheme.FgoDark;
            return new ResourceDictionary
            {
                ["Semantic.ContentColor"] = dark ? Color.FromRgb(41, 38, 41) : Color.FromRgb(255, 255, 255),
                ["Semantic.SubtleColor"] = dark ? Color.FromRgb(32, 30, 32) : Color.FromRgb(250, 247, 242),
                ["Semantic.PrimaryTextColor"] = dark ? Color.FromRgb(242, 237, 230) : Color.FromRgb(46, 42, 38),
                ["Semantic.SecondaryTextColor"] = dark ? Color.FromRgb(182, 174, 165) : Color.FromRgb(109, 102, 94),
                ["Semantic.BorderDecorativeColor"] = dark ? Color.FromRgb(59, 53, 56) : Color.FromRgb(232, 224, 213),
                ["Semantic.PrimaryActionColor"] = dark ? Color.FromRgb(231, 150, 190) : Color.FromRgb(245, 191, 217),
                ["Semantic.OnPrimaryActionColor"] = dark ? Color.FromRgb(40, 16, 28) : Color.FromRgb(74, 28, 51),
                ["DangerColor"] = dark ? Color.FromRgb(248, 113, 113) : Color.FromRgb(180, 35, 24),
            };
        }, systemTheme);
        service.Initialize();
        return service;
    }

    private static async Task Js(WebView2 web, string script) => await web.CoreWebView2.ExecuteScriptAsync(script);

    private static async Task<bool> IsTrue(WebView2 web, string expression)
    {
        using var json = JsonDocument.Parse(await web.CoreWebView2.ExecuteScriptAsync($"Boolean({expression})"));
        return json.RootElement.ValueKind == JsonValueKind.True;
    }

    private static async Task<string> Text(WebView2 web, string expression)
    {
        using var json = JsonDocument.Parse(await web.CoreWebView2.ExecuteScriptAsync(expression));
        return json.RootElement.ValueKind == JsonValueKind.String ? json.RootElement.GetString() ?? string.Empty : json.RootElement.GetRawText();
    }

    private static async Task Wait(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (!await condition() && DateTime.UtcNow < deadline) await Task.Delay(25);
        Assert.True(await condition(), "ThemeFlowWebTests timed out waiting for UI condition.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_BATCH3_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(250);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class MemoryThemeStore(ThemeSettings initial) : IThemeSettingsStore
    {
        private ThemeSettings _value = initial;
        public ThemeSettings Load() => _value;
        public void Save(ThemeSettings settings) => _value = settings;
    }

    private sealed class MutableSystemThemeSource(AppTheme initial) : ISystemThemeSource
    {
        private AppTheme _current = initial;
        public event EventHandler? Changed;
        public AppTheme ReadTheme() => _current;
        public void Change(AppTheme next)
        {
            _current = next;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class ReadFailureGate
    {
        public bool FailReads { get; set; }
    }

    private sealed class GateThemePage(ISettingsWebPage inner, ReadFailureGate gate) : ISettingsWebPage
    {
        public string SettingsPageId => inner.SettingsPageId;
        public string ModulePath => inner.ModulePath;
        public IReadOnlyList<string> Commands => inner.Commands;
        public ISettingsWebPage CreateSession() => new GateThemePage(inner.CreateSession(), gate);
        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (gate.FailReads && message.Type == "theme.get")
                return ValueTask.FromResult(new WebSurfaceCommandResult(false, ErrorCode: "SETTINGS_UNAVAILABLE"));
            return inner.HandleCommandAsync(message, cancellationToken);
        }
    }
}
