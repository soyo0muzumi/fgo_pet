using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using FgoPet.App.Memory;
using FgoPet.App.Privacy;
using FgoPet.App.Settings;
using FgoPet.App.Theming;
using FgoPet.Core.Backup;
using FgoPet.Core.Memory;
using FgoPet.Core.Settings;
using FgoPet.Extensibility;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Persistence;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

/// <summary>End-to-end WebView2 verification and screenshot capture for Batch 3 Page 6: Privacy (本地数据与备份).</summary>
public sealed class PrivacyFlowWebTests
{
    [Fact]
    public async Task Privacy_redesign_covers_read_error_retry_actions_confirms_dark_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch3-privacy-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var dbPath = Path.Combine(root, "runtime.db");
            var database = new RuntimeDatabase(dbPath, pooling: false);
            new RuntimeDatabaseMigrator(database).Migrate();
            var memories = new MemoryCandidateService(new SqliteMemoryRepository(database), TimeProvider.System);
            var exporter = new RecordingExporter();
            var deleter = new RecordingDeleter();
            var picker = new RecordingPicker
            {
                ExportDestination = @"C:\secret\privacy-export.zip",
                BackupDestination = @"C:\secret\privacy-backup.fgopetbackup",
                BackupSource = @"C:\secret\privacy-restore.fgopetbackup",
            };

            var failNextBackup = false;
            var backupCalls = 0;
            var restoreCalls = 0;
            var exitCalls = 0;
            var realPage = new PrivacyWebPage(
                new MemoryViewModel(memories, export: exporter, deletion: deleter),
                picker,
                exportAvailable: true,
                createBackup: (_, _) =>
                {
                    backupCalls++;
                    if (failNextBackup)
                        throw new BackupException(BackupFailureCode.SwapFailed, @"C:\secret\raw-internal-exception-detail");
                    return Task.CompletedTask;
                },
                prepareRestore: (_, _) =>
                {
                    restoreCalls++;
                    return Task.CompletedTask;
                },
                exitForRestore: () => exitCalls++);

