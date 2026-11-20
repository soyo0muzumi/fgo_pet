using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FgoPet.App.Main;
using FgoPet.App.Windowing;
using FgoPet.Core.Geometry;
using FgoPet.Core.Windowing;

namespace FgoPet.App.CardDeck;

/// <summary>Anchors and synchronizes the transparent Card Shuffle window beside the portrait.</summary>
public sealed class CardDeckCoordinator : IDisposable
{
    private const long MaxDiagnosticBytes = 65_536;

    private readonly ICardDeckSession _session;
    private readonly CardDeckWebSurfaceFactory _factory;
    private readonly IScreenLayoutService _screen;
    private readonly PortraitWindow _portrait;
    private readonly PortraitWindowCoordinator _portraitCoordinator;
    private readonly CardDeckIconStore? _iconStore;
    private readonly WindowFeedWatcher _windowWatcher;
    private readonly string _diagnosticsPath;
    private readonly string _sessionCorrelation;
    private readonly object _diagLock = new();

    private CardDeckWindow? _window;
    private IReadOnlyList<CardDeckHitRect> _hitRegions = Array.Empty<CardDeckHitRect>();
    private bool _portraitHiddenByHost;
    private bool _disposed;

    public CardDeckCoordinator(
        ICardDeckSession session,
        CardDeckWebSurfaceFactory factory,
        IScreenLayoutService screen,
        PortraitWindow portrait,
        PortraitWindowCoordinator portraitCoordinator,
        string storageRoot,
        CardDeckIconStore? iconStore = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _screen = screen ?? throw new ArgumentNullException(nameof(screen));
        _portrait = portrait ?? throw new ArgumentNullException(nameof(portrait));
        _portraitCoordinator = portraitCoordinator ?? throw new ArgumentNullException(nameof(portraitCoordinator));
        _iconStore = iconStore;
        _diagnosticsPath = Path.Combine(Path.GetFullPath(storageRoot), "card-deck-diagnostics.jsonl");
        _sessionCorrelation = Convert.ToHexString(SHA256.HashData(Guid.NewGuid().ToByteArray()))[..8];

        _windowWatcher = new WindowFeedWatcher(
            _portrait.Dispatcher,
            () => _portrait.IsVisible ? _portraitCoordinator.PortraitDeviceBounds : null);
        _windowWatcher.ProgressChanged += OnWindowCatchProgressChanged;
        _windowWatcher.WindowCaught += OnWindowCaught;
        _windowWatcher.Start();

        _portraitCoordinator.GeometryChanged += OnPortraitGeometryChanged;
        _portrait.LocationChanged += OnPortraitLocationChanged;
        _portrait.IsVisibleChanged += OnPortraitVisibleChanged;
        _portrait.Closed += OnPortraitClosed;
        _portrait.FilesDropped += OnFilesDropped;
        _session.Changed += OnSessionChanged;
        _session.HitRegionsChanged += OnHitRegionsChanged;
        _session.HostNavigationRequested += OnHostNavigationRequested;
    }

    public event Action<string>? HostNavigationRequested;

    public void ShowIdlePeek()
    {
        if (_disposed) return;
        _portraitHiddenByHost = false;
        _session.SetMode(CardDeckMode.IdlePeek);
        _window?.Hide();
        RecordDiagnostic("lifecycle", "CARD_DECK_IDLE_HIDDEN");
    }

    public void ToggleStack()
    {
        if (_disposed) return;
        _portraitHiddenByHost = false;
        var current = _session.ReadSnapshot();
        var next = current.Mode == CardDeckMode.IdlePeek ? CardDeckMode.Stack : CardDeckMode.IdlePeek;
        _session.SetMode(next);
        if (next == CardDeckMode.IdlePeek)
        {
            _window?.Hide();
        }
        else
        {
            EnsureAndShowWindow();
        }
        RecordDiagnostic("mode", next == CardDeckMode.Stack ? "CARD_DECK_OPENED" : "CARD_DECK_COLLAPSED");
    }

    public void SyncWithPortraitVisibility(bool portraitVisible)
    {
        if (_disposed) return;
        _portraitHiddenByHost = !portraitVisible;
        if (!portraitVisible)
        {
            _window?.Hide();
        }
        else if (_portrait.IsVisible && _session.ReadSnapshot().Mode != CardDeckMode.IdlePeek)
        {
            EnsureAndShowWindow();
        }
    }

    public void Hide()
    {
        _portraitHiddenByHost = true;
        _window?.Hide();
    }

