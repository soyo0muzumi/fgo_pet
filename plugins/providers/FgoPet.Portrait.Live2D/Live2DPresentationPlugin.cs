using System.Windows.Threading;
using FgoPet.Extensibility;
using FgoPet.Kernel.Companion;

namespace FgoPet.App.Portraits.Live2D;

/// <summary>Projects Stage presentation changes into the Live2D renderer.</summary>
public sealed class Live2DPresentationPlugin(
    CompanionPresentation presentation, Live2DPortraitController portrait) : IFgoPetPlugin, IDisposable
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private CancellationToken _stopping;
    private bool _started;
    private bool _disposed;
    public PluginManifest Manifest { get; } = new("firstparty.portrait-live2d", "1.0.0", 1, []);
    public PluginContributions Contributions => PluginContributions.Empty;

    public ValueTask StartAsync(CancellationToken stoppingToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return ValueTask.CompletedTask;
        _started = true;
        _stopping = stoppingToken;
        presentation.Changed += OnPresentation;
        OnPresentation(presentation.Current);
        return ValueTask.CompletedTask;
    }

    private void OnPresentation(CompanionPresentationState? state)
    {
        if (state is null)
        {
            Dispatch(() =>
            {
                if (presentation.Current is null) portrait.SetDialogueFeedback("idle");
            });
            return;
        }
        Dispatch(() =>
        {
            if (presentation.IsCurrent(state) && portrait.MatchesRole(state.Role)) portrait.SetExpression(state.Expression);
        });
    }

    private void Dispatch(Action action)
    {
        if (_disposed || _stopping.IsCancellationRequested || _dispatcher.HasShutdownStarted) return;
        _dispatcher.BeginInvoke(() =>
        {
            if (!_disposed && !_stopping.IsCancellationRequested) action();
        });
    }

    public ValueTask StopAsync(CancellationToken cancellationToken) { Dispose(); return ValueTask.CompletedTask; }
    public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        presentation.Changed -= OnPresentation;
    }
}
