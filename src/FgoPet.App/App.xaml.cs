using System.Windows;
using System.IO;
using FgoPet.App.Bootstrap;
using FgoPet.App.Lifetime;
using FgoPet.App.Privacy;
using FgoPet.App.Stage;
using FgoPet.Infrastructure.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using FgoPet.Extensibility;
using FgoPet.Kernel.Lifecycle;
using FgoPet.StageRpc;
using Application = System.Windows.Application;

namespace FgoPet.App;

public partial class App : Application
{
    private ServiceProvider? _provider;
    private SingleInstanceCoordinator? _singleInstance;
    private FileStream? _storageOwnership;
    private StageRpcHost? _stageRpc;
    private PersonalDesktop? _personal;
    private BundledHermesRuntime? _bundledHermes;
    private ShutdownCoordinator? _shutdown;
    private ProcessLifetime? _processLifetime;
    private BackgroundOperationTracker? _operations;
    private int _exitCode;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (PersonalDesktop.Enabled)
        {
            try
            {
                _ = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
                PersonalDesktop.Configure();
            }
            catch (Exception error) when (error is Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException
                or DllNotFoundException or BadImageFormatException)
            {
                MessageBox.Show("找不到可用的 WebView2。请确认程序解压完整，并安装 Microsoft Edge WebView2 运行时。",
                    "Mash Desktop", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(2);
                return;
            }
            catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
            {
                MessageBox.Show("无法打开个人版存档目录。", "Mash Desktop", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(2);
                return;
            }
        }

        var activation = e.Args.FirstOrDefault(path => path.EndsWith(".fgopetpack", StringComparison.OrdinalIgnoreCase))
            ?? "--activate";
        var instanceName = Environment.GetEnvironmentVariable("FGO_PET_PIPE_SUFFIX") ?? "main";
        if (!SingleInstanceCoordinator.TryCreatePrimary(instanceName, out _singleInstance, out var isPrimary) || !isPrimary)
        {
            SingleInstanceCoordinator.ForwardActivation(instanceName, activation, TimeSpan.FromSeconds(2));
            Shutdown(0);
            return;
        }

        try
        {
            // The pipe suffix may differ for development instances, but two
            // processes must never write or restore the same storage root.
            var storageRoot = AppPaths.ForCurrentUser().StorageRoot;
            Directory.CreateDirectory(storageRoot);
            _storageOwnership = new FileStream(Path.Combine(storageRoot, ".application-owner.lock"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            _provider = ServiceRegistration.AddFgoPet(new ServiceCollection(), e.Args, () => RequestExitAsync(0)).BuildServiceProvider();
            _processLifetime = _provider.GetRequiredService<ProcessLifetime>();
            _operations = _provider.GetRequiredService<BackgroundOperationTracker>();
            _shutdown = new ShutdownCoordinator(_processLifetime, _operations,
                [new ShutdownParticipant("STAGE_RPC", _ => StopBackendAsync()),
                 new ShutdownParticipant("ACTIVATION_PIPE", _ => _singleInstance?.StopAsync() ?? Task.CompletedTask)],
                ReleaseHostAsync, () => Shutdown(_exitCode), _provider.GetRequiredService<PluginRuntime>());
            var pendingRestore = _provider.GetRequiredService<PendingBackupRestoreService>();
            var restored = await pendingRestore.ApplyBeforeStartupAsync(
                () => _provider.GetRequiredService<PrivateBackupRestoreService>(), _processLifetime.StoppingToken);
            if (restored is not null)
            {
                var message = restored.Status switch
                {
                    BackupRestoreStatus.Restored => "私有备份已恢复。缺失的角色包需重新安装。",
                    BackupRestoreStatus.RolledBack => "恢复未完成，已回滚原数据。",
                    BackupRestoreStatus.RecoveryRequired => "恢复未能安全完成，已保留备份和回滚材料。应用已停止启动，请先恢复数据后再打开。",
                    _ => "备份未通过恢复校验，原数据保持不变。",
                };
                MessageBox.Show(message, "私有备份恢复", MessageBoxButton.OK,
                    restored.Status == BackupRestoreStatus.Restored ? MessageBoxImage.Information : MessageBoxImage.Warning);
                if (restored.Status == BackupRestoreStatus.RecoveryRequired) { await RequestExitAsync(3); return; }
            }
            _provider.GetRequiredService<IAppMaintenanceCoordinator>().CompleteStartup();
            _provider.GetRequiredService<Theming.ThemeService>().Initialize();
        }
        catch (Exception error)
        {
            await ShowStartupErrorAsync(error);
            return;
        }

        try
        {
            _provider.GetRequiredService<FgoPet.Kernel.Companion.CompanionReactionPipeline>();
            var startup = _provider.GetRequiredService<AppStartup>();
            var extensionActivation = await _shutdown!.StartExtensionsAsync();
            if (!extensionActivation.Succeeded) throw new InvalidOperationException(extensionActivation.ErrorCode);
            var singleInstance = _singleInstance ?? throw new InvalidOperationException("主实例协调器未初始化。");
            singleInstance.ListenForActivation(payload => _ = HandleActivationAsync(startup, payload), _processLifetime!.StoppingToken);
            await _operations!.RunAsync("APPLICATION_STARTUP", token => startup.StartAsync(e.Args, token));
            if (startup.Decide(e.Args) != StartupMode.SmokeTest && !_processLifetime.IsStopping)
                await _operations.RunAsync("STAGE_RPC_STARTUP", token => StartBackendAsync(e.Args, token));
        }
        catch (OperationCanceledException) when (_processLifetime?.IsStopping == true) { }
        catch (Exception error)
        {
            await ShowStartupErrorAsync(error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Normal exit drained asynchronously while the Dispatcher was alive. Emergency exit only fences/cancels.
        _processLifetime?.RequestStop();
        _provider?.Dispose();
        _storageOwnership?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private async Task StartStageRpcAsync(CancellationToken cancellationToken)
    {
        var services = _provider!;
        try
        {
            var paths = services.GetRequiredService<AppPaths>();
            var stageRoot = StageApplicationRuntime.ResolveStageRoot(paths);
            _stageRpc = await StageRpcHost.StartAsync(stageRoot, services.GetRequiredService<CompanionStageBridge>(),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            services.GetRequiredService<ILogger<App>>().LogWarning("Local Stage RPC startup failed ({Code}).",
                "STAGE_RPC_UNAVAILABLE");
        }
    }

    private async Task StartBackendAsync(string[] arguments, CancellationToken token)
    {
        var services = _provider!;
        var mode = arguments.Contains("--offline", StringComparer.Ordinal) ? "offline" :
            arguments.Contains("--external-dsh", StringComparer.Ordinal) ? "external-dsh" :
            services.GetRequiredService<StageR4PreferenceStore>().Current.BackendMode;
        if (mode == "offline") return;
        await StartStageRpcAsync(token);
        if (_stageRpc is null || mode == "external-dsh") return;
        var paths = services.GetRequiredService<AppPaths>();
        if (PersonalDesktop.Enabled)
        {
            _personal = new PersonalDesktop(services.GetRequiredService<ILogger<PersonalDesktop>>());
            _personal.Start(paths.StorageRoot);
            return;
        }
        _bundledHermes = services.GetRequiredService<BundledHermesRuntime>();
        await _bundledHermes.StartAsync(paths.StorageRoot, StageApplicationRuntime.ResolveStageRoot(paths), token);
    }

    private async Task StopBackendAsync()
    {
        if (Interlocked.Exchange(ref _personal, null) is { } personal)
            await personal.StopAsync();
        if (Interlocked.Exchange(ref _bundledHermes, null) is { } hermes)
            await hermes.StopAsync();
        await StopStageRpcAsync();
    }

    private async Task StopStageRpcAsync()
    {
        if (Interlocked.Exchange(ref _stageRpc, null) is { } host)
        {
            try { await host.DisposeAsync(); }
            finally { await _provider!.GetRequiredService<StagePerformanceRoutes>().DrainAsync(); }
        }
    }

    private async Task HandleActivationAsync(AppStartup startup, string payload)
    {
        try
        {
            await await Dispatcher.InvokeAsync(() => _operations!.RunAsync("APPLICATION_ACTIVATION",
                token => startup.StartAsync(payload == "--activate" ? [] : [payload], token)));
        }
        catch (OperationCanceledException) when (_processLifetime?.IsStopping == true) { }
        catch (Exception error)
        {
            await Dispatcher.InvokeAsync(() => ShowStartupErrorAsync(error)).Task.Unwrap();
        }
    }

    private Task RequestExitAsync(int exitCode)
    {
        if (exitCode != 0) _exitCode = exitCode;
        if (_shutdown is not null) return _shutdown.StopAsync();
        Shutdown(exitCode);
        return Task.CompletedTask;
    }

    private async ValueTask ReleaseHostAsync()
    {
        var provider = _provider;
        _provider = null;
        try { if (provider is not null) await provider.DisposeAsync(); }
        finally
        {
            _storageOwnership?.Dispose();
            _storageOwnership = null;
            _singleInstance?.Dispose();
            _singleInstance = null;
        }
    }

    private sealed class ShutdownParticipant(string code, Func<CancellationToken, Task> stop) : IShutdownParticipant
    {
        public string Code => code;
        public Task StopAsync(CancellationToken cancellationToken) => stop(cancellationToken);
    }

    private async Task ShowStartupErrorAsync(Exception error)
    {
        try
        {
            var stateRoot = Environment.GetEnvironmentVariable("FGO_PET_STATE_ROOT");
            if (!string.IsNullOrWhiteSpace(stateRoot))
            {
                Directory.CreateDirectory(stateRoot);
                // Exception.ToString() carries the full stack trace, whose frames embed source
                // absolute paths; redact the exception body only — stateRoot is an operator-configured
                // destination, not user data.
                File.WriteAllText(
                    Path.Combine(stateRoot, "startup-error.log"),
                    $"{DateTimeOffset.UtcNow:O}{Environment.NewLine}{ResourceDiagnostics.Redact($"{error}")}{Environment.NewLine}");
            }
        }
        catch
        {
            // Startup diagnostics must never replace the user-facing error path.
        }

        MessageBox.Show(
            error.Message,
            "FgoPet 启动失败",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        await RequestExitAsync(2);
    }
}
