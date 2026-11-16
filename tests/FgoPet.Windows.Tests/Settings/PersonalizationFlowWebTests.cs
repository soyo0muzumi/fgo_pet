using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FgoPet.App.Servants;
using FgoPet.App.Settings;
using FgoPet.App.Theming;
using FgoPet.Character.Settings;
using FgoPet.Core.Geometry;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.Core.Settings;
using FgoPet.Extensibility;
using FgoPet.Platform.Settings;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

/// <summary>End-to-end WebView2 verification and screenshot capture for Batch 3 Page 3: Personalization (桌宠外观).</summary>
public sealed class PersonalizationFlowWebTests
{
    [Fact]
    public async Task Personalization_redesign_covers_empty_populated_scale_presence_reset_dark_error_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch3-personalization-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var previewPath = Path.Combine(root, "mash-preview.png");
            WritePastelPreviewPng(previewPath);

            // Part A: Empty state + Unavailable RolePackages migration fallback + Read error -> Retry recovery.
            {
                var emptyStore = new FaultingCharacterStore(new CharacterSettings
                {
                    Selection = null,
                    Scale = 0.50,
                    Topmost = true,
                    AutoCollapseExpandedPanel = true,
                })
                {
                    FailLoad = true,
                };
                var themeStore = new MemoryThemeStore(new ThemeSettings(AppTheme.System));
                using var theme = CreateTheme(themeStore, systemTheme: AppTheme.FgoLight);
                var portrait = new RecordingPortraitController();
                var emptyRepo = new FakeArtRepository([]);
                var emptyLib = new ServantLibraryViewModel(emptyRepo, new FakePackInstaller(), portrait, emptyStore);
                var page = new PersonalizationWebPage(emptyStore, portrait, theme, emptyLib);

                var singleCatalog = new SettingsPageCatalog([
                    new SettingsPageViewFactory(nameof(SettingsSection.Personalization), _ => throw new InvalidOperationException(),
                        "桌宠外观", group: "companion", order: 10),
                ]);
                var factory = new SettingsWebRootFactory(singleCatalog, [page], Path.Combine(root, "webview-empty"), theme);
                using var host = factory.CreateView(nameof(SettingsSection.Personalization));
                var window = new Window { Content = host, Width = 1050, Height = 820, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                window.Show();
                try
                {
                    await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                    var web = Assert.Single(host.Children.OfType<WebView2>());

                    // Verify read-error clarity at full opacity (never washed out).
                    await Wait(() => IsTrue(web, "document.querySelector('.pref-page')?.dataset.state === 'read-error'"));
                    Assert.Equal("1", await Text(web, "getComputedStyle(document.querySelector('.pref-page')).opacity"));
                    Assert.Equal("读取失败", await Text(web, "document.querySelector('[data-state-pill-text]').textContent"));
                    Assert.False(await IsTrue(web, "document.querySelector('[data-error-box]').hidden"));
                    Assert.False(await IsTrue(web, "document.querySelector('[data-retry]').hidden"));
                    await Capture(web, "personalization-04-error-recovery");

                    // Retry recovery into clean empty-character state.
                    emptyStore.FailLoad = false;
                    await Js(web, "document.querySelector('[data-retry]').click()");
                    await Wait(() => IsTrue(web, "document.querySelector('.pref-page')?.dataset.state === 'ready'"));

                    Assert.Equal("桌宠外观", await Text(web, "document.querySelector('#page-title').textContent"));
                    Assert.Equal("", await Text(web, "document.querySelector('#page-description').textContent"));
                    Assert.Equal("已同步桌面", await Text(web, "document.querySelector('[data-state-pill-text]').textContent"));
                    Assert.Equal("尚未选择桌面角色", await Text(web, "document.querySelector('[data-role-name]').textContent"));
                    Assert.Equal("选择角色", await Text(web, "document.querySelector('[data-role-cta-text]').textContent"));
                    Assert.Equal("当前 · 50%", await Text(web, "document.querySelector('[data-scale-badge]').textContent"));
                    Assert.Equal("0.5", await Text(web, "document.querySelector('[data-scale-preview]').dataset.scale"));
                    Assert.True(await IsTrue(web, "document.querySelector('.pref-scale-choice input[value=\"0.5\"]').checked"));
                    Assert.True(await IsTrue(web, "!document.querySelector('.companion-more').open"));
                    await Capture(web, "personalization-01-empty-light");

                    // Clicking role action without RolePackages in catalog shows calm migration guidance.
                    Assert.True(await IsTrue(web, "document.querySelector('#pref-role-migration').hidden"));
                    await Js(web, "document.querySelector('[data-role-change]').click()");
                    await Wait(() => IsTrue(web, "!document.querySelector('#pref-role-migration').hidden"));

                    // Write error rollback & retry recovery.
                    emptyStore.FailSave = true;
                    await Js(web, "document.querySelector('.pref-scale-choice input[value=\"0.75\"] + span').click()");
                    await Wait(() => IsTrue(web, "!document.querySelector('[data-error-box]').hidden && document.querySelector('.pref-scale-choice input[value=\"0.5\"]').checked"));
                    Assert.Equal("当前 · 50%", await Text(web, "document.querySelector('[data-scale-badge]').textContent"));

                    emptyStore.FailSave = false;
                    await Js(web, "document.querySelector('[data-retry]').click()");
                    await Wait(() => IsTrue(web, "document.querySelector('[data-error-box]').hidden && document.querySelector('[data-scale-badge]').textContent === '当前 · 75%'"));
                    Assert.Equal(0.75, emptyStore.Value.Scale, 2);
                }
                finally
                {
                    window.Close();
                }
            }

            // Part B: Populated role + Scale & Switches + More Preferences + Reset + Dark mode + Narrow responsive + RolePackages navigation.
            {
                var store = new FaultingCharacterStore(new CharacterSettings
                {
                    Selection = new PortraitSelection("pack.mash", "daily", "1.0.0"),
                    Scale = 0.60,
                    Topmost = true,
                    AutoCollapseExpandedPanel = false,
                });
                var themeStore = new MemoryThemeStore(new ThemeSettings(AppTheme.System));
                using var theme = CreateTheme(themeStore, systemTheme: AppTheme.FgoLight);
                var portrait = new RecordingPortraitController();
                var servant = new InstalledServant(
                    "pack.mash",
                    "mash",
                    "玛修·基列莱特",
                    previewPath,
                    "FGO Pet",
                    [new ServantAppearance("daily", "1.0.0", Path.GetDirectoryName(previewPath)!, previewPath)])
                {
                    PackageVersion = "1.0.0",
                };
                var repo = new FakeArtRepository([servant]);
                var lib = new ServantLibraryViewModel(repo, new FakePackInstaller(), portrait, store);
                await lib.LoadAsync();

                var page = new PersonalizationWebPage(store, portrait, theme, lib);
                var stubRolePage = new StubRolePackagesPage();
                var catalog = new SettingsPageCatalog([
                    new SettingsPageViewFactory(nameof(SettingsSection.Personalization), _ => throw new InvalidOperationException(),
                        "桌宠外观", group: "companion", order: 10),
                    new SettingsPageViewFactory(nameof(SettingsSection.RolePackages), _ => throw new InvalidOperationException(),
                        "角色包", group: "companion", order: 20),
                ]);
                var factory = new SettingsWebRootFactory(catalog, [page, stubRolePage], Path.Combine(root, "webview-main"), theme);
                using var host = factory.CreateView(nameof(SettingsSection.Personalization));
                var window = new Window { Content = host, Width = 1050, Height = 820, ShowInTaskbar = false, Left = -10000, Top = -10000 };
                window.Show();
                try
                {
                    await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                    var web = Assert.Single(host.Children.OfType<WebView2>());
                    await Wait(() => IsTrue(web, "document.querySelector('.pref-page')?.dataset.state === 'ready'"));

                    Assert.Equal("玛修·基列莱特", await Text(web, "document.querySelector('[data-role-name]').textContent"));
                    Assert.Equal("陪伴中", await Text(web, "document.querySelector('[data-role-badge]').textContent"));
                    Assert.Equal("更换角色", await Text(web, "document.querySelector('[data-role-cta-text]').textContent"));
                    await Wait(() => IsTrue(web, "!document.querySelector('[data-role-image]').hidden && document.querySelector('[data-role-image]').complete && document.querySelector('[data-role-image]').naturalWidth > 0"));

                    // Change scale to 75% and toggle both presence switches.
                    await Js(web, "document.querySelector('.pref-scale-choice input[value=\"0.75\"] + span').click()");
                    await Wait(() => IsTrue(web, "document.querySelector('[data-scale-badge]').textContent === '当前 · 75%' && document.querySelector('[data-scale-preview]').dataset.scale === '0.75'"));
                    await Js(web, "document.querySelector('[data-field=\"topmost\"]').click()");
                    await Wait(() => IsTrue(web, "!document.querySelector('[data-field=\"topmost\"]').checked"));
                    await Js(web, "document.querySelector('[data-field=\"autoCollapseExpandedPanel\"]').click()");
                    await Wait(() => IsTrue(web, "document.querySelector('[data-field=\"autoCollapseExpandedPanel\"]').checked"));

                    Assert.Equal(0.75, store.Value.Scale, 2);
                    Assert.False(store.Value.Topmost);
                    Assert.True(store.Value.AutoCollapseExpandedPanel);
                    Assert.Contains(0.75, portrait.Scales);
                    await Capture(web, "personalization-02-populated-light");

                    // Expand More preferences -> Reset defaults -> Switch theme to FgoDark.
                    await Js(web, "document.querySelector('.companion-more > summary').click()");
                    await Wait(() => IsTrue(web, "document.querySelector('.companion-more').open"));

                    await Js(web, "document.querySelector('[data-reset]').click()");
                    await Wait(() => IsTrue(web, "document.querySelector('[data-status]').textContent.includes('已恢复默认个性化设置') && document.querySelector('[data-scale-badge]').textContent === '当前 · 50%'"));
                    Assert.Equal(0.50, store.Value.Scale, 2);
                    Assert.True(store.Value.Topmost);
                    Assert.True(store.Value.AutoCollapseExpandedPanel);

                    await Js(web, "document.querySelector('.pref-theme-choice[data-theme-choice=\"FgoDark\"]').click()");
                    await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark' && document.querySelector('.pref-theme-choice[data-theme-choice=\"FgoDark\"]').classList.contains('is-selected') && getComputedStyle(document.querySelector('.pf-panel')).backgroundColor === 'rgb(41, 38, 41)'"));
                    Assert.Equal(AppTheme.FgoDark, themeStore.Value.Theme);
                    await Js(web, "document.getElementById('settings-scroll').scrollTop = 0");
                    await Capture(web, "personalization-03-more-open-dark");
                    await Js(web, "document.querySelector('.companion-more').scrollIntoView({block:'center'})");
                    await Capture(web, "personalization-03b-more-open-dark-scrolled");

                    // Restore light theme & inspect narrow 360px and 280px responsive viewports (zero horizontal overflow).
                    await Js(web, "document.querySelector('.pref-theme-choice[data-theme-choice=\"FgoLight\"]').click()");
                    await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                    await Js(web, "document.querySelector('.companion-more > summary').click()");
                    await Wait(() => IsTrue(web, "!document.querySelector('.companion-more').open"));
                    await Js(web, "document.getElementById('settings-scroll').scrollTop = 0");

                    window.Width = 360;
                    await Wait(() => IsTrue(web, "innerWidth <= 360 && document.documentElement.scrollWidth <= innerWidth"));
                    await Capture(web, "personalization-05-narrow-360");
                    await Js(web, "document.querySelector('.pf-switch-list').scrollIntoView({block:'center'})");
                    await Capture(web, "personalization-05b-narrow-360-scrolled");

                    window.Width = 280;
                    await Wait(() => IsTrue(web, "innerWidth <= 280 && document.documentElement.scrollWidth <= innerWidth"));
                    await Capture(web, "personalization-06-narrow-280");

                    // Navigate cleanly to RolePackages via primary role CTA.
                    window.Width = 1050;
                    await Wait(() => IsTrue(web, "innerWidth >= 900"));
                    await Js(web, "document.querySelector('[data-role-change]').click()");
                    await Wait(() => IsTrue(web, "document.body.dataset.pageId === 'RolePackages'"));
                }
                finally
                {
                    window.Close();
                    try { Directory.Delete(root, recursive: true); } catch { /* ignore temp cleanup races */ }
                }
            }
        });
    }

    private static ThemeService CreateTheme(IThemeSettingsStore store, AppTheme systemTheme)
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
        }, new FixedSystemTheme(systemTheme));
        service.Initialize();
        return service;
    }

    private static void WritePastelPreviewPng(string path)
    {
        const int width = 120;
        const int height = 168;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(253, 242, 247)), null, new Rect(8, 10, 104, 148), 16, 16);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(245, 191, 217)), null, new Point(60, 56), 22, 22);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(167, 139, 250)), null, new Rect(30, 86, 60, 58), 22, 22);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static Task<string> Js(WebView2 web, string script) => web.CoreWebView2.ExecuteScriptAsync(script);
    private static async Task<bool> IsTrue(WebView2 web, string expr) => await Js(web, $"Boolean({expr})") == "true";
    private static async Task<string> Text(WebView2 web, string expr) => JsonSerializer.Deserialize<string>(await Js(web, expr)) ?? "";

    private static async Task Wait(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!await condition() && DateTime.UtcNow < until) await Task.Delay(25);
        Assert.True(await condition(), "Batch 3 Personalization flow did not reach the expected state.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_BATCH3_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(250);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class FaultingCharacterStore(CharacterSettings initial) : ICharacterSettingsStore
    {
        public CharacterSettings Value { get; private set; } = initial;
        public bool FailLoad { get; set; }
        public bool FailSave { get; set; }

        public CharacterSettings Load()
        {
            if (FailLoad) throw new InvalidOperationException("模拟读取桌面角色设置失败。");
            return Value;
        }

        public void Save(CharacterSettings settings)
        {
            if (FailSave) throw new InvalidOperationException("模拟写入桌面角色设置失败。");
            Value = settings;
        }
    }

    private sealed class MemoryThemeStore(ThemeSettings initial) : IThemeSettingsStore
    {
        public ThemeSettings Value { get; private set; } = initial;
        public ThemeSettings Load() => Value;
        public void Save(ThemeSettings settings) => Value = settings;
    }

    private sealed class FixedSystemTheme(AppTheme theme) : ISystemThemeSource
    {
        public event EventHandler? Changed { add { } remove { } }
        public AppTheme ReadTheme() => theme;
    }

    private sealed class RecordingPortraitController : IPortraitController
    {
        public List<double> Scales { get; } = [];
        public Task ActivateAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.CompletedTask;
        public void SetExpression(ExpressionSemantic semantic) { }
        public void SetScale(double scale) => Scales.Add(scale);
        public void ApplyDpi(Dpi2 dpi) { }
    }

    private sealed class FakeArtRepository(IReadOnlyList<InstalledServant> servants) : IArtPackageRepository
    {
        public Task<PackCatalog> ScanAsync(CancellationToken cancellationToken) => Task.FromResult(new PackCatalog([]));
        public Task<IReadOnlyList<InstalledServant>> ListServantsAsync(CancellationToken cancellationToken) => Task.FromResult(servants);
        public Task<AppearanceLocation?> GetAppearanceAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.FromResult<AppearanceLocation?>(null);
        public Task<AppearanceLocation?> ResolveStartupSelectionAsync(PortraitSelection? requested, CancellationToken cancellationToken) => Task.FromResult<AppearanceLocation?>(null);
        public Task<bool> RemoveAsync(string packageId, string packageVersion, CancellationToken cancellationToken) => Task.FromResult(false);
        public Task MarkLastKnownGoodAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakePackInstaller : IPackInstaller
    {
        public Task<PackInstallResult> InstallAsync(string archivePath, CancellationToken cancellationToken)
            => Task.FromResult(new PackInstallResult(false, null, null));
    }

    private sealed class StubRolePackagesPage : ISettingsWebPage
    {
        public string SettingsPageId => nameof(SettingsSection.RolePackages);
        public string CommandPrefix => "rolePackages";
        public string ModulePath => "pages/role-packages.js";
        public IReadOnlyList<string> Commands => ["rolePackages.get"];
        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken cancellationToken)
            => ValueTask.FromResult(new WebSurfaceCommandResult(true, new { roles = Array.Empty<object>(), selectedRole = (object?)null }));
    }
}
