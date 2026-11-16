using System.IO;
using System.Text.Json;
using System.Windows;
using FgoPet.App.Dialogue;
using FgoPet.App.Theming;
using FgoPet.Core.Settings;
using FgoPet.Dialogue.Contracts;
using FgoPet.UiFoundation.Theming;
using FgoPet.UiSdk;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Xunit;

namespace FgoPet.Windows.Tests.Dialogue;

/// <summary>Real WebView2 DOM verification and optional screenshot capture for Chat tool calls and model loading UI.</summary>
public sealed class ChatToolCallsWebTests
{
    private const string CaptureEnvVar = "FGO_PET_CHAT_CAPTURE_DIR";

    [Fact]
    public Task Real_chat_WebView_renders_live_tool_calls_single_error_and_collapsible_group_across_modes_and_themes() =>
        StaRunner.RunAsync(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "fgopet-chat-toolcalls-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var themeStore = new MemoryThemeStore(new ThemeSettings(AppTheme.FgoLight));
            using var theme = new ThemeService(themeStore, new ResourceDictionary());
            theme.Initialize();

            var session = new MutableSession();
            var hostActions = new MutableHostActions();
            var factory = new ChatWebSurfaceFactory(new MutableFactory(session), root, theme);
            using var host = factory.CreateView(hostActions);
            var window = new Window
            {
                Content = host,
                Width = 520,
                Height = 420,
                ShowInTaskbar = false,
                Left = -10000,
                Top = -10000,
            };

            try
            {
                window.Show();
                await MarginWebIntegrationTests.WaitUntil(() => Task.FromResult(host.State == WebSurfaceState.Ready));
                var web = Assert.IsType<WebView2>(host.Children[0]);
                var core = web.CoreWebView2;

                // 1. Compact active tool phase: assistant-current bubble must remain absent while live tool call renders above RunStatus.
                session.Publish(LiveToolSnapshot("composer", wide: false, modelsLoading: false, modelsStatus: ""));
                await MarginWebIntegrationTests.WaitUntil(async () =>
                    await core.ExecuteScriptAsync("!!document.querySelector('.tool-calls-single[data-status=\"running\"]')") == "true");
                Assert.Equal("0", await core.ExecuteScriptAsync("document.querySelectorAll('[data-message-id=\"assistant-current\"]').length"));
                Assert.Equal("true", await core.ExecuteScriptAsync(
                    "!!(document.querySelector('.tool-calls-single').compareDocumentPosition(document.querySelector('.run-status')) & Node.DOCUMENT_POSITION_FOLLOWING)"));
                await ChatExternalLinkTests.WaitForAnimations(core);
                await CaptureAsync(web, "chat-01-compact-active-tool-light");

                // 2. Model menu loading status inside compact composer view (enabled when idle).
                session.Publish(IdleComposerSnapshot("composer", wide: false, modelsLoading: true, modelsStatus: "正在刷新模型列表…"));
                await MarginWebIntegrationTests.WaitUntil(async () =>
                    await core.ExecuteScriptAsync("(() => { const b = document.querySelector('.model-chip'); return !!b && !b.disabled; })()") == "true");
                await ChatExternalLinkTests.Click(core, ".model-chip");
                await MarginWebIntegrationTests.WaitUntil(async () =>
                    await core.ExecuteScriptAsync("document.querySelector('.model-menu-status.is-loading')?.textContent?.includes('正在刷新模型列表…') === true") == "true");
                await ChatExternalLinkTests.WaitForAnimations(core);
                await CaptureAsync(web, "chat-02-model-loading-light");
                // Close menu before switching to conversation view.
                await core.ExecuteScriptAsync("document.querySelector('.model-chip').click()");

                // 3. Full conversation view with single error call + 3-call collapsed stack.
                window.Width = 760;
                window.Height = 800;
                session.Publish(ConversationHistorySnapshot("conversation", wide: false, version: 3));
                await MarginWebIntegrationTests.WaitUntil(async () =>
                    await core.ExecuteScriptAsync("document.querySelector('.chat-anchor')?.dataset.view === 'conversation' && !!document.querySelector('.tool-calls-group')") == "true");
                Assert.Equal("\"false\"", await core.ExecuteScriptAsync("document.querySelector('.tool-calls-group').dataset.expanded"));
                Assert.Equal("\"2\"", await core.ExecuteScriptAsync("document.querySelector('.tool-calls-group').dataset.stack"));
                Assert.Equal("\"3\"", await core.ExecuteScriptAsync("document.querySelector('.tool-calls-badge span').textContent"));
                Assert.Equal("true", await core.ExecuteScriptAsync("document.querySelector('.tool-call-error')?.textContent?.includes('未获得操作授权') === true"));
                await ChatExternalLinkTests.WaitForAnimations(core);
                await CaptureAsync(web, "chat-03-conversation-collapsed-light");

                // 4. Expand 3-call group by clicking trigger.
                await ChatExternalLinkTests.Click(core, ".tool-calls-trigger");
                await MarginWebIntegrationTests.WaitUntil(async () =>
                    await core.ExecuteScriptAsync("document.querySelector('.tool-calls-group')?.dataset.expanded === 'true'") == "true");
                Assert.Equal("3", await core.ExecuteScriptAsync("document.querySelectorAll('.tool-calls-group .tool-call-entry').length"));
                await ChatExternalLinkTests.WaitForAnimations(core);
                await CaptureAsync(web, "chat-04-conversation-expanded-light");

                // 5. Wide conversation + Dark theme (increment snapshot version so native driver applies wide=true).
                window.Width = 1040;
                window.Height = 800;
                theme.Select(AppTheme.FgoDark);
                session.Publish(ConversationHistorySnapshot("conversation", wide: true, version: 4));
                await MarginWebIntegrationTests.WaitUntil(async () =>
                    await core.ExecuteScriptAsync("document.querySelector('.app')?.dataset.theme === 'dark' && document.querySelector('.chat-anchor')?.dataset.wide === 'true'") == "true");
                await ChatExternalLinkTests.WaitForAnimations(core);
                await CaptureAsync(web, "chat-05-wide-dark");
            }
            finally
            {
                window.Close();
            }
        }, TimeSpan.FromSeconds(45));

    private static ChatWebSnapshot LiveToolSnapshot(string view, bool wide, bool modelsLoading, string modelsStatus) =>
        new(
            new ChatWebIdentity("s-tool", "800100", "c-live"),
            1,
            new ChatWebDraftSnapshot("", 1),
            new ChatWebHostPresentation(
                "玛修",
                null,
                [],
                [new ChatWebChoice("m1", "DeepSeek V3", true)],
                IsModelsLoading: modelsLoading,
                ModelsStatus: modelsStatus,
                Actions: new ChatWebHostAvailability(
                    CanOpenFocus: true,
                    CanOpenWorkspaceOverview: true,
                    CanCreateWorkspaceItem: true,
                    CanOpenPersonalizationSettings: true,
                    CanOpenSpeechSettings: true,
                    CanOpenModelSettings: true,
                    CanChooseWorkspace: true,
                    CanChooseImage: true),
                Window: new ChatWebWindowPresentation(view, wide)),
            new ChatWebConversationSnapshot(
                [
                    Turn("u1", "user", "帮我查看一下今天的项目变更"),
                ],
                IsStreaming: true,
                IsThinking: false,
                ThinkingTimerText: "00:02",
                RequestStatusText: "正在调用工具…",
                ErrorText: "",
                ConfigurationRequired: false,
                ProviderStatusText: "deepseek",
                ModelStatusText: "DeepSeek V3",
                CanOpenModelSettings: false,
                CanSend: false,
                CanStop: true,
                CanRetryCapability: false,
                ShowReasoning: true,
                CapabilityNotice: new ChatWebCapabilityNotice("", "none"),
                Project: new ChatWebProjectContext("", ""),
                ContextChips: [],
                RecalledSources: [])
            {
                HasPendingRun = true,
                ActiveToolCalls =
                [
                    new ChatWebToolCallSnapshot("c-live-1", "workspace.read", "running", "NOTES.md"),
                ],
            },
            new ChatWebHistorySnapshot([], "", false, false, true, null, null, false));

    private static ChatWebSnapshot IdleComposerSnapshot(string view, bool wide, bool modelsLoading, string modelsStatus) =>
        new(
            new ChatWebIdentity("s-idle", "800100", "c-idle"),
            2,
            new ChatWebDraftSnapshot("", 1),
            new ChatWebHostPresentation(
                "玛修",
                null,
                [],
                [new ChatWebChoice("m1", "DeepSeek V3", true)],
                IsModelsLoading: modelsLoading,
                ModelsStatus: modelsStatus,
                Actions: new ChatWebHostAvailability(
                    CanOpenFocus: true,
                    CanOpenWorkspaceOverview: true,
                    CanCreateWorkspaceItem: true,
                    CanOpenPersonalizationSettings: true,
                    CanOpenSpeechSettings: true,
                    CanOpenModelSettings: true,
                    CanChooseWorkspace: true,
                    CanChooseImage: true),
                Window: new ChatWebWindowPresentation(view, wide)),
            new ChatWebConversationSnapshot(
                [],
                IsStreaming: false,
                IsThinking: false,
                ThinkingTimerText: "",
                RequestStatusText: "",
                ErrorText: "",
                ConfigurationRequired: false,
                ProviderStatusText: "deepseek",
                ModelStatusText: "DeepSeek V3",
                CanOpenModelSettings: false,
                CanSend: false,
                CanStop: false,
                CanRetryCapability: false,
                ShowReasoning: true,
                CapabilityNotice: new ChatWebCapabilityNotice("", "none"),
                Project: new ChatWebProjectContext("", ""),
                ContextChips: [],
                RecalledSources: []),
            new ChatWebHistorySnapshot([], "", false, false, true, null, null, false));

    private static ChatWebSnapshot ConversationHistorySnapshot(string view, bool wide, long version = 3) =>
        new(
            new ChatWebIdentity("s-hist", "800100", "c-hist"),
            version,
            new ChatWebDraftSnapshot("", 1),
            new ChatWebHostPresentation(
                "玛修",
                null,
                [],
                [new ChatWebChoice("m1", "DeepSeek V3", true)],
                Actions: new ChatWebHostAvailability(
                    CanOpenFocus: true,
                    CanOpenWorkspaceOverview: true,
                    CanCreateWorkspaceItem: true,
                    CanOpenPersonalizationSettings: true,
                    CanOpenSpeechSettings: true,
                    CanOpenModelSettings: true,
                    CanChooseWorkspace: true,
                    CanChooseImage: true),
                Window: new ChatWebWindowPresentation(view, wide)),
            new ChatWebConversationSnapshot(
                [
                    Turn("u1", "user", "把今天报错的命令检查一下"),
                    Turn("a1", "assistant", "尝试写入时没有拿到授权，我先停在这里了。", isStopped: true,
                        toolCalls:
                        [
                            new ChatWebToolCallSnapshot("c-err-1", "workspace.edit", "error", "plan.md", null, "未获得操作授权"),
                        ]),
                    Turn("u2", "user", "那就只读检索一下相关文档和状态"),
                    Turn("a2", "assistant", "已经帮你检索完毕：\n- 文档摘要已确认\n- 工作区状态干净，没有未保存改动",
                        toolCalls:
                        [
                            new ChatWebToolCallSnapshot("c-1", "web.search", "complete", "FGO Pet 工具调用展示", "420ms"),
                            new ChatWebToolCallSnapshot("c-2", "workspace.read", "complete", "README.zh-CN.md", "16ms"),
                            new ChatWebToolCallSnapshot("c-3", "shell.exec", "complete", "git status", "85ms"),
                        ]),
                ],
                IsStreaming: false,
                IsThinking: false,
                ThinkingTimerText: "",
                RequestStatusText: "",
                ErrorText: "",
                ConfigurationRequired: false,
                ProviderStatusText: "deepseek",
                ModelStatusText: "DeepSeek V3",
                CanOpenModelSettings: false,
                CanSend: true,
                CanStop: false,
                CanRetryCapability: false,
                ShowReasoning: true,
                CapabilityNotice: new ChatWebCapabilityNotice("", "none"),
                Project: new ChatWebProjectContext("", ""),
                ContextChips: [],
                RecalledSources: []),
            new ChatWebHistorySnapshot([], "", false, false, true, null, null, false));

    private static ChatWebTurnSnapshot Turn(
        string id,
        string role,
        string text,
        bool isStreaming = false,
        bool isThinkingActive = false,
        bool isStopped = false,
        IReadOnlyList<ChatWebToolCallSnapshot>? toolCalls = null) =>
        new(
            id,
            role,
            text,
            isStreaming,
            "",
            "",
            "",
            isThinkingActive,
            false,
            !isStreaming && text.Length > 0,
            false,
            false,
            false,
            "",
            "",
            false)
        {
            IsStopped = isStopped,
            ToolCalls = toolCalls,
        };

    private static async Task CaptureAsync(WebView2 web, string name)
    {
        var dir = Environment.GetEnvironmentVariable(CaptureEnvVar);
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        await using var file = File.Create(Path.Combine(dir, name + ".png"));
        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    private sealed class MutableFactory(MutableSession session) : IChatWebSessionFactory
    {
        public IChatWebSession Create(IChatWebHostActions host) => session;
    }

    private sealed class MutableHostActions : IChatWebHostActions
    {
        public event EventHandler? Changed { add { } remove { } }
        public ChatWebHostPresentation ReadPresentation() => new("玛修", null, [], []);
        public ValueTask<WebSurfaceCommandResult> HandleAsync(ChatWebHostRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new WebSurfaceCommandResult(true));
    }

    private sealed class MutableSession : IChatWebSession
    {
        private ChatWebSnapshot _snapshot = LiveToolSnapshot("composer", wide: false, modelsLoading: false, modelsStatus: "");
        public event Action<ChatWebSnapshot>? Changed;
        public ChatWebSnapshot ReadSnapshot() => _snapshot;

        public void Publish(ChatWebSnapshot snapshot)
        {
            _snapshot = snapshot;
            Changed?.Invoke(snapshot);
        }

        public ValueTask<WebSurfaceCommandResult> HandleCommandAsync(WebSurfaceMessage message, CancellationToken cancellationToken)
        {
            if (message.Type == "chat.host" &&
                message.Payload.TryGetProperty("action", out var act) &&
                act.GetString() == "setPresentation" &&
                message.Payload.TryGetProperty("view", out var viewProp))
            {
                var nextView = viewProp.GetString() ?? "composer";
                var nextWide = message.Payload.TryGetProperty("wide", out var w) && w.ValueKind == JsonValueKind.True;
                _snapshot = _snapshot with
                {
                    Presentation = _snapshot.Presentation with { Window = new ChatWebWindowPresentation(nextView, nextWide) },
                };
            }
            return ValueTask.FromResult(new WebSurfaceCommandResult(true, new { snapshot = _snapshot }));
        }

        public void Dispose() { }
    }

    private sealed class MemoryThemeStore(ThemeSettings initial) : IThemeSettingsStore
    {
        public ThemeSettings Load() => initial;
        public void Save(ThemeSettings settings) => initial = settings;
    }
}