    internal static (DeviceRect WindowBounds, string Side, double AnchorOffsetX) ComputePlacement(
        DeviceRect portraitBounds,
        DeviceRect workArea,
        Dpi2 dpi,
        double widthDip = CardDeckWindow.DefaultWidthDip,
        double heightDip = CardDeckWindow.DefaultHeightDip)
    {
        if (!double.IsFinite(dpi.X) || dpi.X <= 0 || !double.IsFinite(dpi.Y) || dpi.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(dpi));

        var width = Math.Min(workArea.Width, Math.Max(1, (int)Math.Ceiling(widthDip * dpi.X)));
        var height = Math.Min(workArea.Height, Math.Max(1, (int)Math.Ceiling(heightDip * dpi.Y)));

        // Center horizontally in front of Mash's torso and anchor top at collarbone height (~54%)
        // so her head, hair, glasses, and chin stay completely clear above the cards.
        var portraitCenterX = portraitBounds.Left + portraitBounds.Width / 2.0;
        var x = (int)Math.Round(portraitCenterX - width / 2.0);
        var collarY = portraitBounds.Top + (int)Math.Round(portraitBounds.Height * 0.54);
        var y = collarY - (int)Math.Round(8 * dpi.Y);
        var clamped = ScreenLayout.ClampFullyVisible(new DeviceRect(x, y, width, height), workArea);

        var clampedCenterX = clamped.Left + clamped.Width / 2.0;
        var rawOffsetDip = (portraitCenterX - clampedCenterX) / dpi.X;
        var maxOffsetDip = Math.Max(0.0, (widthDip - 204.0) / 2.0);
        var anchorOffsetX = Math.Round(Math.Clamp(rawOffsetDip, -maxOffsetDip, maxOffsetDip), 1);
        return (clamped, "center", anchorOffsetX);
    }

    private void EnsureAndShowWindow()
    {
        if (_disposed || _portraitHiddenByHost || !_portrait.IsVisible) return;
        if (_window is null)
        {
            var window = new CardDeckWindow
            {
                Topmost = _portrait.Topmost,
                Owner = _portrait,
            };
            window.EscapePressed += OnWindowEscapePressed;
            window.FilesDropped += OnFilesDropped;
            window.FileDragHoverChanged += OnWindowFileDragHoverChanged;
            window.AttachSurface(_factory.CreateView());
            _window = window;
        }

        PositionNearPortrait();
        if (!_window.IsVisible) _window.Show();
        var snap = _session.ReadSnapshot();
        _window.UpdateHitState(snap.Mode, snap.Side, _hitRegions);
    }

    private void PositionNearPortrait()
    {
        if (_window is null || _disposed) return;
        var portraitBounds = _portraitCoordinator.PortraitDeviceBounds;
        var monitors = _screen.GetMonitors();
        var monitor = TransientSurfacePlacement.SelectMonitor(portraitBounds, monitors)
            ?? monitors.FirstOrDefault(m => m.IsPrimary)
            ?? monitors.FirstOrDefault();
        if (monitor is null) return;

        var dpi = _screen.GetDpi(monitor.Id);
        if (!double.IsFinite(dpi.X) || dpi.X <= 0) dpi = new Dpi2(1.0, 1.0);
        var (bounds, side, anchorOffsetX) = ComputePlacement(portraitBounds, monitor.WorkArea, dpi);

        _window.Left = bounds.X / dpi.X;
        _window.Top = bounds.Y / dpi.Y;
        _window.Width = bounds.Width / dpi.X;
        _window.Height = bounds.Height / dpi.Y;
        TransientSurfacePlacement.ApplyNativeBounds(_window, bounds);

        var current = _session.ReadSnapshot();
        if (current.Side != side)
        {
            _session.SetAnchorSide(side);
        }
        if (Math.Abs(current.AnchorOffsetX - anchorOffsetX) >= 0.5)
        {
            _session.SetAnchorOffset(anchorOffsetX);
        }
    }

    private void OnWindowEscapePressed()
    {
        var current = _session.ReadSnapshot();
        if (current.Mode == CardDeckMode.Expanded) _session.SetMode(CardDeckMode.Stack);
        else if (current.Mode == CardDeckMode.Stack) _session.SetMode(CardDeckMode.IdlePeek);
    }

    private void OnPortraitGeometryChanged()
    {
        if (_disposed || _portrait.Dispatcher.HasShutdownStarted) return;
        _portrait.Dispatcher.BeginInvoke(PositionNearPortrait);
    }

    private void OnPortraitLocationChanged(object? sender, EventArgs e)
    {
        if (_disposed || _window is not { IsVisible: true }) return;
        PositionNearPortrait();
    }

    private void OnPortraitVisibleChanged(object sender, System.Windows.DependencyPropertyChangedEventArgs e)
    {
        SyncWithPortraitVisibility(_portrait.IsVisible);
    }

