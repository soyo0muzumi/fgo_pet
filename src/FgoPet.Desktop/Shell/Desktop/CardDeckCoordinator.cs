using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Interop;
using FgoPet.App.Main;
using FgoPet.App.Windowing;
using FgoPet.Core.Geometry;
using FgoPet.Core.Windowing;

namespace FgoPet.App.CardDeck;

/// <summary>Anchors and synchronizes the transparent Card Shuffle window beside the portrait.</summary>
public sealed class CardDeckCoordinator : IDisposable
{
    private const long MaxDiagnosticBytes = 65_536;
    private const int WmHotKey = 0x0312;
    private const int WmClipboardUpdate = 0x031D;
    private const int HotKeyIdScreenCapture = 0x4647;
    private const uint ModAlt = 0x0001;
    private const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkS = 0x53;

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
    private CardDeckScreenCaptureOverlay? _activeCaptureOverlay;
    private HwndSource? _portraitHookSource;
    private IntPtr _portraitHookHwnd;
    private bool _clipboardListenerRegistered;
    private bool _hotKeyRegistered;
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

        _session.RegisterExternalDndProbe(WindowFeedWatcher.IsExternalFullScreenAppActive);
        _session.RegisterClipboardImageReader(() => WindowsShellIconExtractor.TryReadClipboardImage(_iconStore));
        _session.RegisterScreenCaptureStarter(StartScreenRegionCapture);

        _windowWatcher = new WindowFeedWatcher(
            _portrait.Dispatcher,
            () => _portrait.IsVisible ? _portraitCoordinator.PortraitDeviceBounds : null);
        _windowWatcher.ProgressChanged += OnWindowCatchProgressChanged;
        _windowWatcher.WindowCaught += OnWindowCaught;
        _windowWatcher.Start();

        _portraitCoordinator.GeometryChanged += OnPortraitGeometryChanged;
        _portraitCoordinator.PortraitDragStarted += _windowWatcher.BeginPortraitDrag;
        _portraitCoordinator.PortraitDragEnded += _windowWatcher.EndPortraitDrag;
        _portrait.SourceInitialized += OnPortraitSourceInitialized;
        _portrait.LocationChanged += OnPortraitLocationChanged;
        _portrait.IsVisibleChanged += OnPortraitVisibleChanged;
        _portrait.Closed += OnPortraitClosed;
        _portrait.FilesDropped += OnFilesDropped;
        _portrait.TextDropped += OnTextDropped;
        _portrait.FileDragHoverChanged += OnPortraitFileDragHoverChanged;
        _session.Changed += OnSessionChanged;
        _session.HitRegionsChanged += OnHitRegionsChanged;
        _session.HostNavigationRequested += OnHostNavigationRequested;

