using System.IO;
using System.Net.Http;
using FgoPet.App.Dialogue;
using FgoPet.App.Providers;
using FgoPet.App.Settings;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Packs;
using FgoPet.Core.Settings;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Packs;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Secrets;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FgoPet.App.Tests.Dialogue;

public sealed class ConversationViewModelPresentationTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"fgo-dialogue-presentation-{Guid.NewGuid():N}.db");

    [Fact]
    public void Conversation_drafts_are_isolated_and_restored_within_the_process()
    {
        using var model = CreateViewModel();
        var repository = new SqliteConversationRepository(TestRuntimeDatabase.Create(_databasePath));
        var context = new ContentContextKey("800100", "test", "1", "default", "p1", "k1");
        repository.CreateConversation("draft-a", "800100", context, DateTimeOffset.UtcNow);
        repository.CreateConversation("draft-b", "800100", context, DateTimeOffset.UtcNow);
        model.SetActiveServant("800100");
        model.SetActiveConversation("draft-a");
        model.InputText = "Margin acceptance draft A";
        model.SetActiveConversation("draft-b");
        Assert.Empty(model.InputText);
        model.InputText = "Margin acceptance draft B";
        model.NewConversationCommand.Execute(null);
        Assert.Empty(model.InputText);
        model.SetActiveConversation("draft-a");
        Assert.Equal("Margin acceptance draft A", model.InputText);
        model.SetActiveConversation("draft-b");
        Assert.Equal("Margin acceptance draft B", model.InputText);
        model.SetActiveServant("another-role");
        Assert.Empty(model.InputText);
    }

    [Fact]
    public void History_starts_with_one_bounded_page()
    {
        var model = CreateViewModel();
        var repository = new SqliteConversationRepository(TestRuntimeDatabase.Create(_databasePath));
        var context = new ContentContextKey("800100", "test", "1", "default", "p1", "k1");
        for (var index = 0; index < 101; index++)
            repository.CreateConversation($"history-{index:D3}", "800100", context, DateTimeOffset.UtcNow);

        model.SetActiveServant("800100");

        Assert.Equal(50, model.History.Count);
        Assert.True(model.HasMoreHistory);
        model.LoadMoreHistoryCommand.Execute(null);
        Assert.Equal(100, model.History.Count);
        model.LoadMoreHistoryCommand.Execute(null);
        Assert.Equal(101, model.History.Count);
        Assert.Equal(101, model.History.Select(item => item.ConversationId).Distinct().Count());
        Assert.False(model.HasMoreHistory);
        model.SetActiveServant("empty-role");
        Assert.Empty(model.History);
        Assert.False(model.LoadMoreHistoryCommand.CanExecute(null));
    }

    [Fact]
    public void History_titles_do_not_require_hydrating_message_bindings()
    {
        var model = CreateViewModel();
        var database = TestRuntimeDatabase.Create(_databasePath);
        var repository = new SqliteConversationRepository(database);
        var context = new ContentContextKey("800100", "test", "1", "default", "p1", "k1");
        repository.CreateConversation("history", "800100", context, DateTimeOffset.UtcNow);
        repository.Append(new ChatMessage("message", "history", "800100", ChatMessageRole.User,
            "Readable title", ChatMessageStatus.Completed, DateTimeOffset.UtcNow, context, 1));
        using (var connection = database.Open())
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE chat_messages SET binding_id=NULL";
            command.ExecuteNonQuery();
        }

        model.SetActiveServant("800100");

        Assert.Equal("Readable title", Assert.Single(model.History).Title);
        model.SetActiveConversation("history");
        Assert.Contains("加载失败", model.ErrorText); // Full validation still applies when opening.
    }

    [Fact]
    public void History_restores_saved_project_and_switching_project_does_not_reassign_old_messages()
    {
        var model = CreateViewModel();
        var repository = new SqliteConversationRepository(TestRuntimeDatabase.Create(_databasePath));
        var context = new ContentContextKey("800100", "test", "1", "default", "p1", "k1");
        repository.CreateConversation("a", "800100", context, DateTimeOffset.UtcNow, "project-a", "已保存项目 A");
        repository.CreateConversation("b", "800100", context, DateTimeOffset.UtcNow, "project-b", "项目 B");
        repository.Append(new("a-m", "a", "800100", ChatMessageRole.User, "旧消息", ChatMessageStatus.Completed,
            DateTimeOffset.UtcNow, context, 1));
        model.SetActiveServant("800100");
        Assert.Empty(model.History);
        model.FilterHistoryByProject = false;
        Assert.Equal(2, model.History.Count);
        model.SetActiveConversation("a");
        Assert.Equal("project-a", model.SessionContext.ProjectId);
        Assert.Equal("已保存项目 A", model.SessionContext.ProjectLabel);
        Assert.Single(model.Turns);
        model.FilterHistoryByProject = true;
        Assert.Equal("a", Assert.Single(model.History).ConversationId);
        Assert.True(model.SessionContext.TrySetProject("project-b", "项目 B"));
        Assert.Empty(model.Turns);
        Assert.Empty(model.CurrentConversationId);
        Assert.Equal("b", Assert.Single(model.History).ConversationId);
        Assert.Equal("project-a", repository.GetConversation("a", "800100")!.ProjectId);
        Assert.Single(repository.LoadMessages("a", "800100"));
    }

    [Fact]
    public void Empty_state_is_visible_until_the_first_user_message_is_added()
    {
        var viewModel = CreateViewModel();

        Assert.True(viewModel.IsConversationEmpty);
        Assert.True(viewModel.IsEmptyStateVisible);

        viewModel.Turns.Add(new ConversationTurnViewModel(
            "message-1", ChatMessageRole.User, "你好"));

        Assert.False(viewModel.IsConversationEmpty);
        Assert.False(viewModel.IsEmptyStateVisible);
    }

    [Fact]
    public void Reasoning_presentation_is_assistant_only_and_has_a_dynamic_summary()
    {
        var user = new ConversationTurnViewModel("user", ChatMessageRole.User, "你好");
        var assistant = new ConversationTurnViewModel("assistant", ChatMessageRole.Assistant, string.Empty, true);

        Assert.False(user.IsAssistant);
        Assert.True(assistant.IsAssistant);

        assistant.SetReasoningSummary("正在等待模型响应");
        Assert.Equal("正在等待模型响应", assistant.ReasoningSummary);
    }

    [Fact]
    public void Reasoning_well_is_hidden_until_assistant_reasoning_content_exists()
    {
        var user = new ConversationTurnViewModel("user", ChatMessageRole.User, "你好");
        var assistant = new ConversationTurnViewModel("assistant", ChatMessageRole.Assistant, string.Empty, true);

        Assert.False(user.HasVisibleReasoning);
        Assert.False(assistant.HasVisibleReasoning);

        assistant.AppendReasoning("先分析需求");

        Assert.True(assistant.HasVisibleReasoning);
    }

    [Fact]
    public void Todo_view_entry_is_available_only_when_a_confirmed_id_is_attached_to_the_turn()
    {
        var assistant = new ConversationTurnViewModel("assistant", ChatMessageRole.Assistant, "已创建待办");
        var user = new ConversationTurnViewModel("user", ChatMessageRole.User, "请安排");

        Assert.False(assistant.CanOpenWorkspace);
        Assert.False(user.CanOpenWorkspace);

        assistant.CreatedItemId = "todo-1";
        Assert.False(assistant.CanOpenWorkspace);
        assistant.WorkspaceId = "todo.workspace";

        Assert.True(assistant.CanOpenWorkspace);
        Assert.Equal("todo-1", assistant.CreatedItemId);
    }

    [Fact]
    public void Configuration_required_state_is_derived_from_missing_model_metadata()
    {
        var settings = new SequenceSettingsStore(DialogueSettings.Defaults with { ModelConnection = null });
        var viewModel = CreateViewModel(settings);

        Assert.True(viewModel.IsConfigurationRequired);
        Assert.True(viewModel.IsConfigurationStateVisible);

        viewModel.Turns.Add(new ConversationTurnViewModel("m", ChatMessageRole.User, "你好"));
        Assert.False(viewModel.IsConfigurationStateVisible);
    }

    [Fact]
    public async Task Unconfigured_model_preserves_blocked_draft_but_new_conversation_starts_empty()
    {
        var settings = new SequenceSettingsStore(DialogueSettings.Defaults with { ModelConnection = null });
        var viewModel = CreateViewModel(settings);
        viewModel.SetActiveServant("800100");
        viewModel.InputText = "离线时写好的草稿";

        Assert.True(viewModel.IsConfigurationRequired);
        Assert.False(viewModel.CanSend);
        Assert.False(viewModel.SendCommand.CanExecute(null));
        await viewModel.SendCommand.ExecuteAsync(null);
        Assert.Equal("离线时写好的草稿", viewModel.InputText);
        Assert.Empty(viewModel.Turns);

        viewModel.NewConversationCommand.Execute(null);
        Assert.True(viewModel.IsConfigurationRequired);
        Assert.False(viewModel.CanSend);
        Assert.Empty(viewModel.InputText);
    }

    [Fact]
    public async Task Failed_send_preserves_draft_and_session_intent()
    {
        var viewModel = CreateViewModel();
        viewModel.SetActiveServant("800100");
        viewModel.SessionContext.TrySetIntent("todo");
        viewModel.InputText = "请保留这段草稿";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal("请保留这段草稿", viewModel.InputText);
        Assert.Equal("todo", viewModel.SessionContext.IntentId);
        Assert.Equal("整理成待办", viewModel.SessionContext.IntentLabel);
    }

    [Fact]
    public void Model_connection_recovery_is_offered_for_model_and_network_errors_only()
    {
        var viewModel = CreateViewModel();

        viewModel.ErrorText = "无法连接模型服务。";
        Assert.True(viewModel.CanOpenModelSettings);

        viewModel.ErrorText = "本地对话存储暂时不可用，请重试。";
        Assert.False(viewModel.CanOpenModelSettings);
    }
    [Fact]
    public void Open_settings_command_requests_the_model_connection_route_without_owning_a_window()
    {
        var settings = new SequenceSettingsStore(DialogueSettings.Defaults with { ModelConnection = null });
        var viewModel = CreateViewModel(settings);
        SettingsSection? requested = null;
        viewModel.SettingsRequested += section => requested = section;

        viewModel.OpenSettingsCommand.Execute(null);

        Assert.Equal(SettingsSection.ModelConnection, requested);
    }

    [Fact]
    public void Provider_and_model_badges_refresh_from_settings_on_servant_activation()
    {
        var settings = new SequenceSettingsStore(DialogueSettings.Defaults with { ModelConnection = null });
        var viewModel = CreateViewModel(settings);
        Assert.Equal("未配置供应商", viewModel.ProviderStatusText);

        settings.Current = DialogueSettings.Defaults with
        {
            ModelConnection = new ModelConnectionSettings("deepseek", "https://api.deepseek.test/v1", "deepseek-chat"),
        };
        viewModel.SetActiveServant("800100");

        Assert.Equal("deepseek", viewModel.ProviderStatusText);
        Assert.Equal("deepseek-chat", viewModel.ModelStatusText);
    }

    [Fact]
    public async Task Provider_and_model_badges_refresh_when_connection_is_saved()
    {
        var settings = new SequenceSettingsStore(DialogueSettings.Defaults with { ModelConnection = null });
        var credentials = new TestCredentials();
        var catalog = new ProviderCatalog();
        var connection = new ModelConnectionViewModel(
            settings,
            credentials,
            catalog,
            new ChatProviderFactory(catalog, credentials, new HttpClient()));
        var viewModel = CreateViewModel(settings, connection);

        Assert.Equal("未配置供应商", viewModel.ProviderStatusText);
        connection.SelectedProviderId = "deepseek";
        connection.BaseUrl = "https://api.deepseek.com/v1";
        connection.ModelId = "deepseek-chat";
        connection.SetApiKey("secret-value");

        await connection.SaveCommand.ExecuteAsync(null);

        Assert.Equal("deepseek", viewModel.ProviderStatusText);
        Assert.Equal("deepseek-chat", viewModel.ModelStatusText);
        Assert.False(viewModel.IsConfigurationRequired);
    }

    [Fact]
    public async Task Chat_model_selector_is_scoped_to_active_profile_and_applies_per_model_parameters()
    {
        var profileA = new ModelProfile(
            "prof_a",
            "custom-openai-compatible",
            "https://generativelanguage.googleapis.com/v1beta/openai",
            [
                new ModelEntry("gemini-2.5-flash", "Gemini 2.5 Flash", enabled: true, toolsSupported: true, contextWindowOverride: 32768, maxOutputTokens: 2048),
                new ModelEntry("gemini-2.5-pro", "Gemini 2.5 Pro", enabled: true, toolsSupported: false, contextWindowOverride: 131072, maxOutputTokens: 8192),
                new ModelEntry("gemini-disabled", "Disabled Model", enabled: false),
            ],
            displayName: "Profile A",
            presetId: "gemini",
            selectedModelId: "gemini-2.5-flash");
        var profileB = new ModelProfile(
            "prof_b",
            "custom-openai-compatible",
            "https://api.siliconflow.cn/v1",
            [
                new ModelEntry("Qwen/Qwen2.5-72B-Instruct", "Qwen 2.5 72B", enabled: true),
            ],
            displayName: "Profile B",
            presetId: "siliconflow",
            selectedModelId: "Qwen/Qwen2.5-72B-Instruct");
        var library = new ModelLibrary([profileA, profileB], new ActiveModelRef("prof_a", "gemini-2.5-flash"));
        var settings = new SequenceSettingsStore(DialogueSettings.FromLibrary(library, showReasoning: true));
        var credentials = new TestCredentials();
        await credentials.SaveAsync("fgo-pet/provider/prof_a", "key-a", CancellationToken.None);
        await credentials.SaveAsync("fgo-pet/provider/prof_b", "key-b", CancellationToken.None);
        var catalog = new ProviderCatalog();
        var connection = new ModelConnectionViewModel(
            settings,
            credentials,
            catalog,
            new ChatProviderFactory(catalog, credentials, new HttpClient()));
        var viewModel = CreateViewModel(settings, connection);

        var authority = Assert.IsAssignableFrom<IConfiguredModelAuthority>(viewModel.ModelAuthority);
        Assert.Equal(new[] { "gemini-2.5-flash", "gemini-2.5-pro" }, authority.AvailableModels.Select(m => m.Id).ToArray());
        Assert.False(authority.IsAvailable("gemini-disabled"));
        Assert.False(authority.IsAvailable("Qwen/Qwen2.5-72B-Instruct"));

        Assert.True(viewModel.SelectModelForFutureRequests("gemini-2.5-pro"));
        var updatedConnection = settings.Load().ModelConnection!;
        Assert.Equal("prof_a", updatedConnection.ProfileId);
        Assert.Equal("gemini-2.5-pro", updatedConnection.ModelId);
        Assert.False(updatedConnection.ToolsSupported);
        Assert.Equal(131072, updatedConnection.ContextWindowOverride);
        Assert.Equal(8192, updatedConnection.MaxOutputTokens);
        Assert.Equal("gemini-2.5-pro", settings.Load().ModelLibrary.Active?.ModelId);

        // Switching active profile in Settings immediately updates the chat authority to Profile B's models
        Assert.True(connection.SelectProfile("prof_b"));
        await connection.SaveCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "Qwen/Qwen2.5-72B-Instruct" }, authority.AvailableModels.Select(m => m.Id).ToArray());
    }

    private ConversationViewModel CreateViewModel(
        SequenceSettingsStore? settings = null,
        ModelConnectionViewModel? modelConnection = null)
    {
        settings ??= new SequenceSettingsStore(DialogueSettings.Defaults with
        {
            ModelConnection = new ModelConnectionSettings("test", "https://example.test/v1", "test-model"),
        });
        var database = TestRuntimeDatabase.Create(_databasePath);
        new RuntimeDatabaseMigrator(database).Migrate();
        var orchestrator = new ConversationOrchestrator(
            new DelegatingProviderResolver(),
            new DelegatingContentResolver(),
            new SqliteConversationRepository(database),
            new PromptComposer(),
            TimeProvider.System,
            settings);
        return new ConversationViewModel(orchestrator, settings, modelConnection);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var file = _databasePath + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private sealed class SequenceSettingsStore(DialogueSettings initial) : IDialogueSettingsStore
    {
        public DialogueSettings Current { get; set; } = initial;
        public DialogueSettings Load() => Current;
        public void Save(DialogueSettings settings) => Current = settings;
    }

    private sealed class DelegatingProviderResolver : IChatProviderResolver
    {
        public IChatProvider Resolve() =>
            throw new ProviderRequestException(ProviderFailureCategory.Configuration, "未配置。");
    }

    private sealed class TestCredentials : ICredentialStore, ICredentialReader
    {
        private readonly HashSet<string> _saved = new(StringComparer.Ordinal);

        public Task SaveAsync(string target, string secret, CancellationToken cancellationToken)
        {
            _saved.Add(target);
            return Task.CompletedTask;
        }

        public Task<bool> ExistsAsync(string target, CancellationToken cancellationToken) =>
            Task.FromResult(_saved.Contains(target));

        public Task DeleteAsync(string target, CancellationToken cancellationToken)
        {
            _saved.Remove(target);
            return Task.CompletedTask;
        }

        public Task<string?> ReadAsync(string target, CancellationToken cancellationToken) => Task.FromResult<string?>("secret-value");
    }

    private sealed class DelegatingContentResolver : IConversationContentResolver
    {
        public Task<ContentBinding> ResolveAsync(string servantId, CancellationToken cancellationToken) =>
            Task.FromResult(new ContentBinding(
                new ContentContextKey("800100", "official.mash", "1.0.0", "casual", "1", string.Empty),
                null,
                Array.Empty<KnowledgeEntry>(),
                Array.Empty<string>(),
                string.Empty,
                string.Empty));
    }
}
