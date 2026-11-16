using FgoPet.Extensibility;
using FgoPet.App.Providers;
using FgoPet.Core.Dialogue;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Secrets;
using FgoPet.Kernel.Conversation;
using FgoPet.Kernel.Lifecycle;
using Microsoft.Extensions.Logging;
using FgoPet.App.Settings;
using FgoPet.UiSdk;
using Microsoft.Extensions.DependencyInjection;
using FgoPet.Kernel.Agent;
using FgoPet.Platform.Secrets;
using System.IO;
using FgoPet.Infrastructure.Persistence;
using System.Security.Cryptography;
using System.Text;

namespace FgoPet.App.Dialogue;

public static class ModelConnectionRegistration
{
    public static IServiceCollection AddDialogueRuntime(this IServiceCollection services, string? diagnosticLogPath = null)
    {
        var consolidateExperiences = Environment.GetEnvironmentVariable("FGO_PET_EXPERIENCE_CONSOLIDATION") == "1";
        if (diagnosticLogPath is not null) services.AddSingleton(new NativeRunDiagnosticLog(diagnosticLogPath));
        return services
        .AddSingleton<ExpressionCandidateInbox>()
        .AddSingleton<IDerivedConversationData>(provider => provider.GetRequiredService<ExpressionCandidateInbox>())
        .AddSingleton<IFgoPetPlugin>(provider => new ExpressionLearnerPlugin(
            provider.GetRequiredService<ExpressionCandidateInbox>(), provider.GetRequiredService<IConversationReader>(),
            provider.GetRequiredService<IConversationSourceReader>(), diagnostic =>
                provider.GetRequiredService<ILogger<ExpressionLearnerPlugin>>().LogInformation(
                    "Expression inbox {Timestamp} {Correlation} {Stage} {Result}", diagnostic.AtUtc, diagnostic.Correlation,
                    diagnostic.Stage, diagnostic.Result)))
        .AddSingleton<SelectedImageStore>(provider => new(
            scope => provider.GetRequiredService<IConversationScopeAuthority>().IsActive(scope),
            provider.GetRequiredService<TimeProvider>(),
            () => provider.GetRequiredService<IDialogueSettingsStore>().Load().ModelConnection is { } connection
                ? ModelRouteKey.From(connection) : null))
        .AddSingleton<IndependentConversationScope>()
        .AddSingleton(provider => new IndependentConversationImages(provider.GetRequiredService<IndependentConversationScope>(),
            provider.GetRequiredService<TimeProvider>(),
            () => provider.GetRequiredService<IDialogueSettingsStore>().Load().ModelConnection is { } connection
                ? ModelRouteKey.From(connection) : null))
        .AddSingleton(provider => new BrowserImageStore(provider.GetRequiredService<SelectedImageStore>(),
            scope => provider.GetRequiredService<IConversationScopeAuthority>().IsActive(scope),
            () => provider.GetRequiredService<IDialogueSettingsStore>().Load().ModelConnection is { } connection
                ? ModelRouteKey.From(connection) : null, provider.GetRequiredService<TimeProvider>()))
        .AddSingleton<IBrowserImageSink>(provider => provider.GetRequiredService<BrowserImageStore>())
        .AddSingleton<IChatImageResolver>(provider => new ConversationImageResolver(
            provider.GetRequiredService<SelectedImageStore>(), provider.GetRequiredService<BrowserImageStore>(),
            provider.GetRequiredService<IndependentConversationImages>().Store))
        .AddSingleton<IFgoPetPlugin>(provider => new ImageToolsPlugin(
            provider.GetRequiredService<SelectedImageStore>(),
            () => provider.GetRequiredService<IDialogueSettingsStore>().Load().ModelConnection is { } connection
                ? ModelRouteKey.From(connection) : null,
            diagnostic => provider.GetRequiredService<ILogger<ImageToolsPlugin>>().LogInformation(
                "Image read {Timestamp} {Correlation} {Stage} {ErrorCode}", diagnostic.TimestampUtc,
                diagnostic.Correlation, diagnostic.Stage, diagnostic.ErrorCode),
            scope => provider.GetRequiredService<IndependentConversationScope>().IsActive(scope)
                ? provider.GetRequiredService<IndependentConversationImages>().Store : provider.GetRequiredService<SelectedImageStore>()))
        .AddSingleton<ProviderCatalog>()
        .AddSingleton<ChatProviderFactory>()
        .AddSingleton(provider => new ModelLibraryService(
            provider.GetRequiredService<IDialogueSettingsStore>(),
            provider.GetRequiredService<ICredentialStore>(),
            provider.GetRequiredService<ProviderCatalog>(),
            provider.GetRequiredService<TimeProvider>(),
            diagnostic => provider.GetRequiredService<ILogger<ModelLibraryService>>().LogInformation(
                "Model library {Timestamp} {Correlation} {Stage} {Result} {ErrorCode}",
                diagnostic.TimestampUtc, diagnostic.ProfileCorrelation, diagnostic.Stage,
                diagnostic.Result, diagnostic.ErrorCode ?? "none")))
        .AddSingleton<ApprovedKnowledgeQuery>()
        .AddSingleton<IRequestTokenMeter, RequestTokenMeter>()
        .AddSingleton(provider => new ManagedStickerLibrary(
            Path.Combine(Path.GetDirectoryName(provider.GetRequiredService<RuntimeDatabase>().DatabasePath)!, "StickerLibrary"),
            Environment.GetEnvironmentVariable("FGO_PET_STICKER_ROOT")
                ?? Path.Combine(Path.GetDirectoryName(provider.GetRequiredService<RuntimeDatabase>().DatabasePath)!, "expression")))
        .AddSingleton<IStickerCatalogSource>(provider => provider.GetRequiredService<ManagedStickerLibrary>())
        .AddSingleton<IModelContextResolver>(provider => new ModelContextResolver(
            connection => provider.GetRequiredService<ChatProviderFactory>().Create(connection),
            provider.GetRequiredService<TimeProvider>()))
        .AddSingleton(provider => CreateTrialPromptComposer(provider,
            Environment.GetEnvironmentVariable("FGO_PET_EXPRESSION_TRIAL")))
        .AddSingleton(provider => new DialogueContextLifetime(provider.GetRequiredService<IProcessLifetime>().StoppingToken))
        .AddSingleton<IDialogueContextLifetime>(provider => provider.GetRequiredService<DialogueContextLifetime>())
        .AddSingleton<SqliteConversationRepository>()
        .AddSingleton<IConversationReader>(provider => provider.GetRequiredService<SqliteConversationRepository>())
        .AddSingleton<IConversationSourceReader>(provider => new ConversationSourceReader(provider.GetRequiredService<SqliteConversationRepository>()))
        .AddSingleton<IAgentQueryResolver, ProtectedConversationQueryResolver>()
        .AddSingleton<SqliteAgentRunStore>()
        .AddSingleton<IAgentRunStore>(provider => provider.GetRequiredService<SqliteAgentRunStore>())
        .AddSingleton<IAgentFinalDeliveryStore, SqliteAgentFinalDeliveryStore>()
        .AddSingleton<NativeAgentAvailability>()
        .AddSingleton<ToolRegistry>()
        .AddSingleton<SkillRegistry>()
        .AddSingleton<AgentContextAssembler>()
        .AddSingleton(provider => new UserInputBroker(provider.GetRequiredService<TimeProvider>()))
        .AddSingleton(provider => new ApprovalBroker(provider.GetRequiredService<TimeProvider>(), TimeSpan.FromMinutes(5)))
        .AddSingleton<NativeSceneToolPolicy>()
        .AddSingleton(provider => new NativeConversationRuntime(provider.GetRequiredService<IAgentRunStore>(),
            provider.GetRequiredService<ToolRegistry>(), new(provider.GetRequiredService<SkillRegistry>(),
                provider.GetRequiredService<AgentContextAssembler>(), provider.GetRequiredService<UserInputBroker>(),
                provider.GetRequiredService<ApprovalBroker>(), ContextDiagnostics:
                    provider.GetService<NativeRunDiagnosticLog>() is { } diagnostics ? diagnostics.RecordContext : null), provider.GetRequiredService<TimeProvider>(),
            policy: provider.GetRequiredService<NativeSceneToolPolicy>(),
            admissionAvailable: () => provider.GetRequiredService<NativeAgentAvailability>().IsReady,
            diagnostics: (snapshot, stage, persisted) => provider.GetService<NativeRunDiagnosticLog>()?.Record(snapshot, stage, persisted),
            releaseAttachments: runId => provider.GetRequiredService<BrowserImageStore>().Release(runId)))
        .AddSingleton<IFgoPetPlugin>(provider => new NativeAgentLifecyclePlugin(
            () => provider.GetRequiredService<SqliteAgentRunStore>(), () => provider.GetRequiredService<IAgentFinalDeliveryStore>(),
            () => provider.GetRequiredService<NativeConversationRuntime>(), () => provider.GetRequiredService<ConversationCapabilityRouter>(),
            provider.GetRequiredService<IConversationReader>(), provider.GetRequiredService<IDialogueSettingsStore>(),
            provider.GetRequiredService<NativeAgentAvailability>(), provider.GetRequiredService<ILogger<NativeAgentLifecyclePlugin>>(),
            provider.GetRequiredService<ICompactedHistoryRepository>(),
            scope => provider.GetRequiredService<IConversationScopeAuthority>().IsActive(scope)))
        .AddSingleton<ICompactedHistoryRepository, SqliteCompactedHistoryRepository>()
        .AddSingleton<IConversationRecallRepository, SqliteConversationRecallRepository>()
        .AddSingleton<IExperienceSourceReader, SqliteExperienceSourceReader>()
        .AddSingleton<IExperienceTimeline, SqliteExperienceTimeline>()
        .AddSingleton<SqliteExperienceEventStore>()
        .AddSingleton<IDerivedConversationData>(provider => provider.GetRequiredService<SqliteExperienceEventStore>())
        .AddSingleton<IConversationScopeAuthority>(provider => new ConversationScopeAuthority(
            () => provider.GetRequiredService<ConversationViewModel>(), provider.GetRequiredService<FgoPet.App.Runtime.AppRuntime>(),
            provider.GetRequiredService<SqliteConversationRepository>(), provider.GetRequiredService<IndependentConversationScope>()))
        .AddSingleton<IFgoPetPlugin>(provider => new ExperienceToolsPlugin(
            provider.GetRequiredService<IConversationRecallRepository>(),
            provider.GetRequiredService<IExperienceSourceReader>(),
            scope =>
            {
                if (provider.GetService<FgoPet.App.Runtime.AppRuntime>()?.ActiveRole?.ServantId != scope.RoleId) return false;
                var repository = provider.GetRequiredService<SqliteConversationRepository>();
                var conversation = repository.GetConversation(scope.ConversationId, scope.RoleId);
                return conversation is { IsArchived: false } && conversation.ProjectId == scope.ProjectId
                    && repository.ReadState($"LastActiveConversationId:{scope.RoleId}") == scope.ConversationId;
            }, provider.GetRequiredService<TimeProvider>(),
            notification => provider.GetRequiredService<ILogger<ExperienceToolsPlugin>>().LogInformation(
                "Experience read {Timestamp} {Correlation} {Stage} {ErrorCode}", notification.TimestampUtc,
                notification.Correlation, notification.Stage, notification.ErrorCode),
            consolidateExperiences ? provider.GetRequiredService<SqliteExperienceEventStore>() : null))
        .AddSingleton<IConversationRecall, ConversationRecallService>()
        .AddSingleton<IConversationContextStore, SqliteConversationContextStore>()
        .AddSingleton<IConversationSummarizer, ProviderConversationSummarizer>()
        .AddSingleton<IConversationHistoryQuery>(provider => provider.GetRequiredService<SqliteConversationRepository>())
        .AddSingleton<ConversationSummaryService>()
        .AddSingleton<IChatProviderResolver, ConfiguredChatProviderResolver>()
        .AddSingleton(provider => new ConversationOrchestrator(
            provider.GetRequiredService<IChatProviderResolver>(),
            provider.GetRequiredService<IConversationContentResolver>(),
            provider.GetRequiredService<SqliteConversationRepository>(),
            provider.GetRequiredService<PromptComposer>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IDialogueSettingsStore>(),
            provider.GetRequiredService<ConversationSummaryService>(),
            provider.GetRequiredService<ConversationCapabilityRouter>(),
            provider.GetRequiredService<ILogger<ConversationOrchestrator>>(),
            provider.GetRequiredService<IModelContextResolver>(),
            provider.GetRequiredService<IRequestTokenMeter>(),
            provider.GetRequiredService<DialogueContextLifetime>(),
            provider.GetRequiredService<IConversationRecall>(),
            provider.GetRequiredService<IConversationContextStore>(),
            provider.GetRequiredService<NativeConversationRuntime>(), provider.GetRequiredService<IAgentRunStore>(),
            provider.GetRequiredService<IAgentFinalDeliveryStore>(),
            scope => provider.GetService<FgoPet.App.Runtime.AppRuntime>()?.ActiveRole?.ServantId == scope.RoleId,
            conversationEnded: consolidateExperiences ? (scope, token) => ConsolidateExperience(provider, scope, token) : null))
        .AddSingleton(provider => new ConversationViewModel(
            provider.GetRequiredService<ConversationOrchestrator>(),
            provider.GetRequiredService<IDialogueSettingsStore>(),
            provider.GetRequiredService<ModelConnectionViewModel>(),
            provider.GetRequiredService<IConversationHistoryQuery>(), provider.GetRequiredService<TimeProvider>(),
            provider.GetService<IConversationMemoryReviewNotices>(), System.Windows.Application.Current?.Dispatcher));
    }

