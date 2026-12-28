using System.IO;
using System.Windows;
using System.Windows.Threading;
using FgoPet.App.Composition;
using FgoPet.App.Focus;
using FgoPet.App.Lifetime;
using FgoPet.App.Portraits;
using FgoPet.App.Portraits.Live2D;
using FgoPet.App.Privacy;
using FgoPet.App.Runtime;
using FgoPet.App.Services;
using FgoPet.App.Servants;
using FgoPet.App.Speech;
using FgoPet.App.Stage;
using FgoPet.App.Theming;
using FgoPet.App.Tray;
using FgoPet.Character.Presentation;
using FgoPet.Character.Settings;
using FgoPet.Core.Packs;
using FgoPet.Core.Portraits;
using FgoPet.Core.Todo;
using FgoPet.Extensibility;
using FgoPet.Infrastructure.Backup;
using FgoPet.Infrastructure.Focus;
using FgoPet.Infrastructure.Packs;
using FgoPet.Infrastructure.Persistence;
using FgoPet.Infrastructure.Settings;
using FgoPet.Kernel.Companion;
using FgoPet.Kernel.Lifecycle;
using FgoPet.Kernel.Presentation;
using FgoPet.Platform.Settings;
using FgoPet.Platform.WindowText;
using FgoPet.Platform.Windows.WindowText;
using FgoPet.Plugin.Content;
using FgoPet.Plugin.Focus.Desktop;
using FgoPet.Plugin.Todo;
using FgoPet.SettingsHost;
using FgoPet.Speech.Settings;
using FgoPet.StageRpc;
using FgoPet.UiFoundation.Theming;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace FgoPet.App.Bootstrap;