    private void OnPortraitClosed(object? sender, EventArgs e) => Dispose();

    private void OnSessionChanged(CardDeckSnapshot snapshot)
    {
        if (_disposed || _portrait.Dispatcher.HasShutdownStarted) return;
        _portrait.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _window?.ApplyStateMeta(snapshot.Mode, snapshot.Side);
            if (snapshot.Mode == CardDeckMode.IdlePeek)
            {
                _window?.Hide();
            }
            else if (!_portraitHiddenByHost && _portrait.IsVisible)
            {
                EnsureAndShowWindow();
            }
        });
    }

    private void OnHitRegionsChanged(IReadOnlyList<CardDeckHitRect> regions)
    {
        if (_disposed || _portrait.Dispatcher.HasShutdownStarted) return;
        _portrait.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _hitRegions = regions;
            var snap = _session.ReadSnapshot();
            _window?.UpdateHitState(snap.Mode, snap.Side, regions);
        });
    }

    private void OnHostNavigationRequested(string target)
    {
        if (_disposed || _portrait.Dispatcher.HasShutdownStarted) return;
        _portrait.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            RecordDiagnostic("navigation", $"NAV_{target.ToUpperInvariant()}");
            HostNavigationRequested?.Invoke(target);
        });
    }

    private void OnWindowFileDragHoverChanged(bool active)
    {
        if (_disposed) return;
        _portrait.SetFileDropHighlight(active);
    }

    private void OnFilesDropped(IReadOnlyList<string> paths)
    {
        if (_disposed || paths.Count == 0) return;
        _portrait.SetFileDropHighlight(false);
        var accepted = 0;
        foreach (var path in paths)
        {
            if (accepted >= 5) break;
            var request = WindowsShellIconExtractor.TryInspectDroppedPath(path, _iconStore);
            if (request is null) continue;
            _session.PresentFedFile(request);
            accepted++;
        }
        if (accepted > 0)
        {
            RecordDiagnostic("feed", "CARD_DECK_FED_FILE");
        }
    }

    private void OnWindowCatchProgressChanged(double progress, string? appName)
    {
        if (_disposed) return;
        _portrait.SetWindowCatchProgress(progress, appName);
    }

    private void OnWindowCaught(CaughtWindowInfo info)
    {
        if (_disposed) return;
        var pngDataUrl = WindowsShellIconExtractor.TryExtractWindowIconDataUrl(info.Handle, info.ExecutablePath);
        var iconAssetId = pngDataUrl is not null ? _iconStore?.RegisterPngDataUrl(pngDataUrl) : null;
        _session.PresentFedWindow(new CardDeckFedWindowRequest(
            info.Title,
            info.ApplicationName,
            "violet",
            iconAssetId));
        RecordDiagnostic("feed", "CARD_DECK_FED_WINDOW");
    }

    private void RecordDiagnostic(string stage, string code)
    {
        try
        {
            lock (_diagLock)
            {
                var dir = Path.GetDirectoryName(_diagnosticsPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(_diagnosticsPath) && new FileInfo(_diagnosticsPath).Length >= MaxDiagnosticBytes)
                {
                    return;
                }
                var line = JsonSerializer.Serialize(new
                {
                    time = DateTimeOffset.UtcNow,
                    correlation = _sessionCorrelation,
                    stage,
                    code,
                });
                File.AppendAllText(_diagnosticsPath, line + Environment.NewLine, Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // Diagnostics are best-effort and must never disturb shell behavior.
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _portraitCoordinator.GeometryChanged -= OnPortraitGeometryChanged;
        _portrait.LocationChanged -= OnPortraitLocationChanged;
        _portrait.IsVisibleChanged -= OnPortraitVisibleChanged;
        _portrait.Closed -= OnPortraitClosed;
        _portrait.FilesDropped -= OnFilesDropped;
        _session.Changed -= OnSessionChanged;
        _session.HitRegionsChanged -= OnHitRegionsChanged;
        _session.HostNavigationRequested -= OnHostNavigationRequested;

        _windowWatcher.ProgressChanged -= OnWindowCatchProgressChanged;
        _windowWatcher.WindowCaught -= OnWindowCaught;
        _windowWatcher.Dispose();

        if (_window is { } win)
        {
            _window = null;
            win.EscapePressed -= OnWindowEscapePressed;
            win.FilesDropped -= OnFilesDropped;
            win.FileDragHoverChanged -= OnWindowFileDragHoverChanged;
            if (!win.Dispatcher.HasShutdownStarted)
            {
                if (win.Dispatcher.CheckAccess()) win.Close();
                else win.Dispatcher.Invoke(win.Close);
            }
        }
        RecordDiagnostic("lifecycle", "CARD_DECK_DISPOSED");
    }
}
