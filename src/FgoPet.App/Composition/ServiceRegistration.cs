using FgoPet.Core.Panels;
using FgoPet.App.Composition;
using FgoPet.Infrastructure.Speech;
using FgoPet.Infrastructure.Dialogue;
using FgoPet.Infrastructure.Focus;
using FgoPet.App.Theming;
using FgoPet.App.Memory;
using FgoPet.App.Main;
using FgoPet.App.Focus;
using System.Net.Http;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FgoPet.App.Dialogue;
using FgoPet.App.Lifetime;
using FgoPet.App.Panels;
using FgoPet.App.Portraits;
using FgoPet.App.Portraits.Live2D;
using FgoPet.App.Runtime;
using FgoPet.App.Privacy;
using FgoPet.App.Servants;
using FgoPet.App.Settings;
using FgoPet.App.Stage;
using FgoPet.App.Tray;
using FgoPet.App.Services;
using FgoPet.App.Speech;
using FgoPet.App.ViewModels;
using FgoPet.App.Archives;
using FgoPet.App.Windowing;
using FgoPet.Core.Agents;
using FgoPet.Core.Archives;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.Core.Windowing;
using FgoPet.Character.Settings;
using FgoPet.Dialogue.Settings;
using FgoPet.Infrastructure.Backup;
using FgoPet.Infrastructure.Agents;
using FgoPet.Infrastructure.Memory;
using FgoPet.Infrastructure.Providers;
using FgoPet.Infrastructure.Packs;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Secrets;
using FgoPet.Infrastructure.Settings;
using FgoPet.Infrastructure.Windowing;
using FgoPet.Memory.Settings;
using FgoPet.Platform.Settings;
using FgoPet.SettingsHost;
using FgoPet.StageRpc;
using FgoPet.Speech.Settings;
using FgoPet.UiFoundation.Theming;
using FgoPet.Work.Execution.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using FgoPet.Core.Dialogue;
using FgoPet.Core.Memory;
using Microsoft.Extensions.Logging;
using FgoPet.Kernel.Lifecycle;
using FgoPet.Kernel.Conversation;
using FgoPet.Plugin.Todo.Desktop;
using FgoPet.Plugin.Focus.Desktop;
using FgoPet.Plugin.Memory.Desktop;
using FgoPet.Kernel.Companion;
using FgoPet.UiSdk;
using FgoPet.Extensibility;
using FgoPet.Plugin.Content;
using FgoPet.Character.Presentation;
using FgoPet.Understanding.Desktop;

namespace FgoPet.App.Bootstrap;