public static class ServiceRegistration
{
    public static IServiceCollection AddFgoPet(this IServiceCollection services, string[] args, Func<Task>? normalExit = null)
    {
        var paths = AppPaths.ForCurrentUser();
        services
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
        .AddSingleton<ISpeechSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton<IThemeSettingsStore>(provider => provider.GetRequiredService<ApplicationSettingsCoordinator>())
        .AddSingleton(provider => new ThemeService(
            provider.GetRequiredService<IThemeSettingsStore>(), Application.Current?.Resources ?? new ResourceDictionary()))
        .AddContentCapability(paths.PackagesRoot, paths.StorageRoot, FgoPetAppVersion.Current)
        .AddSingleton<IStartupPortraitResolver>(provider => provider.GetRequiredService<IArtPackageRepository>())
        .AddSingleton<IExpressionResolver, ExpressionResolver>()
        .AddStaticPortraitBackend()
        .AddSingleton(provider => new Live2DPortraitController(
            provider.GetRequiredService<PortraitController>(), provider.GetRequiredService<IArtPackageRepository>(),
            Path.Combine(AppContext.BaseDirectory, "Live2D"), Path.Combine(paths.StorageRoot, "Live2DSessions"),
            Path.Combine(paths.StorageRoot, "Live2DWebView2")))
        .Replace(ServiceDescriptor.Singleton<IPortraitBackend>(provider => provider.GetRequiredService<Live2DPortraitController>()))
        .AddSingleton<IFgoPetPlugin, Live2DPresentationPlugin>()
        .AddSingleton<IPortraitController>(provider => provider.GetRequiredService<IPortraitBackend>())
        .AddSingleton<AppRuntime>()
        .AddSingleton<RoleActivationService>()
        .AddSingleton<IRoleActivationService>(provider => provider.GetRequiredService<RoleActivationService>())
        .AddSingleton<CompanionPresentation>()
        .AddSingleton<CompanionSignalPipeline>()
        .AddSingleton<CompanionReactionPipeline>()
        .AddFocusCapability()
        .AddSingleton<IFocusRestorer>(provider => new FocusServiceRestorer(provider.GetRequiredService<IFocusSessionService>().Restore))
        .AddSingleton<ITodoRepository, SqliteTodoRepository>()
        .AddSingleton<TodoApplicationService>()
        .AddSingleton<TodoChangeFeed>()
        .AddSingleton<TodoWebAdapter>()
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
        .AddSingleton<IRuntimeDatabaseMigrator, SqliteRuntimeDatabaseMigrator>()
        .AddSingleton<IPhase2Availability, Phase2Availability>()
        .AddSingleton(provider => PluginCatalog.Create(provider.GetServices<IFgoPetPlugin>()))
        .AddSingleton<PluginRuntime>()
        .AddSingleton<IAppMaintenanceCoordinator, AppMaintenanceCoordinator>()
        .AddSingleton<IWindowTextDiagnostics, WindowTextDiagnostics>()
        .AddSingleton<IWindowTextReader, WindowsWindowTextReader>()
        .AddSingleton(provider => new Live2DSpeechBinding(provider.GetRequiredService<AppRuntime>(),
            provider.GetRequiredService<Live2DPortraitController>().SetSpeechLevel,
            provider.GetRequiredService<Live2DPortraitController>().MatchesRole))
        .AddSingleton<IStageDataExportSource>(_ => new StagePortableData(() => StageApplicationRuntime.ResolveStageRoot(paths)))
        .AddSingleton(_ => new StageR4PreferenceStore(StageApplicationRuntime.ResolveStageRoot(paths)))
        .AddSingleton<StageVoiceGate>()
        .AddSingleton(_ => new StageInteractionVoiceLibrary(paths.StorageRoot))
        .AddSingleton(provider => new StageInteractionVoice(provider.GetRequiredService<StageInteractionVoiceLibrary>(),
            provider.GetService<SpeechPlaybackCoordinator>(),
            provider.GetRequiredService<StageVoiceGate>(), provider.GetRequiredService<ILogger<StageInteractionVoice>>()))
        .AddSingleton(_ => new StageTodoReminders(StageApplicationRuntime.ResolveStageRoot(paths)))
        .AddSingleton<Func<FgoPet.Plugin.DesktopContext.DesktopActivity>>(_ => new FgoPet.Plugin.DesktopContext.DesktopSensor().Sample)
        .AddSingleton(provider => new StageProactiveRoutes(Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher,
            provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Func<FgoPet.Plugin.DesktopContext.DesktopActivity>>(),
            provider.GetRequiredService<IFocusSessionService>(), provider.GetRequiredService<ISpeechSettingsStore>(),
            provider.GetRequiredService<StageR4PreferenceStore>(), provider.GetRequiredService<StagePerformanceRoutes>(),
            provider.GetRequiredService<FocusDesktopPlugin>(), provider.GetRequiredService<AppRuntime>(),
            provider.GetRequiredService<StageRolePackData>(), PersonalDesktop.Enabled))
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
                provider.GetRequiredService<CompanionPresentation>(),
                provider.GetRequiredService<ISpeechSettingsStore>(), provider.GetRequiredService<ProcessLifetime>(),
                animation, cache, new StageAudioMouthPlayer(cache, audio),
                () => provider.GetRequiredService<StageR4PreferenceStore>().Current.VoiceEnabled,
                provider.GetRequiredService<StageVoiceGate>());
        })
        .AddSingleton(provider =>
        {
            var runtime = provider.GetRequiredService<AppRuntime>();
            var clock = provider.GetRequiredService<TimeProvider>();
            var dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            return new StageDeskKitRoutes(provider.GetRequiredService<TodoWebAdapter>(),
                provider.GetRequiredService<IFocusSessionService>(), provider.GetRequiredService<SqliteFocusRepository>(),
                () => runtime.ActiveRole?.ServantId ?? "mash_kyrielight", dispatcher, clock,
                provider.GetRequiredService<StageTodoReminders>().Read);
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
        .AddSingleton<UserDataDeletionService>()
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
                .LogInformation("{BackupEvent}", eventName)))
        .AddSingleton<TrayService>()
        .AddSingleton<BundledHermesRuntime>()
        .AddSingleton<Func<TrayService>>(provider => provider.GetRequiredService<TrayService>)
        .AddSingleton<StageR4Desktop>()
        .AddSingleton<IDesktopAppUi>(provider => provider.GetRequiredService<StageR4Desktop>())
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
