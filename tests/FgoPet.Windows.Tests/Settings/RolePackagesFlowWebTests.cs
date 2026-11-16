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

/// <summary>End-to-end WebView2 verification and screenshot capture for Batch 3 Page 4: RolePackages (角色包).</summary>
public sealed class RolePackagesFlowWebTests
{
    [Fact]
    public async Task RolePackages_redesign_covers_catalog_import_detail_tabs_address_settings_dark_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch3-rolepackages-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var mashPreview = Path.Combine(root, "mash-preview.png");
            var erinPreview = Path.Combine(root, "erin-preview.png");
            WritePastelPreviewPng(mashPreview, Color.FromRgb(245, 191, 217), Color.FromRgb(167, 139, 250));
            WritePastelPreviewPng(erinPreview, Color.FromRgb(103, 232, 249), Color.FromRgb(244, 122, 189));

            var mashServant = new InstalledServant(
                "mash.builtin",
                "mash",
                "玛修 · 基列莱特",
                mashPreview,
                "embedded",
                [
                    new ServantAppearance("classic", "1.2.0", Path.Combine(root, "mash-pack"), mashPreview),
                    new ServantAppearance("summer", "1.2.0", Path.Combine(root, "mash-pack"), mashPreview),
                ])
            {
                PackageVersion = "1.2.0",
                MinAppVersion = "1.0.0",
                DefaultAddress = "前辈",
                Capabilities = ["art.v3", "persona.v1"],
                Settings =
                [
                    new PackSettingDefinition { Key = "holiday_greeting", Label = "节假日主动问候", Type = PackSettingType.Toggle, Default = "true" },
                    new PackSettingDefinition { Key = "tone", Label = "日常语气", Type = PackSettingType.Choice, Default = "温柔", Options = ["温柔", "活泼"] },
                    new PackSettingDefinition { Key = "signature", Label = "开场问候语", Type = PackSettingType.Text, Default = "前辈！" },
                ],
            };

            var altriaServant = new InstalledServant(
                "community.altria",
                "altria",
                "阿尔托莉雅 · 巡礼",
                null,
                "community",
                [new ServantAppearance("default", "0.9.1", Path.Combine(root, "altria-pack"), null)])
            {
                PackageVersion = "0.9.1",
                MinAppVersion = "1.0.0",
                DefaultAddress = "Master",
                Capabilities = ["art.v3"],
                Settings = [],
            };

            var erinServant = new InstalledServant(
                "community.erin",
                "erin",
                "艾琳 · 测试包",
                erinPreview,
                "community",
                [new ServantAppearance("daily", "1.0.0", Path.Combine(root, "erin-pack"), erinPreview)])
            {
                PackageVersion = "1.0.0",
                MinAppVersion = "1.0.0",
                DefaultAddress = "搭档",
                Capabilities = ["art.v3"],
                Settings = [],
            };

            var settingsStore = new MemoryCharacterStore(new CharacterSettings
            {
                Selection = new PortraitSelection("mash.builtin", "classic", "1.2.0"),
                PackageSettings = new Dictionary<string, IReadOnlyDictionary<string, string>>
                {
                    ["mash"] = new Dictionary<string, string>
                    {
                        ["holiday_greeting"] = "true",
                        ["tone"] = "温柔",
                        ["signature"] = "前辈！",
                    },
                },
            });

            var repository = new FlowArtRepository(root, [mashServant, altriaServant]);
            var installer = new FlowPackInstaller(() => repository.AddServant(erinServant));
            var portrait = new RecordingPortraitController();
            var openedFolders = new List<string>();
            var library = new ServantLibraryViewModel(repository, installer, portrait, settingsStore, openedFolders.Add);

            string? pickedFile = null;
            var owner = new RolePackagesWebPage(settingsStore, library, () => pickedFile);
            var stubPersonalization = new StubPersonalizationPage();