    private static void ConsolidateExperience(IServiceProvider provider, ToolScope scope, CancellationToken token)
    {
        var clock = provider.GetRequiredService<TimeProvider>();
        var logger = provider.GetRequiredService<ILogger<SqliteExperienceEventStore>>();
        var correlation = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope.ConversationId)))[..16];
        logger.LogInformation("Experience consolidation {Timestamp} {Correlation} {Stage} {Result}",
            clock.GetUtcNow(), correlation, "started", "pending");
        var result = provider.GetRequiredService<SqliteExperienceEventStore>().Consolidate(scope, clock.GetUtcNow(), token);
        logger.LogInformation("Experience consolidation {Timestamp} {Correlation} {Stage} {Result}",
            clock.GetUtcNow(), correlation, "completed", result);
    }

    // Session-only experimental opt-in. Ordinary launches and unknown values remain off;
    // the composer independently restricts Expression to the canonical Mash package.
    internal static PromptComposer CreateTrialPromptComposer(IServiceProvider provider, string? trial)
    {
        var mode = string.Equals(trial?.Trim(), "full", StringComparison.OrdinalIgnoreCase)
            ? ExpressionMode.Full : ExpressionMode.Off;
        provider.GetRequiredService<ILogger<PromptComposer>>().LogInformation(
            "Expression {Timestamp} {Stage} {Result}", DateTimeOffset.UtcNow, "session_configuration", mode);
        var stickerRoot = Environment.GetEnvironmentVariable("FGO_PET_STICKER_ROOT");
        if (stickerRoot is null && provider.GetService<RuntimeDatabase>() is { } database)
            stickerRoot = Path.Combine(Path.GetDirectoryName(database.DatabasePath)!, "expression");
        var stickersEnabled = stickerRoot is not null && Path.IsPathFullyQualified(stickerRoot)
            && !stickerRoot.StartsWith("\\\\", StringComparison.Ordinal) && Directory.Exists(stickerRoot);
        provider.GetRequiredService<ILogger<PromptComposer>>().LogInformation(
            "Sticker {Timestamp} {Stage} {Enabled}", DateTimeOffset.UtcNow, "session_configuration", stickersEnabled);
        var catalog = provider.GetService<IStickerCatalogSource>();
        stickersEnabled |= string.Equals(Environment.GetEnvironmentVariable("FGO_PET_STICKER_IMPORT"), "1", StringComparison.Ordinal)
            || catalog?.ReadAssets().Any(a => StickerPolicy.IsWebAssetId(a.Id)) == true;
        return new PromptComposer(provider.GetRequiredService<IRequestTokenMeter>(),
            provider.GetRequiredService<ApprovedKnowledgeQuery>(), mode, enableLocalStickers: stickersEnabled, stickerCatalog: catalog);
    }

    public static IServiceCollection AddModelConnectionSettings(this IServiceCollection services)
    {
        services.AddSingleton<ModelConnectionViewModel>();
        services.AddSingleton<ISettingsWebPage>(provider => new ModelConnectionWebPage(
            provider.GetRequiredService<ModelConnectionViewModel>()));
        services.AddSingleton<ISettingsPageViewFactory>(provider => new SettingsPageViewFactory(
            nameof(SettingsSection.ModelConnection), _ => throw new InvalidOperationException("SETTINGS_USE_WEB_ROOT"), "模型服务", "连接聊天服务，选择默认使用的模型。",
            "开始使用", ["模型", "连接", "聊天"], 30));
        return services;
    }
}
