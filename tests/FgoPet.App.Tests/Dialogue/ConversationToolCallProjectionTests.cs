using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using FgoPet.App.Dialogue;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Packs;
using FgoPet.Dialogue.Contracts;
using FgoPet.Extensibility;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Packs;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Providers;
using FgoPet.Kernel.Agent;
using FgoPet.UiSdk;
using Xunit;

namespace FgoPet.App.Tests.Dialogue;

public sealed class ConversationToolCallProjectionTests
{
    [Fact]
    public void Sanitizer_collapses_rooted_paths_strips_url_secrets_and_redacts_commands_and_inputs()
    {
        var winRead = ConversationToolCallSanitizer.FromOrdinaryCall(
            "c1",
            "workspace.read",
            Json("""{"path":"C:\\Users\\alice\\top-secret\\Notes\\secrets.md"}"""),
            ConversationToolCallStatus.Completed,
            "18ms");
        Assert.Equal("secrets.md", winRead.Target);
        Assert.DoesNotContain("alice", winRead.Target, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("top-secret", winRead.Target, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("18ms", winRead.DurationText);

        var posixRead = ConversationToolCallSanitizer.FromOrdinaryCall(
            "c2",
            "workspace.read",
            Json("""{"filePath":"/home/alice/.ssh/id_rsa"}"""),
            ConversationToolCallStatus.Running);
        Assert.Equal("id_rsa", posixRead.Target);
        Assert.Null(posixRead.DurationText);

        var webCall = ConversationToolCallSanitizer.FromOrdinaryCall(
            "c3",
            "browser.read",
            Json("""{"url":"https://example.com/search/items?token=super-secret-value#frag"}"""),
            ConversationToolCallStatus.Completed,
            "1.2s");
        Assert.Equal("example.com/search/items", webCall.Target);
        Assert.DoesNotContain("super-secret-value", webCall.Target, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("frag", webCall.Target, StringComparison.OrdinalIgnoreCase);

        var shellGit = ConversationToolCallSanitizer.FromOrdinaryCall(
            "c4",
            "shell.exec",
            Json("""{"command":"git status --short | findstr SECRET_KEY"}"""),
            ConversationToolCallStatus.Completed,
            "42ms");
        Assert.Equal("git status", shellGit.Target);
        Assert.DoesNotContain("SECRET_KEY", shellGit.Target, StringComparison.Ordinal);

        var shellEnv = ConversationToolCallSanitizer.FromOrdinaryCall(
            "c5",
            "shell.exec",
            Json("""{"command":"$env:API_KEY='secret'; Write-Host hi"}"""),
            ConversationToolCallStatus.Completed,
            "15ms");
        Assert.Equal("PowerShell", shellEnv.Target);

        var browserFill = ConversationToolCallSanitizer.FromOrdinaryCall(
            "c6",
            "browser.fill",
            Json("""{"label":"账号输入框","value":"my-password-123"}"""),
            ConversationToolCallStatus.Completed,
            "20ms");
        Assert.Equal("账号输入框", browserFill.Target);
        Assert.DoesNotContain("my-password-123", browserFill.Target, StringComparison.Ordinal);
    }

    [Fact]
    public void Sanitizer_project_checkpoint_excludes_resolved_finalize_and_maps_safe_errors()
    {
        var checkpoint = new AgentRunCheckpoint
        {
            Snapshot = new AgentRunSnapshot
            {
                Identity = new AgentRunIdentity("run-1", "root-1", new ToolScope("conv-1", "800100", null), "model", 2),
                Status = AgentRunStatus.Running,
                StartedAt = DateTimeOffset.UnixEpoch,
                StepNumber = 2,
            },
            CompletedSteps = ImmutableArray.Create(
                new AgentCompletedStep(1, ImmutableArray.Create(
                    new AgentCallCheckpoint(
                        new ModelToolCall("c1", "workspace.read", """{"path":"C:\\Users\\bob\\plan.md"}"""),
                        AgentCallStatus.Completed),
                    new AgentCallCheckpoint(
                        new ModelToolCall("c2", "shell.exec", """{"command":"dir"}"""),
                        AgentCallStatus.Failed,
                        Result: new ToolResult(false, default, "TOOL_AUTHORIZATION_DENIED"))))),
            Calls = ImmutableArray.Create(
                new AgentCallCheckpoint(
                    new ModelToolCall("c3", "web.search", """{"query":"FGO 活动"}"""),
                    AgentCallStatus.Started),
                new AgentCallCheckpoint(
                    new ModelToolCall("c4", NativeFinalization.Name, "{}"),
                    AgentCallStatus.Completed)),
        };

        var projected = ConversationToolCallSanitizer.ProjectCheckpoint(
            checkpoint,
            id => id == "c1" ? "12ms" : null);

        Assert.Equal(3, projected.Count);
        Assert.DoesNotContain(projected, item => item.Name == NativeFinalization.Name);

        Assert.Equal("workspace.read", projected[0].Name);
        Assert.Equal(ConversationToolCallStatus.Completed, projected[0].Status);
        Assert.Equal("plan.md", projected[0].Target);
        Assert.Equal("12ms", projected[0].DurationText);

        Assert.Equal("shell.exec", projected[1].Name);
        Assert.Equal(ConversationToolCallStatus.Error, projected[1].Status);
        Assert.Equal("未获得操作授权", projected[1].ErrorMessage);
        Assert.Null(projected[1].DurationText);

        Assert.Equal("web.search", projected[2].Name);
        Assert.Equal(ConversationToolCallStatus.Running, projected[2].Status);
        Assert.Equal("FGO 活动", projected[2].Target);
    }

    [Fact]
    public void Persisted_failed_or_cancelled_turns_mark_is_stopped_only_when_partial_text_exists()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"fgo-stopped-test-{Guid.NewGuid():N}.db");
        var database = TestRuntimeDatabase.Create(dbPath);
        new RuntimeDatabaseMigrator(database).Migrate();
        var repository = new SqliteConversationRepository(database);
        var context = new ContentContextKey("800100", "test", "1.0.0", "default", "p1", "k1");

        repository.CreateConversation("conv-stopped", "800100", context, DateTimeOffset.UtcNow);
        repository.Append(new("u1", "conv-stopped", "800100", ChatMessageRole.User, "第一次", ChatMessageStatus.Completed, DateTimeOffset.UtcNow, context, 1));
        repository.Append(new("a1-empty", "conv-stopped", "800100", ChatMessageRole.Assistant, "", ChatMessageStatus.Failed, DateTimeOffset.UtcNow, context, 2));
        repository.Append(new("u2", "conv-stopped", "800100", ChatMessageRole.User, "第二次", ChatMessageStatus.Completed, DateTimeOffset.UtcNow, context, 3));
        repository.Append(new("a2-partial", "conv-stopped", "800100", ChatMessageRole.Assistant, "已生成前半段", ChatMessageStatus.Cancelled, DateTimeOffset.UtcNow, context, 4));
        repository.Append(new("u3", "conv-stopped", "800100", ChatMessageRole.User, "第三次", ChatMessageStatus.Completed, DateTimeOffset.UtcNow, context, 5));
        repository.Append(new("a3-ok", "conv-stopped", "800100", ChatMessageRole.Assistant, "完整回答", ChatMessageStatus.Completed, DateTimeOffset.UtcNow, context, 6));

        var settings = TestDialogueSettingsStore.WithModelConnection();
        var orchestrator = new ConversationOrchestrator(
            new ThrowingProviderResolver(),
            new EmptyContentResolver(),
            repository,
            new PromptComposer(),
            TimeProvider.System,
            settings);
        using var conversation = new ConversationViewModel(orchestrator, settings);
        conversation.SetActiveServant("800100");
        conversation.SetActiveConversation("conv-stopped");

        using var session = new ChatWebSession(conversation, new PresentationHost());
        var turns = session.ReadSnapshot().Conversation.Turns;

        Assert.Equal(6, turns.Count);
        Assert.False(turns[1].IsStopped); // empty failed placeholder must not show stopped marker
        Assert.True(turns[3].IsStopped);  // non-empty cancelled assistant reply must show stopped marker
        Assert.False(turns[5].IsStopped); // completed turn must not show stopped marker
    }

    [Fact]
    public void Session_snapshot_projects_active_tool_calls_turn_tool_calls_and_model_loading_state()
    {
        using var conversation = TestDialogueFakes.CreateConversation();
        conversation.SetActiveServant("800100");
        conversation.ActiveToolCalls =
        [
            new ConversationToolCallSummary("live-1", "web.search", ConversationToolCallStatus.Running, "Fate/Grand Order"),
        ];
        conversation.Turns.Add(new ConversationTurnViewModel("user-1", ChatMessageRole.User, "帮我查一下"));
        conversation.Turns.Add(new ConversationTurnViewModel("assistant-1", ChatMessageRole.Assistant, "查到了结果。")
        {
            ToolCalls =
            [
                new ConversationToolCallSummary("hist-1", "workspace.read", ConversationToolCallStatus.Completed, "notes.md", "24ms"),
                new ConversationToolCallSummary("hist-2", "shell.exec", ConversationToolCallStatus.Error, "git status", null, "执行失败"),
            ],
        });

        var host = new PresentationHost
        {
            Presentation = new ChatWebHostPresentation(
                "马修",
                null,
                [],
                [new ChatWebChoice("m1", "Model One", true)],
                IsModelsLoading: true,
                ModelsStatus: "正在刷新模型列表…"),
        };

        using var session = new ChatWebSession(conversation, host);
        var snapshot = session.ReadSnapshot();

        Assert.True(snapshot.Presentation.IsModelsLoading);
        Assert.Equal("正在刷新模型列表…", snapshot.Presentation.ModelsStatus);

        var activeCall = Assert.Single(snapshot.Conversation.ActiveToolCalls!);
        Assert.Equal("live-1", activeCall.Id);
        Assert.Equal("web.search", activeCall.Name);
        Assert.Equal("running", activeCall.Status);
        Assert.Equal("Fate/Grand Order", activeCall.Target);

        var assistantTurn = snapshot.Conversation.Turns[1];
        Assert.Equal(2, assistantTurn.ToolCalls!.Count);
        Assert.Equal("complete", assistantTurn.ToolCalls[0].Status);
        Assert.Equal("notes.md", assistantTurn.ToolCalls[0].Target);
        Assert.Equal("24ms", assistantTurn.ToolCalls[0].DurationText);
        Assert.Equal("error", assistantTurn.ToolCalls[1].Status);
        Assert.Equal("执行失败", assistantTurn.ToolCalls[1].ErrorMessage);
    }

    private static JsonElement Json(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }

    private sealed class PresentationHost : IChatWebHostActions
    {
        public event EventHandler? Changed { add { } remove { } }
        public ChatWebHostPresentation Presentation { get; set; } = new("马修", null, [], []);
        public ChatWebHostPresentation ReadPresentation() => Presentation;
        public ValueTask<WebSurfaceCommandResult> HandleAsync(ChatWebHostRequest request, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new WebSurfaceCommandResult(false, ErrorCode: "CHAT_NOT_AVAILABLE"));
    }

    private sealed class ThrowingProviderResolver : IChatProviderResolver
    {
        public IChatProvider Resolve() => throw new ProviderRequestException(ProviderFailureCategory.Configuration, "未配置。");
    }

    private sealed class EmptyContentResolver : IConversationContentResolver
    {
        public Task<ContentBinding> ResolveAsync(string servantId, CancellationToken cancellationToken) =>
            Task.FromResult(new ContentBinding(
                new ContentContextKey("800100", "test", "1.0.0", "default", "p1", "k1"),
                null, [], [], string.Empty, string.Empty));
    }
}