public static class ServiceRegistration
{
    // Temporary acceptance diagnostics; no listener is installed by the application. Remove before release.
    private static readonly System.Diagnostics.ActivitySource ShellTiming = new("FgoPet.TestTiming.SettingsFactory");
    public static IServiceCollection AddFgoPet(this IServiceCollection services, string[] args, Func<Task>? normalExit = null, bool includeTodo = true, bool includeFocus = true, bool includeMemory = true, bool includeSpeech = true, bool includeAgentBackend = true, bool useStageDesktop = false)
    {
        var paths = AppPaths.ForCurrentUser();
        if (includeSpeech) services.AddBuiltInSpeechProviders();
        services
        .AddAgentBackendServices(paths.StorageRoot, includeAgentBackend)
        .AddTodoCapability(includeTodo, paths.StorageRoot)
        .AddFocusCapability(includeFocus, provider => () => provider.GetRequiredService<AppRuntime>().ActiveRole?.ServantId)
        .AddMemoryCapability(includeMemory, provider => new ProviderMemoryCandidateExtractor(
            connection => provider.GetRequiredService<IChatProviderResolver>().Resolve(connection),
            provider.GetRequiredService<IModelContextResolver>(), provider.GetRequiredService<IRequestTokenMeter>(),
            provider.GetRequiredService<IMemoryRecall>(), provider.GetRequiredService<IConversationReader>()),
            provider => () => provider.GetRequiredService<IDialogueSettingsStore>().Load().ModelConnection)
        .AddUnderstandingCapability((provider, scope) =>
        {
            var role = provider.GetRequiredService<ServantLibraryViewModel>().Servants
                .FirstOrDefault(item => item.ServantId == scope.ServantId);
            var context = provider.GetRequiredService<ConversationViewModel>().SessionContext;
            return new UnderstandingPagePresentation(
                role?.DisplayName ?? "Current companion",
                scope.ProjectId is null ? "Across this companion's conversations" :
                    context.ProjectId == scope.ProjectId && !string.IsNullOrWhiteSpace(context.ProjectLabel) ? context.ProjectLabel : "Current project");
        })
        .AddTopicMaterialResearch()
        .AddReminderCapability()
        .AddSingleton(TimeProvider.System)
        .AddLogging(builder => builder.AddDebug())
        .AddSingleton<TextWriter>(Console.Out)
        .AddSingleton(paths)
        .AddSingleton<ProcessLifetime>()
        .AddSingleton<IProcessLifetime>(provider => provider.GetRequiredService<ProcessLifetime>())
        .AddSingleton<BackgroundOperationTracker>()
        .AddSingleton<IAppLifetime>(_ => new AppLifetimeService(Application.Current!, normalExit))
        .AddSingleton<ISettingsDocumentStore>(_ => new JsonSettingsDocumentStore(paths.StorageRoot))
        .AddSingleton<ApplicationSettingsCoordinator>()
        .AddSingleton<IApplicationSettingsDocument>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<ICharacterSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<IDialogueSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<IMemorySettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<IWorkExecutionSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<ISpeechSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<IThemeSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<ThemeService>(provider => new ThemeService(
            provider.GetRequiredService<IThemeSettingsStore>(),
            Application.Current?.Resources ?? new ResourceDictionary()))
        .AddSingleton<IWindowPlacementStore>(_ => new JsonWindowPlacementStore(paths.StorageRoot))
        .AddSingleton<IScreenLayoutService, WindowsScreenLayoutService>()
        .AddContentCapability(paths.PackagesRoot, paths.StorageRoot, FgoPetAppVersion.Current)
        .AddSingleton<FgoPet.Kernel.Companion.IStartupPortraitResolver>(provider =>
            provider.GetRequiredService<IArtPackageRepository>())
        .AddSingleton<IExpressionResolver, ExpressionResolver>()
        .AddStaticPortraitBackend()
        .AddSingleton(provider => new Live2DPortraitController(
            provider.GetRequiredService<PortraitController>(),
            provider.GetRequiredService<IArtPackageRepository>(),
            Path.Combine(AppContext.BaseDirectory, "Live2D"),
            Path.Combine(paths.StorageRoot, "Live2DSessions"),
            Path.Combine(paths.StorageRoot, "Live2DWebView2")))
        .Replace(ServiceDescriptor.Singleton<FgoPet.Kernel.Presentation.IPortraitBackend>(provider => provider.GetRequiredService<Live2DPortraitController>()))
        .AddSingleton<IFgoPetPlugin>(provider => new Live2DPresentationPlugin(
            provider.GetRequiredService<CompanionPresentation>(),
            () => provider.GetRequiredService<FgoPet.App.Dialogue.ConversationOrchestrator>(),
            provider.GetRequiredService<Live2DPortraitController>()))
        .AddSingleton<IPortraitSurface>(provider => provider.GetRequiredService<FgoPet.Kernel.Presentation.IPortraitBackend>() as IPortraitSurface
            ?? throw new InvalidOperationException("The selected portrait backend has no desktop surface."))
        .AddSingleton<IPortraitController>(provider => provider.GetRequiredService<FgoPet.Kernel.Presentation.IPortraitBackend>())
        .AddSingleton<PortraitActivation>(provider => provider.GetRequiredService<RoleActivationService>().ActivatePortraitAsync)
        // One shared database; each capability owns its repositories and runtime.
        .AddSingleton(provider => new RuntimeDatabase(provider.GetRequiredService<AppPaths>().RuntimeDatabasePath))
        .AddSingleton<RuntimeDatabaseSnapshotService>(provider => new RuntimeDatabaseSnapshotService(
            provider.GetRequiredService<RuntimeDatabase>(),
            eventName => provider.GetRequiredService<ILogger<RuntimeDatabaseSnapshotService>>()
                .LogInformation("{BackupEvent}", eventName)))
        .AddSingleton<BackupPackageReferencesCodec>()
        .AddSingleton<PrivateBackupReader>()
        .AddSingleton<PrivateBackupService>(provider => new PrivateBackupService(
            provider.GetRequiredService<RuntimeDatabase>(),
            provider.GetRequiredService<IApplicationSettingsDocument>(),
            provider.GetRequiredService<IPackIndexStore>(),
            provider.GetRequiredService<RuntimeDatabaseSnapshotService>(),
            provider.GetRequiredService<TimeProvider>(),
            FgoPetAppVersion.Current.ToString(),
            eventName => provider.GetRequiredService<ILogger<PrivateBackupService>>()
                .LogInformation("{BackupEvent}", eventName)))
        .AddSingleton<FgoPet.App.Bootstrap.IRuntimeDatabaseMigrator>(provider =>
            new SqliteRuntimeDatabaseMigrator(provider.GetRequiredService<RuntimeDatabase>(), provider.GetRequiredService<IMemoryWriteLifetime>()))
        .AddSingleton<IPhase2Availability, Phase2Availability>()
        .AddSingleton<SqliteWorkArchiveRepository>()
        .AddSingleton<IWorkArchiveRepository>(provider => provider.GetRequiredService<SqliteWorkArchiveRepository>())
        .AddSingleton(provider => PluginCatalog.Create(provider.GetServices<IFgoPetPlugin>()))
        .AddSingleton<PluginRuntime>()
        .AddSingleton<ConversationCapabilityRouter>()
        .AddSingleton<CompanionSignalPipeline>()
        .AddSingleton<CompanionPresentation>()
        .AddSingleton<CompanionReactionPipeline>()
        .AddSingleton<IWorkspaceCatalog, WorkspaceCatalog>()
        .AddSingleton<ITransientSurfaceCatalog, TransientSurfaceCatalog>()
        .AddSingleton<ArchiveDraftService>()
        .AddSingleton<ILongArchiveSummaryStore, MemoryLongArchiveSummaryStore>()
        .AddSingleton<LongArchiveService>()
        .AddSingleton<IFocusRestorer>(provider => new FocusServiceRestorer(provider.GetService<FocusSessionService>() is { } owner ? owner.Restore : null))
        .AddSingleton<AppRuntime>()
        .AddSingleton<RoleActivationService>()
        .AddSingleton<IRoleActivationService>(provider => provider.GetRequiredService<RoleActivationService>())
        .AddSingleton<ServantPreferenceService>()
        .AddSingleton<ServantLibraryViewModel>()
        .AddSingleton<IDialogueProjectCatalog>(provider =>
            new AgentDialogueProjectCatalog(provider.GetRequiredService<IAgentTargetCatalog>()))
        .AddSingleton<IAppMaintenanceCoordinator>(provider => new AppMaintenanceCoordinator(
            provider.GetRequiredService<IAgentRelayRuntime>()))
        // Phase 3 model connection: metadata in JSON, key in Credential Manager.
        .AddSingleton<HttpClient>()
        .AddSpeechServices(includeSpeech)
        .AddSingleton(provider => new Live2DSpeechBinding(
            provider.GetRequiredService<AppRuntime>(),
            provider.GetRequiredService<Live2DPortraitController>().SetSpeechLevel,
            provider.GetRequiredService<Live2DPortraitController>().MatchesRole))
        .Replace(ServiceDescriptor.Singleton<FgoPet.Core.Speech.ISpeechAudioPlayer>(provider =>
            new WpfSpeechAudioPlayer(provider.GetRequiredService<Live2DSpeechBinding>().CreateObserver)))
        .AddSingleton<WindowsCredentialStore>()
        .AddSingleton<ICredentialStore>(provider => provider.GetRequiredService<WindowsCredentialStore>())
        .AddSingleton<ICredentialReader>(provider => provider.GetRequiredService<WindowsCredentialStore>())
        .AddSingleton<FgoPet.Core.Secrets.ICredentialStore>(provider => provider.GetRequiredService<WindowsCredentialStore>())
        .AddSingleton<FgoPet.Core.Secrets.ICredentialReader>(provider => provider.GetRequiredService<WindowsCredentialStore>())
        .AddNativeCapabilities()
        .AddCompanionAwareness()
        .AddDialogueRuntime(Path.Combine(paths.StorageRoot, "native-run-diagnostics.jsonl"))
        .AddWebStickerCollection()
        .AddWebAccessSettings()
        .AddChatWebPresentation()
        .AddModelConnectionSettings()
        .AddSpeechSettings(Path.Combine(paths.StorageRoot, "voices"), includeSpeech)
        .AddSingleton<SettingsViewModel>()
        // Modules construct settings views against ISettingsNavigator so the dependency
        // direction stays host -> module. Resolve it to the same shell instance.
        .AddSingleton<ISettingsNavigator>(provider => provider.GetRequiredService<SettingsViewModel>())
        .AddSingleton<ISettingsPageNavigator>(provider => provider.GetRequiredService<SettingsViewModel>())
        .AddSingleton<UserProfileViewModel>()
        .AddSingleton(provider => new UserProfileWebFactory(
            provider.GetRequiredService<ICharacterSettingsStore>(),
            provider.GetRequiredService<UserProfileViewModel>(), paths.StorageRoot,
            provider.GetRequiredService<ThemeService>()))
        .AddSingleton<ISettingsWebPage>(provider => provider.GetRequiredService<UserProfileWebFactory>())
        .AddCharacterSettings()
        .AddSingleton<ISettingsPageViewFactory>(provider => new SettingsPageViewFactory(
            nameof(SettingsSection.UserProfile), _ => throw new InvalidOperationException("SETTINGS_USE_WEB_ROOT"),
            "用户资料", "管理全局用户资料。", "开始使用", ["用户", "资料"], 10))
        .AddSingleton<ISettingsPageViewFactory>(provider => new SettingsPageViewFactory(
            nameof(SettingsSection.Privacy), _ => throw new InvalidOperationException("SETTINGS_USE_WEB_ROOT"),
            "数据与隐私", "导出或清理本地用户数据。", "管理", ["数据", "隐私", "导出"], 210))
        .AddSingleton(provider => new SettingsPageCatalog(provider.GetServices<ISettingsPageViewFactory>(),
            provider.GetRequiredService<IProcessLifetime>().StoppingToken))
        .AddSingleton(provider => new SettingsWebRootFactory(
            provider.GetRequiredService<SettingsPageCatalog>(), provider.GetServices<ISettingsWebPage>(),
            paths.StorageRoot, provider.GetRequiredService<ThemeService>()))
        .AddSingleton<SettingsWindow>(provider =>
        {
            using (ShellTiming.StartActivity("settings.factory.initialize_memory_context"))
                provider.InitializeMemoryContext();
            SettingsViewModel viewModel;
            using (ShellTiming.StartActivity("settings.factory.resolve_view_model"))
                viewModel = provider.GetRequiredService<SettingsViewModel>();
            SettingsWebRootFactory webFactory;
            using (ShellTiming.StartActivity("settings.factory.resolve_web_root_factory"))
                webFactory = provider.GetRequiredService<SettingsWebRootFactory>();
            using (ShellTiming.StartActivity("settings.factory.construct_window"))
                return new SettingsWindow(viewModel, webFactory);
        })
        .AddSingleton<IStageDataExportSource>(_ => new StagePortableData(() => StageApplicationRuntime.ResolveStageRoot(paths)))
        .AddSingleton(_ => new StageR4PreferenceStore(StageApplicationRuntime.ResolveStageRoot(paths)))
        .AddSingleton<Func<FgoPet.Plugin.DesktopContext.DesktopActivity>>(_ => new FgoPet.Plugin.DesktopContext.DesktopSensor().Sample)
        .AddSingleton(provider => new StageProactiveRoutes(Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher,
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Func<FgoPet.Plugin.DesktopContext.DesktopActivity>>(),
            provider.GetRequiredService<IFocusSessionService>(), provider.GetRequiredService<ISpeechSettingsStore>(),
            provider.GetRequiredService<StageR4PreferenceStore>(), provider.GetRequiredService<StagePerformanceRoutes>(),
            provider.GetRequiredService<FocusDesktopPlugin>(), provider.GetRequiredService<AppRuntime>()))
        .AddSingleton(provider =>
        {
            var clock = provider.GetRequiredService<TimeProvider>();
            var animation = new FgoPet.Kernel.Presentation.StageAnimationCoordinator(clock);
            var cache = new StageAudioCache(StageApplicationRuntime.ResolveStageRoot(paths));
            var mouth = provider.GetRequiredService<Live2DSpeechBinding>();
            var audio = new WpfSpeechAudioPlayer(() =>
            {
                var display = mouth.CreateObserver();
                return level =>
                {
                    animation.SetMouthLevel(level);
                    display?.Invoke(animation.Snapshot.Priority == FgoPet.Kernel.Presentation.StageAnimationPriority.Physical
                        ? null : level);
                };
            });
            var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            return new StagePerformanceRoutes(provider.GetRequiredService<AppRuntime>(), dispatcher,
                provider.GetRequiredService<CompanionPresentation>(), provider.GetRequiredService<PortraitWindowCoordinator>(),
                provider.GetRequiredService<ISpeechSettingsStore>(), provider.GetRequiredService<ProcessLifetime>(),
                animation, cache, new StageAudioMouthPlayer(cache, audio),
                () => provider.GetRequiredService<StageR4PreferenceStore>().Current.VoiceEnabled);
        })
        .AddSingleton(provider =>
        {
            var runtime = provider.GetRequiredService<AppRuntime>();
            var clock = provider.GetRequiredService<TimeProvider>();
            var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            return new StageDeskKitRoutes(provider.GetRequiredService<TodoWebAdapter>(),
                provider.GetRequiredService<IFocusSessionService>(), provider.GetRequiredService<SqliteFocusRepository>(),
                () => runtime.ActiveRole?.ServantId ?? "mash_kyrielight", dispatcher, clock);
        })
        .AddSingleton(provider => StageApplicationRuntime.CreateBridge(StageApplicationRuntime.ResolveStageRoot(paths), paths,
                provider.GetRequiredService<AppRuntime>(), provider.GetRequiredService<StageDeskKitRoutes>(),
                provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<StagePerformanceRoutes>(),
                provider.GetRequiredService<StageProactiveRoutes>(), provider.GetRequiredService<StageR4PreferenceStore>(),
                provider.GetRequiredService<StageRolePackData>()))
        .AddSingleton<StageRolePackData>()
        .AddSingleton<ICompanionStageBridge>(provider => provider.GetRequiredService<CompanionStageBridge>())
        .AddSingleton<UserDataExportService>()
        .AddSingleton<IUserDataExporter>(provider => provider.GetRequiredService<UserDataExportService>())
        .AddSingleton(provider => new UserDataDeletionService(
            provider.GetRequiredService<RuntimeDatabase>(),
            provider.GetRequiredService<SqliteConversationRepository>(),
            provider.GetRequiredService<SqliteMemoryRepository>(),
            provider.GetService<ICredentialStore>(),
            provider.GetService<IDialogueSettingsStore>(),
            provider.GetService<ICharacterSettingsStore>(),
            provider.GetService<ProviderCatalog>()?.Providers.Select(item => item.ProviderId),
            provider.GetService<IDialogueContextLifetime>(),
            provider.GetServices<IDerivedConversationData>()))
        .AddSingleton<IUserDataDeleter>(provider => provider.GetRequiredService<UserDataDeletionService>())
        .AddSingleton<PendingBackupRestoreService>(provider => new PendingBackupRestoreService(
            paths.StorageRoot, provider.GetRequiredService<IApplicationSettingsDocument>(), provider.GetRequiredService<PrivateBackupReader>()))
        .AddSingleton<PrivateBackupRestoreService>(provider => new PrivateBackupRestoreService(
            provider.GetRequiredService<RuntimeDatabase>(),
            provider.GetRequiredService<IApplicationSettingsDocument>(),
            provider.GetRequiredService<IPackIndexStore>(),
            provider.GetRequiredService<PrivateBackupService>(),
            provider.GetRequiredService<PrivateBackupReader>(),
            provider.GetRequiredService<IAppMaintenanceCoordinator>(),
            paths.StorageRoot,
            provider.GetRequiredService<TimeProvider>(),
            packageRepository: provider.GetRequiredService<IArtPackageRepository>(),
            safeLog: eventName => provider.GetRequiredService<ILogger<PrivateBackupRestoreService>>()
                .LogInformation("{BackupEvent}", eventName),
            derivedData: provider.GetServices<IDerivedConversationData>()))
        .AddSingleton<IPrivacyFilePicker, WpfPrivacyFilePicker>()
        .AddSingleton<ISettingsWebPage>(provider => new PrivacyWebPage(
            provider.GetRequiredService<MemoryViewModel>(),
            provider.GetRequiredService<IPrivacyFilePicker>(),
            provider.GetService<IUserDataExporter>() is not null,
            provider.GetService<PrivateBackupService>() is { } backup ? backup.CreateAsync : null,
            provider.GetService<PendingBackupRestoreService>() is { } restore ? restore.PrepareAsync : null,
            provider.GetRequiredService<IAppLifetime>().RequestNormalExit))
        .AddSingleton<DialogueWindowViewModel>(provider => new DialogueWindowViewModel(
            provider.GetRequiredService<ConversationViewModel>(),
            provider.GetRequiredService<ServantLibraryViewModel>(),
            provider.GetRequiredService<SpeechPlaybackCoordinator>(),
            provider.GetRequiredService<IDialogueProjectCatalog>()))
        .AddSingleton<FgoPet.Platform.WindowText.IWindowTextDiagnostics, WindowTextDiagnostics>()
        .AddSingleton<FgoPet.Platform.WindowText.IWindowTextReader, FgoPet.Platform.Windows.WindowText.WindowsWindowTextReader>()
        .AddSingleton(provider => new ChatWebSurfaceFactory(
            provider.GetRequiredService<FgoPet.Dialogue.Contracts.IChatWebSessionFactory>(), paths.StorageRoot,
            provider.GetRequiredService<ThemeService>()))
        .AddSingleton(provider => new DialogueWindow(
            provider.GetRequiredService<DialogueWindowViewModel>(),
            provider.GetRequiredService<IAttachedPanelLauncher>(),
            provider.GetRequiredService<ISettingsNavigator>(),
            provider.GetRequiredService<IWorkspaceCatalog>(),
            provider.GetRequiredService<FgoPet.Kernel.Companion.CompanionPresentation>(),
            webFactory: provider.GetRequiredService<ChatWebSurfaceFactory>(),
            workspaceNavigation: provider.GetRequiredService<WorkspaceWindowCoordinator>().Open,
            localWorkspace: provider.GetRequiredService<FgoPet.Dialogue.Contracts.IChatWorkspaceSelection>(),
            selectedImage: provider.GetRequiredService<FgoPet.Dialogue.Contracts.IChatImageSelection>(),
            browserImages: provider.GetRequiredService<FgoPet.Extensibility.IBrowserVisualAccess>()))
        .AddSingleton<DialogueWindowPlacementCoordinator>()
        .AddSingleton(provider =>
        {
            var conversation = provider.GetRequiredService<ConversationViewModel>();
            return new AttachedPanelViewModel(
                provider.GetRequiredService<TimeProvider>(),
                provider.GetService<ICompactSurface>(),
                conversation,
                provider.GetRequiredService<AppRuntime>(),
                provider.GetRequiredService<DialogueWindowViewModel>(),
                provider.GetRequiredService<ISpeechSettingsStore>(),
                provider.GetRequiredService<CompanionPresentation>(),
                surfaceId => provider.GetRequiredService<TransientSurfaceCoordinator>().Toggle(surfaceId));
        })
        .AddSingleton<IAttachedPanelLauncher>(provider => provider.GetRequiredService<AttachedPanelViewModel>())
        .AddSingleton(provider => new PortraitWindow(
            provider.GetRequiredService<AttachedPanelViewModel>()))
        .AddSingleton<PortraitWindowCoordinator>()
        .AddSingleton(provider => new TransientSurfaceCoordinator(
            provider.GetRequiredService<ITransientSurfaceCatalog>(),
            provider.GetRequiredService<IScreenLayoutService>(),
            () => provider.GetRequiredService<PortraitWindow>(),
            () => provider.GetRequiredService<PortraitWindowCoordinator>()))
        .AddSingleton(provider => new WorkspaceWindowCoordinator(
            provider.GetRequiredService<IWorkspaceCatalog>(),
            () => provider.GetRequiredService<PortraitWindow>()))
        .AddSingleton<IWorkspaceLauncher>(provider => provider.GetRequiredService<WorkspaceWindowCoordinator>())
        .AddSingleton<TrayService>()
        .AddSingleton<Func<TrayService>>(provider => provider.GetRequiredService<TrayService>)
        .AddSingleton(provider => new DesktopAppUi(
            provider.GetRequiredService<TrayService>(),
            provider.GetRequiredService<ServantLibraryViewModel>(),
            provider.GetRequiredService<SettingsWindow>(),
            provider.GetRequiredService<SettingsViewModel>(),
            provider.GetRequiredService<PortraitWindow>(),
            provider.GetRequiredService<PortraitWindowCoordinator>(),
            provider.GetRequiredService<IAppLifetime>(),
            provider.GetRequiredService<AppPaths>(),
            provider.GetRequiredService<IPortraitSurface>(),
            provider.GetRequiredService<ConversationViewModel>(),
            provider.GetRequiredService<PortraitActivation>(),
            provider.GetRequiredService<ICharacterSettingsStore>(),
            provider.GetRequiredService<DialogueWindow>(),
            provider.GetRequiredService<DialogueWindowViewModel>(),
            provider.GetRequiredService<AttachedPanelViewModel>(),
            provider.GetRequiredService<DialogueWindowPlacementCoordinator>()))
        .AddSingleton<StageR4Desktop>()
        .AddSingleton<IDesktopAppUi>(provider => useStageDesktop
            ? provider.GetRequiredService<StageR4Desktop>()
            : provider.GetRequiredService<DesktopAppUi>())
        .AddSingleton<IAppShell, DesktopAppShell>()
        .AddSingleton<Func<IAppShell>>(provider => provider.GetRequiredService<IAppShell>)
        .AddSingleton<AppStartup>();
        return services;
    }

    private sealed class WindowTextDiagnostics(ILogger<WindowTextDiagnostics> logger)
        : FgoPet.Platform.WindowText.IWindowTextDiagnostics
    {
        public void Record(FgoPet.Platform.WindowText.WindowTextReadDiagnostic notification) => logger.LogInformation(
            "Selected window read {Timestamp} {Correlation} {Stage} {Status} {CharacterCount}",
            notification.TimestampUtc, notification.RequestHash, notification.Stage,
            notification.Status, notification.CharacterCount);
    }
}