            var themeStore = new MemoryThemeStore(new ThemeSettings(AppTheme.FgoLight));
            using var theme = CreateTheme(themeStore, systemTheme: AppTheme.FgoLight);

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory(nameof(SettingsSection.Personalization), _ => throw new InvalidOperationException(),
                    "桌宠外观", group: "companion", order: 1),
                new SettingsPageViewFactory(nameof(SettingsSection.RolePackages), _ => throw new InvalidOperationException(),
                    "角色包", group: "companion", order: 2),
            ]);
            var factory = new SettingsWebRootFactory(catalog, [stubPersonalization, owner], Path.Combine(root, "webview"), theme);
            using var host = factory.CreateView(nameof(SettingsSection.RolePackages));
            var window = new Window { Content = host, Width = 1050, Height = 820, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());

                // 1. Initial catalog verification (light mode)
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-package-card]').length === 2"));
                Assert.Equal("角色包", await Text(web, "document.querySelector('#page-title').textContent"));
                Assert.Equal("", await Text(web, "document.querySelector('#page-description').textContent"));
                Assert.Equal("已发现 2 个从者", await Text(web, "document.querySelector('[data-scan-status]').textContent"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-package-card][data-package-id=\"mash.builtin\"]').classList.contains('is-active')"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-install-package]').disabled"));
                Assert.False(await IsTrue(web, "document.querySelector('[data-back-to-personalization]').hidden"));
                await Capture(web, "rolepackages-01-catalog-light");

                // 2. Search filtering + empty state + clear search button
                await Js(web, "(() => { const s=document.querySelector('[data-catalog-search]'); s.value='阿尔'; s.dispatchEvent(new Event('input',{bubbles:true})); })()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-package-card]').length === 1 && document.querySelector('[data-package-card]').dataset.packageId === 'community.altria'"));

                await Js(web, "(() => { const s=document.querySelector('[data-catalog-search]'); s.value='不存在的角色'; s.dispatchEvent(new Event('input',{bubbles:true})); })()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-package-card]').length === 0 && !document.querySelector('[data-catalog-empty]').hidden"));

                await Js(web, "document.querySelector('[data-clear-search]').click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-package-card]').length === 2 && document.querySelector('[data-catalog-empty]').hidden"));

                // 3. Pick local .fgopetpack + install diagnostic failure + retry success
                pickedFile = Path.Combine(root, "sample-new.fgopetpack");
                await Js(web, "document.querySelector('[data-select-file]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-selected-file-name]').textContent === 'sample-new.fgopetpack' && !document.querySelector('[data-install-package]').disabled"));
                Assert.Equal("true", await Text(web, "document.querySelector('[data-selected-file-name]').dataset.hasFile"));

                installer.FailNext = true;
                await Js(web, "document.querySelector('[data-install-package]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-diagnostic]').hidden"));
                Assert.Contains("错误 PackageArchiveInvalid", await Text(web, "document.querySelector('[data-diagnostic-heading]').textContent"));
                Assert.Contains("PackageArchiveInvalid manifest.json", await Text(web, "document.querySelector('[data-diagnostic-text]').textContent"));
                await Capture(web, "rolepackages-02-import-diagnostic");

                installer.FailNext = false;
                await Js(web, "document.querySelector('[data-install-package]').click()");
                await Wait(() => IsTrue(web, "document.querySelectorAll('[data-package-card]').length === 3 && document.querySelector('[data-diagnostic]').hidden"));
                Assert.Equal("已发现 3 个从者", await Text(web, "document.querySelector('[data-scan-status]').textContent"));

                // 4. Open active embedded detail (Appearance tab, switch appearance & activate)
                await Js(web, "document.querySelector('[data-package-card][data-package-id=\"mash.builtin\"] [data-open-package]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-route=\"detail\"]').hidden && document.querySelector('[data-detail-name]').textContent === '玛修 · 基列莱特'"));
                Assert.Equal("陪伴中", await Text(web, "document.querySelector('[data-detail-active-pill]').textContent"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-uninstall-package]').disabled"));
                await Capture(web, "rolepackages-03-detail-appearance-light");

                await Js(web, "document.querySelector('[data-appearance-select][value=\"summer\"]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-appearance-select][value=\"summer\"]').checked"));
                await Js(web, "document.querySelector('[data-activate-appearance]').click()");
                await Wait(() => Task.FromResult(portrait.Activations.Any(a => a.PackageId == "mash.builtin" && a.AppearanceId == "summer")));
                Assert.True(await IsTrue(web, "document.querySelector('[data-appearance-select][value=\"summer\"]').closest('.rp-appearance-choice').querySelector('.rp-current-tag') !== null"));

                // Open folder from detail
                await Js(web, "document.querySelector('[data-open-detail-folder]').click()");
                await Wait(() => Task.FromResult(openedFolders.Count == 1));

                // 5. Switch to Address tab, edit custom address & save
                await Js(web, "document.querySelector('[data-section=\"address\"]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-section-panel=\"address\"]').hidden"));
                Assert.Equal("角色包声明：前辈", await Text(web, "document.querySelector('[data-address-default]').textContent"));

                await Js(web, "document.querySelector('[data-address-mode=\"custom\"]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-custom-address]').disabled"));
                await Js(web, "(() => { const el=document.querySelector('[data-custom-address]'); el.value='主君大人'; el.dispatchEvent(new Event('input',{bubbles:true})); })()");
                await Js(web, "document.querySelector('[data-save-address]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-address-status]').textContent === '称呼已保存。'"));
                Assert.Equal("主君大人", settingsStore.Load().ServantPreferences["mash"].AddressText);
                await Capture(web, "rolepackages-04-detail-address-light");

                // 6. Switch to Package Info & Settings tab, edit & save settings, then test Dark mode
                await Js(web, "document.querySelector('[data-section=\"packageInfo\"]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-section-panel=\"packageInfo\"]').hidden"));
                await Js(web, "(() => { const sel=document.querySelector('[data-setting-choice][data-setting-key=\"tone\"]'); sel.value='活泼'; sel.dispatchEvent(new Event('change',{bubbles:true})); const txt=document.querySelector('[data-setting-text][data-setting-key=\"signature\"]'); txt.value='今天也请多指教！'; txt.dispatchEvent(new Event('input',{bubbles:true})); })()");
                await Js(web, "document.querySelector('[data-save-package-settings]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-package-settings-status]').textContent === '角色包设置已保存。'"));
                Assert.Equal("活泼", settingsStore.Load().PackageSettings["mash"]["tone"]);
                Assert.Equal("今天也请多指教！", settingsStore.Load().PackageSettings["mash"]["signature"]);

                theme.Select(AppTheme.FgoDark);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark'"));
                await Capture(web, "rolepackages-05-detail-info-dark");

                // 7. Narrow 280px detail layout overflow check
                theme.Select(AppTheme.FgoLight);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                window.Width = 280;
                window.Height = 780;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth <= 280"));
                Assert.True(await IsTrue(web, "document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                Assert.True(await IsTrue(web, "document.querySelector('main').scrollWidth <= document.querySelector('main').clientWidth"));
                await Capture(web, "rolepackages-07-narrow-280-detail");

                // 8. Return to catalog via shell back + narrow 360px + uninstall community package
                await Js(web, "document.querySelector('#settings-back').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-route=\"catalog\"]').hidden"));
                window.Width = 360;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth <= 360 && document.documentElement.clientWidth >= 300"));
                Assert.True(await IsTrue(web, "document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                await Capture(web, "rolepackages-06-narrow-360-catalog");

                // Uninstall non-active community package
                window.Width = 1050;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth > 800"));
                await Js(web, "document.querySelector('[data-package-card][data-package-id=\"community.erin\"] [data-open-package]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-route=\"detail\"]').hidden && document.querySelector('[data-detail-name]').textContent === '艾琳 · 测试包'"));
                Assert.False(await IsTrue(web, "document.querySelector('[data-uninstall-package]').disabled"));
                await Js(web, "window.confirm = () => true; document.querySelector('[data-uninstall-package]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-route=\"catalog\"]').hidden && document.querySelectorAll('[data-package-card]').length === 2"));
            }
            finally
            {
                window.Close();
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Closed));
                try { Directory.Delete(root, recursive: true); } catch { /* Best-effort temp cleanup. */ }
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

    private static void WritePastelPreviewPng(string path, Color topColor, Color bottomColor)
    {
        const int width = 120;
        const int height = 168;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(253, 242, 247)), null, new Rect(8, 10, 104, 148), 16, 16);
            dc.DrawEllipse(new SolidColorBrush(topColor), null, new Point(60, 56), 22, 22);
            dc.DrawRoundedRectangle(new SolidColorBrush(bottomColor), null, new Rect(30, 86, 60, 58), 22, 22);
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
        Assert.True(await condition(), "Batch 3 RolePackages flow did not reach the expected state.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_BATCH3_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(250);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class MemoryCharacterStore(CharacterSettings initial) : ICharacterSettingsStore
    {
        private CharacterSettings _value = initial;
        public CharacterSettings Load() => _value;
        public void Save(CharacterSettings settings) => _value = settings;
    }

    private sealed class MemoryThemeStore(ThemeSettings initial) : IThemeSettingsStore
    {
        private ThemeSettings _value = initial;
        public ThemeSettings Load() => _value;
        public void Save(ThemeSettings settings) => _value = settings;
    }

    private sealed class FixedSystemTheme(AppTheme theme) : ISystemThemeSource
    {
        public event EventHandler? Changed { add { } remove { } }
        public AppTheme ReadTheme() => theme;
    }

    private sealed class RecordingPortraitController : IPortraitController
    {
        public List<PortraitSelection> Activations { get; } = [];
        public Task ActivateAsync(PortraitSelection selection, CancellationToken cancellationToken)
        {
            Activations.Add(selection);
            return Task.CompletedTask;
        }
        public void SetExpression(ExpressionSemantic semantic) { }
        public void SetScale(double scale) { }
        public void ApplyDpi(Dpi2 dpi) { }
    }

    private sealed class FlowArtRepository(string root, List<InstalledServant> initial) : IArtPackageRepository
    {
        private readonly List<InstalledServant> _servants = [.. initial];

        public void AddServant(InstalledServant servant)
        {
            if (_servants.All(s => s.PackageId != servant.PackageId))
                _servants.Add(servant);
        }

        public Task<IReadOnlyList<InstalledServant>> ListServantsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InstalledServant>>(_servants.ToArray());

        public Task<PackCatalog> ScanAsync(CancellationToken cancellationToken)
        {
            var packs = _servants.Select(servant => new InstalledPack(
                servant.PackageId,
                servant.PackageVersion,
                SemVersion.Parse(string.IsNullOrWhiteSpace(servant.PackageVersion) ? "1.0.0" : servant.PackageVersion),
                Path.Combine(root, servant.PackageId),
                servant.ServantId,
                servant.DisplayName,
                servant.PreviewPath,
                servant.Publisher ?? "community",
                servant.Appearances.Select(a => new AppearanceSlot(a.AppearanceId, $"appearances/{a.AppearanceId}/manifest.json")).ToArray()))
                .ToArray();
            return Task.FromResult(new PackCatalog(packs));
        }

        public Task<AppearanceLocation?> GetAppearanceAsync(PortraitSelection selection, CancellationToken cancellationToken) =>
            Task.FromResult<AppearanceLocation?>(null);

        public Task<AppearanceLocation?> ResolveStartupSelectionAsync(PortraitSelection? requested, CancellationToken cancellationToken) =>
            Task.FromResult<AppearanceLocation?>(null);

        public Task<bool> RemoveAsync(string packageId, string packageVersion, CancellationToken cancellationToken)
        {
            var removed = _servants.RemoveAll(s => s.PackageId == packageId) > 0;
            return Task.FromResult(removed);
        }

        public Task MarkLastKnownGoodAsync(PortraitSelection selection, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FlowPackInstaller(Action onInstallSuccess) : IPackInstaller
    {
        public bool FailNext { get; set; }

        public Task<PackInstallResult> InstallAsync(string archivePath, CancellationToken cancellationToken)
        {
            if (FailNext)
            {
                return Task.FromResult(new PackInstallResult(false, null,
                    new PackFailure(PackErrorCode.PackageArchiveInvalid, "Invalid pack manifest digest.", "manifest.json")));
            }
            onInstallSuccess();
            return Task.FromResult(new PackInstallResult(true, null, null));
        }
    }

    private sealed class StubPersonalizationPage : ISettingsWebPage
    {
        public string SettingsPageId => nameof(SettingsSection.Personalization);
        public string CommandPrefix => "personalization";
        public string ModulePath => "pages/personalization.js";
        public IReadOnlyList<string> Commands => ["personalization.get"];
        public ISettingsWebPage CreateSession() => new StubPersonalizationPage();
        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new WebSurfaceCommandResult(true, new { }));
    }
}
