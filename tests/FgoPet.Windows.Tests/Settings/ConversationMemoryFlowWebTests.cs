using System.IO;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Dialogue;
using FgoPet.App.Memory;
using FgoPet.App.Settings;
using FgoPet.App.Theming;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Memory;
using FgoPet.Core.Settings;
using FgoPet.Extensibility;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Memory.Settings;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using Microsoft.Data.Sqlite;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Settings;

/// <summary>End-to-end WebView2 UI flow, Recorded confirmation, replacement linking, dark mode, and narrow viewport tests for ConversationMemory.</summary>
public sealed class ConversationMemoryFlowWebTests
{
    [Fact]
    public async Task Conversation_memory_flow_covers_empty_recorded_confirm_settings_replacement_dark_and_narrow()
    {
        await StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-memory-flow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var dbPath = Path.Combine(root, "memory.db");
            var database = new RuntimeDatabase(dbPath);
            new RuntimeDatabaseMigrator(database).Migrate();

            var settingsStore = new InMemorySettingsStore(new MemorySettings(Enabled: true, AutoRecordEpisodic: false));
            var conversations = new SqliteConversationRepository(database);
            var sourceReader = new ConversationSourceReader(conversations);
            var repository = new SqliteMemoryRepository(database, settingsStore, sourceReader);
            var service = new MemoryCandidateService(repository, TimeProvider.System);
            using var model = new MemoryViewModel(service, settings: settingsStore);
            var page = new MemoryWebPage(model);

            var catalog = new SettingsPageCatalog([
                new SettingsPageViewFactory(nameof(SettingsSection.ConversationMemory), _ => throw new InvalidOperationException(),
                    "对话与记忆", group: "能力", order: 140)
            ]);
            var factory = new SettingsWebRootFactory(catalog, [page], Path.Combine(root, "webview"));
            using var host = factory.CreateView(nameof(SettingsSection.ConversationMemory));
            var window = new Window { Content = host, Width = 1050, Height = 760, ShowInTaskbar = false, Left = -10000, Top = -10000 };
            window.Show();
            try
            {
                await Wait(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.Single(host.Children.OfType<WebView2>());
                await Wait(() => IsTrue(web, "document.querySelector('.cm-page')?.dataset.state === 'ready'"));

                // 1. Initial empty active servant: no duplicate "请先选择角色。" copy, guidance card visible.
                Assert.True(await IsTrue(web, "!document.querySelector('[data-no-role]').hidden"));
                Assert.True(await IsTrue(web, "document.querySelector('[data-tabs-nav]').hidden && document.querySelector('[data-memory-pane=\"confirmed\"]').hidden && document.querySelector('[data-memory-pane=\"candidates\"]').hidden"));
                Assert.Equal("未选择角色", await Text(web, "document.querySelector('[data-memory-state-text]').textContent"));
                Assert.False(await IsTrue(web, "document.body.innerText.includes('请先选择角色。')"));
                await Capture(web, "memory-flow-01-no-role");

                // Seed Mash memories: 1 Confirmed semantic, 1 Recorded episodic (via real AutoRecord Stage), and 2 Pending candidates.
                SeedServantMemories(conversations, sourceReader, repository, settingsStore);
                model.SetActiveServant("mash");
                await model.RefreshAsync();
                StaRunner.Pump();
                await Js(web, "document.querySelector('[data-refresh]').click()");

                // 2. Populated Confirmed view in light mode.
                await Wait(() => IsTrue(web, "document.querySelector('[data-no-role]').hidden && document.querySelectorAll('[data-memories] .cm-list-button').length === 2"));
                Assert.Equal("记忆已开启", await Text(web, "document.querySelector('[data-memory-state-text]').textContent"));
                Assert.Equal("2", await Text(web, "document.querySelector('[data-pending-count]').textContent"));
                Assert.Equal("2", await Text(web, "document.querySelector('[data-saved-count]').textContent"));
                Assert.True(await IsTrue(web, "!document.querySelector('.memory-attention').hidden"));
                await Capture(web, "memory-flow-02-populated-light");

                // 3. Open the Recorded episodic memory -> edit stays disabled until confirmed.
                await Js(web, "Array.from(document.querySelectorAll('[data-memories] .cm-list-button')).find(b => b.textContent.includes('内存优化')).click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-editor]').hidden && !document.querySelector('[data-recorded-callout]').hidden && document.querySelector('[data-memory-edit]').disabled"));
                await Capture(web, "memory-flow-03-recorded-editor");

                await Js(web, "document.querySelector('[data-confirm-recorded]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-recorded-callout]').hidden && !document.querySelector('[data-memory-edit]').disabled && !Array.from(document.querySelectorAll('[data-memories] .cm-list-item')).some(i => i.textContent.includes('自动记录'))"));

                // 4. Open 记忆设置 and verify pill switch semantics.
                await Js(web, "document.querySelector('[data-memory-settings]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-settings-panel]').hidden"));
                await Js(web, "document.querySelector('label[for=\"cm-auto-record\"]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('#cm-auto-record').checked === true && document.querySelector('[data-memory-state-text]').textContent === '记忆已开启 · 自动记录'"));
                Assert.True(settingsStore.Current.AutoRecordEpisodic);
                await Capture(web, "memory-flow-04-settings-open");

                await Js(web, "document.querySelector('label[for=\"cm-enabled\"]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('#cm-enabled').checked === false && document.querySelector('[data-memory-state-text]').textContent === '记忆已停用'"));
                await Js(web, "document.querySelector('label[for=\"cm-enabled\"]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('#cm-enabled').checked === true && document.querySelector('[data-memory-state-text]').textContent === '记忆已开启 · 自动记录'"));
                await Js(web, "document.querySelector('[data-memory-settings]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-memory-settings-panel]').hidden"));

                // 5. Switch to Pending candidates, move to candidate 2, link replacement to confirmed memory, inspect card, then approve.
                await Js(web, "document.querySelector('.cm-attention-cta').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-pane=\"candidates\"]').hidden && document.querySelector('[data-candidate-progress]').textContent === '1 / 2'"));
                await Js(web, "document.querySelector('[data-candidate-next]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-candidate-progress]').textContent === '2 / 2'"));

                await Js(web, "document.querySelector('.cm-candidate-options summary').click(); document.querySelector('[data-pick-replacement]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-pane=\"confirmed\"]').hidden && document.querySelectorAll('[data-memories] .cm-list-button').length >= 2"));
                await Js(web, "Array.from(document.querySelectorAll('[data-memories] .cm-list-button')).find(b => b.textContent.includes('热红茶')).click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-editor]').hidden && !document.querySelector('[data-use-replacement]').hidden && !document.querySelector('[data-use-replacement]').disabled"));
                await Js(web, "document.querySelector('[data-use-replacement]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-pane=\"candidates\"]').hidden && document.querySelector('[data-candidate-details]').textContent.includes('热红茶')"));
                Assert.True(await IsTrue(web, "document.activeElement?.hasAttribute('data-approve-candidate')"));
                await Js(web, "document.querySelector('.cm-candidate-options').open = true; document.getElementById('settings-scroll').scrollTop = 0");
                await Capture(web, "memory-flow-05-candidate-replacement");

                await Js(web, "document.querySelector('[data-approve-candidate]').click()");
                await Wait(() => IsTrue(web, "document.querySelector('[data-pending-count]').textContent === '1' && document.querySelector('[data-saved-count]').textContent === '2' && document.querySelector('[data-memories]').textContent.includes('温拿铁')"));
                await Js(web, "document.querySelector('[data-memory-view=\"confirmed\"]').click()");
                await Wait(() => IsTrue(web, "!document.querySelector('[data-memory-pane=\"confirmed\"]').hidden"));

                // 6. Dark mode parity check.
                using var darkTheme = new ThemeService(new DarkThemeStore(), new ResourceDictionary());
                darkTheme.Initialize();
                host.SetThemeVersion(2, MarginVisualResources.CaptureWebPalette(darkTheme));
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'dark' && getComputedStyle(document.querySelector('[data-memory-pane=\"confirmed\"]')).backgroundColor !== 'rgb(255, 255, 255)'"));
                await Js(web, "document.getElementById('settings-scroll').scrollTop = 0");
                await Capture(web, "memory-flow-06-dark");

                // 7. Restore light mode and check narrow 360px & 280px responsive rules.
                host.SetThemeVersion(3, MarginVisualResources.WebPalette);
                await Wait(() => IsTrue(web, "document.documentElement.dataset.theme === 'light'"));
                window.Width = 360;
                await Wait(() => IsTrue(web, "innerWidth <= 360 && document.documentElement.scrollWidth <= innerWidth"));
                Assert.True(await IsTrue(web,
                    "(document.querySelector('.cm-head-controls').getBoundingClientRect().top - document.querySelector('.cm-lead').getBoundingClientRect().bottom) <= 32"));
                await Capture(web, "memory-flow-07-narrow-360");

                window.Width = 280;
                await Wait(() => IsTrue(web, "innerWidth <= 280 && document.documentElement.scrollWidth <= innerWidth"));
                Assert.True(await IsTrue(web,
                    "getComputedStyle(document.querySelector('.cm-attention-icon')).display === 'none' && document.querySelector('.cm-attention-cta').getBoundingClientRect().right <= innerWidth"));
                await Capture(web, "memory-flow-08-narrow-280");
            }
            finally
            {
                window.Close();
                SqliteConnection.ClearAllPools();
                try { Directory.Delete(root, recursive: true); } catch { /* ignore temp cleanup races */ }
            }
        });
    }

    private static void SeedServantMemories(
        SqliteConversationRepository conversations,
        IConversationSourceReader sourceReader,
        SqliteMemoryRepository repository,
        InMemorySettingsStore settingsStore)
    {
        var context = new ContentContextKey("mash", "test", "1.0.0", "casual", "p1", "k1");
        var now = DateTimeOffset.UtcNow;
        conversations.CreateConversation("conv-mash", "mash", context, now.AddHours(-2));
        conversations.Append(new ChatMessage("msg-recorded-1", "conv-mash", "mash", ChatMessageRole.User,
            "周末完成了桌面伴侣的内存优化。", ChatMessageStatus.Completed, now.AddHours(-1), context, 1));

        var previous = settingsStore.Current;
        settingsStore.Current = new MemorySettings(Enabled: true, AutoRecordEpisodic: true);
        try
        {
            var source = new MemoryExtractionSourceReader(sourceReader)
                .Read(new("conv-mash", "mash", null), "msg-recorded-1", MemoryEvidenceKind.UserStatement);
            var ticket = repository.Begin(source);
            var stage = repository.Stage(ticket, [
                new MemoryProposal("周末完成了桌面伴侣的内存优化。")
                {
                    Lifecycle = new(
                        MemoryContentType.Episodic,
                        MemoryOperation.Create,
                        [new MemoryEvidence("msg-recorded-1", "周末完成了桌面伴侣的内存优化")],
                        true)
                }
            ]);
            Assert.Equal(MemoryStageStatus.Recorded, stage.Status);
        }
        finally
        {
            settingsStore.Current = previous;
        }

        repository.AddCandidate(new("cand-seed-confirmed", "mash", "conv-mash", "平时喜欢喝热红茶，不喜欢太苦的咖啡。", now.AddMinutes(-30)));
        Assert.NotNull(repository.ReviewCandidate("cand-seed-confirmed", "mash", MemoryReviewAction.Approve, null, now.AddMinutes(-25)));

        repository.AddCandidate(new("cand-pending-1", "mash", "conv-mash", "喜欢在加班时喝手冲乌龙茶。", now.AddMinutes(-10)));
        repository.AddCandidate(new("cand-pending-2", "mash", "conv-mash", "现在改喝温拿铁，很少喝热红茶。", now.AddMinutes(-5)));
    }

    private static Task<string> Js(WebView2 web, string script) => web.CoreWebView2.ExecuteScriptAsync(script);
    private static async Task<bool> IsTrue(WebView2 web, string expr) => await Js(web, $"Boolean({expr})") == "true";
    private static async Task<string> Text(WebView2 web, string expr) => JsonSerializer.Deserialize<string>(await Js(web, expr)) ?? "";

    private static async Task Wait(Func<Task<bool>> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!await condition() && DateTime.UtcNow < until) await Task.Delay(25);
        Assert.True(await condition(), "Batch 3 ConversationMemory flow did not reach the expected state.");
    }

    private static async Task Capture(WebView2 web, string scene)
    {
        if (Environment.GetEnvironmentVariable("FGO_PET_BATCH3_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await Task.Delay(60);
        using var file = File.Create(Path.Combine(directory, scene + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class DarkThemeStore : IThemeSettingsStore
    {
        private ThemeSettings _settings = new(AppTheme.FgoDark);
        public ThemeSettings Load() => _settings;
        public void Save(ThemeSettings settings) => _settings = settings;
    }

    private sealed class InMemorySettingsStore(MemorySettings initial) : IMemorySettingsStore
    {
        public MemorySettings Current { get; set; } = initial;
        public MemorySettings Load() => Current;
        public void Save(MemorySettings value) => Current = value;
    }
}