        TryAttachPortraitNativeHooks();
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
        else if (_portrait.IsVisible)
        {
            var snap = _session.ReadSnapshot();
            if (snap.Mode != CardDeckMode.IdlePeek || snap.HasClipboardImagePrompt)
            {
                EnsureAndShowWindow();
            }
        }
    }

    public void StartScreenRegionCapture()
    {
        if (_disposed || _activeCaptureOverlay is not null) return;

        var overlay = new CardDeckScreenCaptureOverlay(
            getPortraitBounds: () => _portrait.IsVisible ? _portraitCoordinator.PortraitDeviceBounds : null,
            onPortraitHoverChanged: active =>
            {
                if (_disposed) return;
                _portrait.SetFileDropHighlight(active);
                if (active) _session.NotifyFeedHover(true);
            },
            onRegionCommitted: rect =>
            {
                if (_disposed) return;
                var req = WindowsShellIconExtractor.TryCaptureScreenRegion(
                    rect.Left,
                    rect.Top,
                    rect.Width,
                    rect.Height,
                    _iconStore);
                if (req is not null)
                {
                    _session.PresentFedImageBytes(req);
                    RecordDiagnostic("feed", "CARD_DECK_FED_SCREEN_REGION");
                }
            });

        overlay.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeCaptureOverlay, overlay))
            {
                _activeCaptureOverlay = null;
            }
        };
        _activeCaptureOverlay = overlay;
        RecordDiagnostic("capture", "CARD_DECK_CAPTURE_STARTED");
        overlay.Show();
        overlay.Activate();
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
        double heightDip = CardDeckWindow.DefaultHeightDip,
        double? anchorHeightDip = null)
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
        var anchorHeight = Math.Min(workArea.Height, (int)Math.Ceiling((anchorHeightDip ?? heightDip) * dpi.Y));
        var clampedAnchor = ScreenLayout.ClampFullyVisible(new DeviceRect(x, y, width, Math.Max(height, anchorHeight)), workArea);
        var clamped = new DeviceRect(clampedAnchor.Left, clampedAnchor.Top, width, height);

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
            window.TextDropped += OnTextDropped;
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
        var current = _session.ReadSnapshot();
        var expandedProp = current.Mode == CardDeckMode.Expanded
            && current.Cards.Any(card => card.Id == current.ActiveCardId
                && (card.FocusDetail is not null
                    || (card.Kind == CardKind.Todo && card.TodoDetail is not null)
                    || (card.Kind == CardKind.Topic && card.TopicDetail is not null)));
        var heightDip = expandedProp ? CardDeckWindow.ExpandedPropHeightDip : CardDeckWindow.DefaultHeightDip;
        var (bounds, side, anchorOffsetX) = ComputePlacement(portraitBounds, monitor.WorkArea, dpi,
            heightDip: heightDip, anchorHeightDip: CardDeckWindow.ExpandedPropHeightDip);

        var left = bounds.X / dpi.X;
        var top = bounds.Y / dpi.Y;
        var width = bounds.Width / dpi.X;
        var height = bounds.Height / dpi.Y;
        if (_window.Left != left || _window.Top != top || _window.Width != width || _window.Height != height)
        {
            _window.Left = left;
            _window.Top = top;
            _window.Width = width;
            _window.Height = height;
        }
        if (!TransientSurfacePlacement.TryReadNativeBounds(_window, out var appliedBounds) || appliedBounds != bounds)
        {
            TransientSurfacePlacement.ApplyNativeBounds(_window, bounds);
        }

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
        if (current.Mode == CardDeckMode.Expanded)
        {
            if (_window?.TryRequestCollapse() != true) _session.SetMode(CardDeckMode.Stack);
        }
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
            if (snapshot.Mode == CardDeckMode.IdlePeek && !snapshot.HasClipboardImagePrompt)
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

    private void OnPortraitFileDragHoverChanged(bool active)
    {
        if (_disposed) return;
        if (active) _session.NotifyFeedHover(true);
    }

    private void OnWindowFileDragHoverChanged(bool active)
    {
        if (_disposed) return;
        _portrait.SetFileDropHighlight(active);
        if (active) _session.NotifyFeedHover(true);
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

    private void OnTextDropped(string text)
    {
        if (_disposed || string.IsNullOrWhiteSpace(text)) return;
        _portrait.SetFileDropHighlight(false);
        _session.PresentFedText(text);
        RecordDiagnostic("feed", "CARD_DECK_FED_TEXT");
    }

    private void OnWindowCatchProgressChanged(double progress, string? appName)
    {
        if (_disposed) return;
        _portrait.SetWindowCatchProgress(progress, appName);
        if (progress > 0.0) _session.NotifyFeedHover(true);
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
            iconAssetId)
        {
            TrustedWindowHandle = info.Handle,
        });
        RecordDiagnostic("feed", "CARD_DECK_FED_WINDOW");
    }

    private void OnPortraitSourceInitialized(object? sender, EventArgs e) => TryAttachPortraitNativeHooks();

    private void TryAttachPortraitNativeHooks()
    {
        if (_disposed || _portraitHookSource is not null) return;
        var hwnd = new WindowInteropHelper(_portrait).Handle;
        if (hwnd == IntPtr.Zero) return;

        var src = HwndSource.FromHwnd(hwnd);
        if (src is null) return;

        _portraitHookHwnd = hwnd;
        _portraitHookSource = src;
        _portraitHookSource.AddHook(OnPortraitWindowMessage);
        _clipboardListenerRegistered = AddClipboardFormatListener(hwnd);
        _hotKeyRegistered = RegisterHotKey(hwnd, HotKeyIdScreenCapture, ModAlt | ModShift | ModNoRepeat, VkS);
    }

    private void DetachPortraitNativeHooks()
    {
        if (_portraitHookSource is not null)
        {
            _portraitHookSource.RemoveHook(OnPortraitWindowMessage);
            _portraitHookSource = null;
        }
        if (_portraitHookHwnd != IntPtr.Zero)
        {
            if (_clipboardListenerRegistered)
            {
                _ = RemoveClipboardFormatListener(_portraitHookHwnd);
                _clipboardListenerRegistered = false;
            }
            if (_hotKeyRegistered)
            {
                _ = UnregisterHotKey(_portraitHookHwnd, HotKeyIdScreenCapture);
                _hotKeyRegistered = false;
            }
            _portraitHookHwnd = IntPtr.Zero;
        }
    }

    private IntPtr OnPortraitWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_disposed) return IntPtr.Zero;

        if (msg == WmClipboardUpdate)
        {
            if (WindowsShellIconExtractor.HasClipboardImageFormat())
            {
                _session.NotifyClipboardImageDetected();
                RecordDiagnostic("clipboard", "CARD_DECK_CLIPBOARD_IMAGE_DETECTED");
            }
        }
        else if (msg == WmHotKey && wParam.ToInt32() == HotKeyIdScreenCapture)
        {
            handled = true;
            StartScreenRegionCapture();
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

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
        DetachPortraitNativeHooks();
        _portraitCoordinator.GeometryChanged -= OnPortraitGeometryChanged;
        _portraitCoordinator.PortraitDragStarted -= _windowWatcher.BeginPortraitDrag;
        _portraitCoordinator.PortraitDragEnded -= _windowWatcher.EndPortraitDrag;
        _portrait.SourceInitialized -= OnPortraitSourceInitialized;
        _portrait.LocationChanged -= OnPortraitLocationChanged;
        _portrait.IsVisibleChanged -= OnPortraitVisibleChanged;
        _portrait.Closed -= OnPortraitClosed;
        _portrait.FilesDropped -= OnFilesDropped;
        _portrait.TextDropped -= OnTextDropped;
        _portrait.FileDragHoverChanged -= OnPortraitFileDragHoverChanged;
        _session.Changed -= OnSessionChanged;
        _session.HitRegionsChanged -= OnHitRegionsChanged;
        _session.HostNavigationRequested -= OnHostNavigationRequested;

        _windowWatcher.ProgressChanged -= OnWindowCatchProgressChanged;
        _windowWatcher.WindowCaught -= OnWindowCaught;
        _windowWatcher.Dispose();

        if (_activeCaptureOverlay is { } overlay)
        {
            _activeCaptureOverlay = null;
            if (!overlay.Dispatcher.HasShutdownStarted)
            {
                if (overlay.Dispatcher.CheckAccess()) overlay.Close();
                else overlay.Dispatcher.Invoke(overlay.Close);
            }
        }

        if (_window is { } win)
        {
            _window = null;
            win.EscapePressed -= OnWindowEscapePressed;
            win.FilesDropped -= OnFilesDropped;
            win.TextDropped -= OnTextDropped;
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
