using System.Windows.Threading;
using FgoPet.UiSdk;

namespace FgoPet.App.Windowing;

public enum DeskPropKind { Focus, Todo, Journal, Settings, Letter, JournalArchive }

public sealed class DeskPropWindowManager(Dispatcher dispatcher) : IDisposable
{
    private readonly Dictionary<DeskPropKind, TransparentPropWindow> windows = new();
    private bool disposed;

    public WebView2EnvironmentPool WebEnvironments { get; } = new(dispatcher);

    public TransparentPropWindow GetOrCreate(DeskPropKind kind, Func<TransparentPropWindow> create)
    {
        dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(create);
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (windows.TryGetValue(kind, out var window) && !window.IsClosed) return window;
        window = create();
        if (window.IsClosed || window.Dispatcher != dispatcher)
            throw new ArgumentException("The prop window must be open on the owning dispatcher.", nameof(create));
        windows[kind] = window;
        return window;
    }

    public void Dispose()
    {
        dispatcher.VerifyAccess();
        if (disposed) return;
        disposed = true;
        try
        {
            foreach (var window in windows.Values)
                if (!window.IsClosed) window.Close();
        }
        finally { windows.Clear(); }
    }
}