            var gate = new ReadFailureGate { FailReads = true };
            var owner = new GatePrivacyPage(realPage, gate);
            var systemSource = new MutableSystemThemeSource(AppTheme.FgoLight);
            using var theme = CreateTheme(new MemoryThemeStore(new ThemeSettings(AppTheme.System)), systemSource);

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory(nameof(SettingsSection.Privacy), _ => throw new InvalidOperationException(),
                    "本地数据与备份", group: "app", order: 20),
            ]);
            var factory = new SettingsWebRootFactory(catalog, [owner], Path.Combine(root, "webview"), theme);
            using var host = factory.CreateView(nameof(SettingsSection.Privacy));
            var window = new Window { Content = host, Width = 1050, Height = 820, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());

                // 1. Initial read failure & safe recovery with retry
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page')?.dataset.state === 'error'"));
                Assert.Equal("此页面暂时不可用。", await Text(web, "document.querySelector('[data-error]').textContent"));
                Assert.False(await IsTrue(web, "document.querySelector('[data-retry]').disabled"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-export]').disabled && document.querySelector('[data-delete-all]').disabled"));
                await Capture(web, "privacy-01-read-error-light");

                gate.FailReads = false;
                await Click(web, "[data-retry]");
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page')?.dataset.state === 'ready' && document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));

                // 2. Ready state in Light theme + Kawaii Minimal pill geometry
                Assert.Equal("本地数据与备份", await Text(web, "document.querySelector('#page-title').textContent"));
                Assert.Equal("", await Text(web, "document.querySelector('#page-description').textContent"));
                Assert.Equal("删除所有用户数据", await Text(web, "document.querySelector('[data-delete-all]').textContent"));
                Assert.Equal("999px", await Text(web, "getComputedStyle(document.querySelector('[data-delete-all]')).borderRadius"));
                Assert.False(await IsTrue(web, "document.querySelector('.pp-maintenance').open"));
                Assert.Equal("light", await Text(web, "getComputedStyle(document.documentElement).colorScheme"));
                await Capture(web, "privacy-02-ready-light");

                // 3. Export & create private backup without leaking host picker paths
                await Click(web, "[data-export]");
                await Wait(() => Task.FromResult(exporter.Destinations.Count == 1));
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));
                Assert.Equal("已导出到所选文件。", await Text(web, "document.querySelector('[data-export-status]').textContent"));

                await Click(web, "[data-create-backup]");
                await Wait(() => Task.FromResult(backupCalls == 1));
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));
                Assert.Equal("私有备份已创建。", await Text(web, "document.querySelector('[data-backup-status]').textContent"));
                Assert.False(await IsTrue(web, @"document.body.innerText.includes('secret') || document.body.innerText.includes('C:\\')"));
                await Capture(web, "privacy-03-status-light");

                // 4. Backup failure redacts raw exception detail while reloading safe status code
                failNextBackup = true;
                await Click(web, "[data-create-backup]");
                await Wait(() => Task.FromResult(backupCalls == 2));
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page')?.dataset.state === 'error' && document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));
                Assert.Equal("操作未能完成，已重新读取当前状态；请重试。", await Text(web, "document.querySelector('[data-error]').textContent"));
                Assert.Equal("私有备份失败：SwapFailed", await Text(web, "document.querySelector('[data-backup-status]').textContent"));
                Assert.False(await IsTrue(web, "document.body.innerText.includes('raw-internal-exception-detail')"));
                await Capture(web, "privacy-04-backup-error-light");

                // 5. Restore inline confirmation & cancel -> confirm -> exitForRestore
                await Click(web, "[data-restore-backup]");
                Assert.Equal(0, restoreCalls);
                Assert.Equal(0, exitCalls);
                Assert.False(await IsTrue(web, "document.querySelector('[data-restore-confirm]').hidden"));
                await Capture(web, "privacy-05-restore-confirm-light");

                await Click(web, "[data-restore-cancel]");
                Assert.True(await IsTrue(web, "document.querySelector('[data-restore-confirm]').hidden"));
                Assert.Equal(0, restoreCalls);

                await Click(web, "[data-restore-backup]");
                await Click(web, "[data-restore-confirm-btn]");
                await Wait(() => Task.FromResult(restoreCalls == 1 && exitCalls == 1));
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page')?.dataset.state === 'ready' && document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));
                Assert.Equal("备份已校验，请重新打开应用以完成恢复。", await Text(web, "document.querySelector('[data-backup-status]').textContent"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-error]').hidden"));

                // 6. Switch to Dark mode, expand Danger Zone & confirm deletion
                systemSource.Change(AppTheme.FgoDark);
                await Wait(() => IsTrue(web, "getComputedStyle(document.documentElement).colorScheme === 'dark'"));
                await Click(web, ".pp-maintenance > summary");
                Assert.True(await IsTrue(web, "document.querySelector('.pp-maintenance').open"));
                await Click(web, "[data-delete-all]");
                Assert.Equal(0, deleter.DeleteAllCalls);
                Assert.False(await IsTrue(web, "document.querySelector('[data-delete-confirm]').hidden"));
                await Capture(web, "privacy-06-delete-confirm-dark");

                await Click(web, "[data-delete-confirm-btn]");
                await Wait(() => Task.FromResult(deleter.DeleteAllCalls == 1));
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page')?.dataset.state === 'ready' && document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));
                Assert.Equal("已删除全部用户数据（不含 Phase 2 专注/羁绊历史）。", await Text(web, "document.querySelector('[data-delete-status]').textContent"));

                // 7. Switch back to Light & verify narrow 360px & 280px viewports have zero overflow
                systemSource.Change(AppTheme.FgoLight);
                await Wait(() => IsTrue(web, "getComputedStyle(document.documentElement).colorScheme === 'light'"));
                await Click(web, "[data-delete-all]");
                Assert.False(await IsTrue(web, "document.querySelector('[data-delete-confirm]').hidden"));

                window.Width = 360;
                window.Height = 820;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth <= 360 && document.documentElement.clientWidth >= 300"));
                Assert.True(await IsTrue(web, "document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                Assert.True(await IsTrue(web, "document.querySelector('main').scrollWidth <= document.querySelector('main').clientWidth"));
                await Js(web, "document.querySelector('[data-delete-confirm-btn]').scrollIntoView({block:'center'})");
                await Capture(web, "privacy-07-narrow-360");

                window.Width = 280;
                await Wait(() => IsTrue(web, "document.documentElement.clientWidth <= 280"));
                Assert.True(await IsTrue(web, "document.documentElement.scrollWidth <= document.documentElement.clientWidth"));
                Assert.True(await IsTrue(web, "document.querySelector('main').scrollWidth <= document.querySelector('main').clientWidth"));
                await Js(web, "document.querySelector('[data-delete-confirm-btn]').scrollIntoView({block:'center'})");
                Assert.True(await IsTrue(web, "(() => { const r = document.querySelector('[data-delete-confirm-btn]').getBoundingClientRect(); return r.width > 0 && r.left >= 0 && r.right <= innerWidth; })()"));
                await Capture(web, "privacy-08-narrow-280");
            }
            finally
            {
                window.Close();
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Closed));
                try { Directory.Delete(root, recursive: true); } catch { /* Best-effort temp cleanup. */ }
            }
        });
    }

    [Fact]
    public async Task Privacy_disables_controls_when_services_are_unavailable()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-batch3-privacy-unavail-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var database = new RuntimeDatabase(Path.Combine(root, "runtime.db"), pooling: false);
            new RuntimeDatabaseMigrator(database).Migrate();
            var memories = new MemoryCandidateService(new SqliteMemoryRepository(database), TimeProvider.System);
            var owner = new PrivacyWebPage(
                new MemoryViewModel(memories, deletion: new RecordingDeleter()),
                new RecordingPicker(),
                exportAvailable: false,
                createBackup: null,
                prepareRestore: null);
            using var theme = CreateTheme(new MemoryThemeStore(new ThemeSettings(AppTheme.FgoLight)), new MutableSystemThemeSource(AppTheme.FgoLight));
            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory(nameof(SettingsSection.Privacy), _ => throw new InvalidOperationException(),
                    "本地数据与备份", group: "app", order: 20),
            ]);
            var factory = new SettingsWebRootFactory(catalog, [owner], Path.Combine(root, "webview"), theme);
            using var host = factory.CreateView(nameof(SettingsSection.Privacy));
            var window = new Window { Content = host, Width = 920, Height = 740, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(() => IsTrue(web, "document.querySelector('.pp-page')?.dataset.state === 'ready' && document.querySelector('.pp-page').getAttribute('aria-busy') === 'false'"));

                Assert.True(await IsTrue(web, "document.querySelector('[data-export]').disabled"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-create-backup]').disabled"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-restore-backup]').disabled"));
                await Click(web, ".pp-maintenance > summary");
                Assert.False(await IsTrue(web, "document.querySelector('[data-delete-all]').disabled"));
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

    private static async Task Click(WebView2 web, string selector)
    {
        Assert.True(await IsTrue(web, $$"""
            (() => {
                const el = document.querySelector({{JsonSerializer.Serialize(selector)}});
                if (!el) return false;
                el.scrollIntoView({ block: 'center' });
                const r = el.getBoundingClientRect();
                const ok = r.width > 0 && r.height > 0 && getComputedStyle(el).visibility !== 'hidden' && !el.matches(':disabled');
                if (ok) el.click();
                return ok;
            })()
            """));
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
        Assert.True(await condition(), "PrivacyFlowWebTests timed out waiting for UI condition.");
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

    private sealed class GatePrivacyPage(ISettingsWebPage inner, ReadFailureGate gate) : ISettingsWebPage
    {
        public string SettingsPageId => inner.SettingsPageId;
        public string ModulePath => inner.ModulePath;
        public IReadOnlyList<string> Commands => inner.Commands;
        public ISettingsWebPage CreateSession() => new GatePrivacyPage(inner.CreateSession(), gate);
        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (gate.FailReads && message.Type == "privacy.get")
                return ValueTask.FromResult(new WebSurfaceCommandResult(false, ErrorCode: "SETTINGS_UNAVAILABLE"));
            return inner.HandleCommandAsync(message, cancellationToken);
        }
    }

    private sealed class RecordingPicker : IPrivacyFilePicker
    {
        public string? ExportDestination { get; init; }
        public string? BackupDestination { get; init; }
        public string? BackupSource { get; init; }
        public ValueTask<string?> PickExportDestinationAsync(CancellationToken cancellationToken) => new(ExportDestination);
        public ValueTask<string?> PickBackupDestinationAsync(CancellationToken cancellationToken) => new(BackupDestination);
        public ValueTask<string?> PickBackupSourceAsync(CancellationToken cancellationToken) => new(BackupSource);
    }

    private sealed class RecordingExporter : IUserDataExporter
    {
        public List<string> Destinations { get; } = [];
        public Task ExportAsync(string destinationPath, CancellationToken cancellationToken)
        {
            Destinations.Add(destinationPath);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDeleter : IUserDataDeleter
    {
        public int DeleteAllCalls { get; private set; }
        public Task DeleteAllAsync(CancellationToken cancellationToken)
        {
            DeleteAllCalls++;
            return Task.CompletedTask;
        }
        public Task DeleteConversationAsync(string conversationId, string servantId, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
