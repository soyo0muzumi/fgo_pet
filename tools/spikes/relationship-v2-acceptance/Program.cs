// Non-production acceptance runner. Only temporary synthetic data, no provider or worker.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using FgoPet.App.Memory;
using FgoPet.App.Settings;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Memory;
using FgoPet.Extensibility;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Persistence;
using FgoPet.UiSdk;
using FgoPet.Understanding;
using FgoPet.Understanding.Contracts;
using FgoPet.Understanding.Desktop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length is < 1 or > 2) return;
        var evidence = Path.GetFullPath(args[0]); Directory.CreateDirectory(evidence);
        var stateRoot = Path.Combine(evidence, "synthetic-state-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stateRoot);
        void Log(string stage, string result, string? code = null) => File.AppendAllText(Path.Combine(evidence, "visible-host.jsonl"),
            JsonSerializer.Serialize(new { time = DateTimeOffset.UtcNow, correlation = "synthetic-visible-v2", stage, result, errorCode = code }) + Environment.NewLine);
        Log("session", "starting");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        SettingsWindow? window = null; MemoryViewModel? memoryModel = null;
        app.Startup += async (_, _) =>
        {
            try
            {
                var database = new RuntimeDatabase(Path.Combine(stateRoot, "runtime.db"), pooling: false);
                new RuntimeDatabaseMigrator(database).Migrate();
                var conversations = new SqliteConversationRepository(database);
                conversations.CreateConversation("synthetic-conversation", "synthetic-role",
                    new ContentContextKey("synthetic-role", "test", "1.0.0", "casual", "p1", "k1"), DateTimeOffset.UtcNow);
                var repository = new SqliteMemoryRepository(database);
                var memories = new MemoryCandidateService(repository, TimeProvider.System);
                foreach (var (id, text) in new[] { ("saved", "比起热闹的场所，你更喜欢安静地读书。"), ("candidate", "晚上读书时，你喜欢先整理一小段笔记。") })
                    repository.AddCandidate(new MemoryCandidate(id, "synthetic-role", "synthetic-conversation", text, DateTimeOffset.UtcNow));
                await memories.ReviewAsync("synthetic-role", "saved", MemoryReviewAction.Approve, null, default);
                memoryModel = new MemoryViewModel(memories); memoryModel.SetActiveServant("synthetic-role"); await memoryModel.RefreshAsync();
                var scope = new ConversationScope("synthetic-role", "synthetic-project");
                var timeline = new Timeline(); var lifetime = new Lifetime(Log);
                var owner = new UnderstandingService(database, timeline, diagnostics: e => Log("owner." + e.Stage, "observed"));
                owner.Configure(scope, 0, new(UnderstandingMode.Proposals, true, true, false, true, false), 71);
                var source = new ConversationSourceSnapshot(new("synthetic-conversation", "synthetic-role", "synthetic-project"), "source",
                    new('A', 64), DateTimeOffset.UtcNow, ConversationSourceKind.Assistant, "合成来源", 72);
                var receipt = owner.Apply(owner.Begin(scope, "batch", [source]),
                    [new("saved-thought", UnderstandingDomain.Self, UnderstandingKind.CurrentStance, "assistant", "比起一次安排得很满，我更愿意留一点余地，和你慢慢推进。", "一起安排事情时", [source]),
                     new("pending-thought", UnderstandingDomain.Self, UnderstandingKind.CurrentInterest, "assistant", "我最近在意的是，把复杂的事拆成容易开始的一小步。", "面对复杂任务时", [source])]);
                if (receipt.Items.Any(item => item.Code is not null)) throw new InvalidOperationException("FIXTURE_REJECTED");
                var saved = owner.List(scope, true).Single(item => item.Id == "saved-thought");
                owner.Review(scope, "fixture-approve", saved.Id, saved.Revision, UnderstandingAction.Approve);
                var access = new DailyReviewBudgetAccess(new DailyReviewLedger(Path.Combine(stateRoot, "daily.db"), TimeProvider.System), new Settings(), owner);
                ISettingsWebPage[] pages = [new MemoryWebPage(memoryModel),
                    new UnderstandingWebPage(owner, () => scope, lifetime, timeline, _ => new("合成角色", "合成项目", "离线合成模型 · 无模型派发"), automation: access)];
                var catalog = new SettingsPageCatalog(pages.Select((page, i) => new SettingsPageViewFactory(page.SettingsPageId,
                    _ => throw new InvalidOperationException("WEB_ONLY"), page.SettingsPageId, order: i + 1)));
                var vm = new SettingsViewModel(); vm.Navigate("ConversationMemory");
                window = new SettingsWindow(vm, new SettingsWebRootFactory(catalog, pages, stateRoot))
                    { Title = args.Length == 2 ? args[1] : "Margin 关系与成长 — 隔离验收（合成数据，无模型）" };
                var widths = new[] { 1000d, 720d, 721d, 390d, 320d }; var zooms = new[] { 1d, 1.25d, 1.5d };
                var widthIndex = 0; var zoomIndex = 0; var captureIndex = 0;
                window.PreviewKeyDown += async (_, e) =>
                {
                    try
                    {
                        if (e.Key is not (Key.F6 or Key.F7 or Key.F8)) return;
                        e.Handled = true;
                        if (e.Key == Key.F6) { widthIndex = (widthIndex + 1) % widths.Length; window.Width = widths[widthIndex]; Log("window.width", "changed"); }
                        var web = ((WebView2SurfaceHost)window.Content).Children.OfType<WebView2>().SingleOrDefault();
                        if (web?.CoreWebView2 is null) return;
                        if (e.Key == Key.F7) { zoomIndex = (zoomIndex + 1) % zooms.Length; web.ZoomFactor = zooms[zoomIndex]; Log("window.zoom", "changed"); }
                        if (e.Key == Key.F8)
                        {
                            using var stream = File.Create(Path.Combine(evidence, $"visible-{++captureIndex:00}.png"));
                            await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
                            Log("capture", "saved");
                        }
                    }
                    catch { Log("input", "failed", "ACCEPTANCE_INPUT_UNAVAILABLE"); }
                };
                window.IsVisibleChanged += (_, _) => { if (!window.IsVisible) app.Dispatcher.BeginInvoke(() => app.Shutdown()); };
                app.Exit += (_, _) => { window.Dispose(); memoryModel.Dispose(); Log("session", "closed"); };
                window.Show(); Log("session", "window-opened");
            }
            catch { Log("session", "failed", "ACCEPTANCE_START_FAILED"); window?.Dispose(); memoryModel?.Dispose(); app.Shutdown(1); }
        };
        app.Run();
    }
    private sealed class Settings : FgoPet.Dialogue.Settings.IDialogueSettingsStore
    {
        public FgoPet.Dialogue.Settings.DialogueSettings Load() => new(new FgoPet.Core.Settings.ModelConnectionSettings("deepseek", "https://synthetic.example/v1", "synthetic-model"), true);
        public void Save(FgoPet.Dialogue.Settings.DialogueSettings settings) => throw new NotSupportedException();
    }
    private sealed class Lifetime(Action<string, string, string?> log) : IDialogueContextLifetime
    {
        public long Generation => 0;
        public Task InvalidateAsync(CancellationToken token) => Task.CompletedTask;
        public Task<IDisposable> SuspendAsync(CancellationToken token) { token.ThrowIfCancellationRequested(); log("owner.mutation", "suspending", null); return Task.FromResult<IDisposable>(new Lease()); }
        private sealed class Lease : IDisposable { public void Dispose() { } }
    }
    private sealed class Timeline : IExperienceTimeline
    {
        public ConversationSourceSnapshot Read(ToolScope scope, string messageId, ConversationSourceKind kind) => throw new NotSupportedException();
        public bool IsCurrent(ConversationSourceSnapshot source) => true;
        public long Boundary(ConversationScope scope) => 71;
        public ExperienceWindowPage ReadPage(ConversationScope scope, string conversationId, int startSequence = 1, ExperienceWindowCursor? cursor = null,
            int maxItems = 8, int maxScalars = 6000, CancellationToken token = default) => throw new NotSupportedException();
        public ExperienceWindowPage ReadAdjacent(ConversationScope scope, HistoryAnchor anchor, CancellationToken token = default) => throw new NotSupportedException();
    }
}
