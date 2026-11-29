using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FgoPet.App.CardDeck;
using FgoPet.App.Panels;
using FgoPet.App.Windowing;
using FgoPet.Core.Geometry;
using FgoPet.Core.Panels;

namespace FgoPet.App.Main;

/// <summary>
/// Transparent, borderless, always-on-top portrait host window. The exact DPI,
/// placement, hit-testing, and lifecycle behavior is completed in Tasks 8-10.
/// </summary>
public partial class PortraitWindow : Window
{
    private readonly AttachedPanelViewModel _panel;
    private readonly AttachedPanelView _panelView;
    private readonly DispatcherTimer _idleTimer;
    private PortraitGeometry? _geometry;
    private double _portraitOffsetX;
    private double _portraitOffsetY;
    private bool _stablePanelLayoutPrepared;
    private DeviceRect? _panelWorkArea;
    private Dpi2 _panelDpi = new(1, 1);
    private bool _panelOnLeft;
    private DeviceRect? _panelRelativeBounds;
    private bool _marginEntriesOnly;
    private bool _suppressAttachedPanel;
    private bool _fileDropActive;
    private double _windowCatchProgress;
    private string? _windowCatchApp;

    private static readonly SolidColorBrush FileHaloStroke = CreateFrozenBrush(0xCC, 0x8D, 0x7B, 0xFF);
    private static readonly SolidColorBrush FileHaloFill = CreateFrozenBrush(0x28, 0x8D, 0x7B, 0xFF);
    private static readonly SolidColorBrush CatchHaloStroke = CreateFrozenBrush(0x99, 0x6C, 0x54, 0xEE);
    private static readonly SolidColorBrush CatchHaloFill = CreateFrozenBrush(0x22, 0x6C, 0x54, 0xEE);
    private static readonly SolidColorBrush CatchArcStroke = CreateFrozenBrush(0xFF, 0x9C, 0x8A, 0xFF);
    private static readonly SolidColorBrush LockedHaloStroke = CreateFrozenBrush(0xFF, 0x45, 0xD1, 0xA4);
    private static readonly SolidColorBrush LockedHaloFill = CreateFrozenBrush(0x2B, 0x45, 0xD1, 0xA4);

    internal void UseMarginEntries()
    {
        _marginEntriesOnly = true;
        _panelView.UseMarginEntries();
        ApplyPanelState();
    }

    internal void SuppressAttachedPanel()
    {
        _suppressAttachedPanel = true;
        ApplyPanelState();
    }

    public PortraitWindow() : this(new AttachedPanelViewModel(TimeProvider.System))
    {
    }

    public PortraitWindow(AttachedPanelViewModel panel)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        InitializeComponent();
        _idleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _idleTimer.Tick += (_, _) => HandlePanelIdleTick();
        _panelView = new AttachedPanelView { DataContext = panel };
        PanelHost.Content = _panelView;
        _panelView.CompactSizeChanged += () =>
        {
            if (_geometry is not null && _panelWorkArea is { } area)
                ArrangeStablePanelLayout(_geometry, area, _panelDpi);
        };
        panel.PropertyChanged += OnPanelPropertyChanged;
        Loaded += (_, _) => _idleTimer.Start();
        Closed += (_, _) =>
        {
            _idleTimer.Stop();
            panel.PropertyChanged -= OnPanelPropertyChanged;
            _panelView.Dispose();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                HandleEscape();
                e.Handled = true;
            }
        };
        PreviewDragEnter += OnWindowPreviewDragOver;
        PreviewDragOver += OnWindowPreviewDragOver;
        PreviewDragLeave += OnWindowPreviewDragLeave;
        PreviewDrop += OnWindowPreviewDrop;
        ApplyPanelState();
    }

    public FrameworkElement? PortraitContent => Portrait.Content as FrameworkElement;

    internal AttachedPanelViewModel AttachedPanel => _panel;

    internal bool IsAttachedPanelVisible => PanelHost.Visibility == Visibility.Visible;

    internal DeviceRect GetTransientAnchor(DeviceRect portraitBounds)
    {
        if (!IsAttachedPanelVisible || _panelRelativeBounds is not { } relative) return portraitBounds;
        var left = Math.Min(portraitBounds.Left, portraitBounds.Left + relative.Left);
        var top = Math.Min(portraitBounds.Top, portraitBounds.Top + relative.Top);
        var right = Math.Max(portraitBounds.Right, portraitBounds.Left + relative.Right);
        var bottom = Math.Max(portraitBounds.Bottom, portraitBounds.Top + relative.Bottom);
        return new DeviceRect(left, top, right - left, bottom - top);
    }

    internal LogicalRect PortraitScreenBounds => new(
        Left + _portraitOffsetX,
        Top + _portraitOffsetY,
        _geometry?.LogicalSize.Width ?? Width,
        _geometry?.LogicalSize.Height ?? Height);

    internal LogicalPoint PortraitHostOffset => new(_portraitOffsetX, _portraitOffsetY);

    public event Action? ChatRequested;
    public event Action<IReadOnlyList<string>>? FilesDropped;
    public event Action<string>? TextDropped;
    public event Action<bool>? FileDragHoverChanged;
    internal Func<Point, bool>? ManagementHitTest { get; set; }

    internal void SetFileDropHighlight(bool active)
    {
        var changed = _fileDropActive != active;
        _fileDropActive = active;
        UpdateDropChargeOverlay();
        if (changed) FileDragHoverChanged?.Invoke(active);
    }

    internal void SetWindowCatchProgress(double progress, string? appName)
    {
        _windowCatchProgress = double.IsFinite(progress) ? Math.Clamp(progress, 0.0, 1.0) : 0.0;
        _windowCatchApp = string.IsNullOrWhiteSpace(appName) ? null : appName.Trim();
        UpdateDropChargeOverlay();
    }

    internal void HandlePortraitClick()
    {
        if (ChatRequested is { } open) open();
        else _panel.PortraitClick();
    }

    internal void HandleEscape()
    {
        if (!_panelView.CollapseQuickActions()) _panel.Escape();
    }

    internal void HandlePanelIdleTick()
    {
        _panel.Tick();
    }

    internal bool IsAttachedPanelHit(Point logicalPoint)
    {
        if (!IsAttachedPanelVisible)
        {
            return false;
        }

        var left = Canvas.GetLeft(PanelHost);
        var top = Canvas.GetTop(PanelHost);
        if (_panel.IsCompactSurfaceActive)
        {
            // A ribbon reserves transparent space for its hover controls. Only
            // visible content participates in hit testing; empty space stays pass-through.
            return PanelHost.InputHitTest(new Point(logicalPoint.X - left, logicalPoint.Y - top)) is not null;
        }
        var width = PanelHost.ActualWidth > 0 ? PanelHost.ActualWidth : PanelHost.DesiredSize.Width;
        var height = PanelHost.ActualHeight > 0 ? PanelHost.ActualHeight : Math.Min(PanelHost.DesiredSize.Height, PanelHost.MaxHeight);
        return logicalPoint.X >= left && logicalPoint.X < left + width
            && logicalPoint.Y >= top && logicalPoint.Y < top + height;
    }

    internal Point ToPortraitLocal(Point windowPoint) => new(
        windowPoint.X - _portraitOffsetX,
        windowPoint.Y - _portraitOffsetY);

    internal void MovePortraitToDevice(DevicePoint location, Dpi2 dpi)
    {
        Left = (location.X / dpi.X) - _portraitOffsetX;
        Top = (location.Y / dpi.Y) - _portraitOffsetY;
        TransientSurfacePlacement.MoveNativeWindow(this, new DevicePoint(
            location.X - (int)Math.Round(_portraitOffsetX * dpi.X),
            location.Y - (int)Math.Round(_portraitOffsetY * dpi.Y)));
    }

    /// <summary>Loads a validated snapshot at the given window/portrait geometry.</summary>
    public void Present(FrameworkElement content, PortraitGeometry geometry)
    {
        _stablePanelLayoutPrepared = false;
        _geometry = geometry;
        if (!ReferenceEquals(Portrait.Content, content)) Portrait.Content = content;
        Portrait.Width = geometry.LogicalSize.Width;
        Portrait.Height = geometry.LogicalSize.Height;
        DropChargeOverlay.Width = geometry.LogicalSize.Width;
        DropChargeOverlay.Height = geometry.LogicalSize.Height;
        SyncDropOverlayLayout();
        if (_panel.State == AttachedPanelState.Collapsed)
        {
            CollapsePanelLayout();
        }
    }

    internal DeviceRect ArrangeOverlayPanel(PortraitGeometry geometry, DeviceRect workArea, Dpi2 dpi)
    {
        return ArrangeStablePanelLayout(geometry, workArea, dpi);
    }

    internal void PrepareStablePanelLayout(PortraitGeometry geometry, DeviceRect workArea, Dpi2 dpi)
    {
        ArrangeStablePanelLayout(geometry, workArea, dpi);
    }

    private DeviceRect ArrangeStablePanelLayout(PortraitGeometry geometry, DeviceRect workArea, Dpi2 dpi)
    {
        _panelWorkArea = workArea;
        _panelDpi = dpi;
        _geometry = geometry;
        var windowLeft = double.IsFinite(Left) ? Left : 0;
        var windowTop = double.IsFinite(Top) ? Top : 0;
        var portraitLeft = (int)Math.Round((windowLeft + _portraitOffsetX) * dpi.X);
        var portraitTop = (int)Math.Round((windowTop + _portraitOffsetY) * dpi.Y);
        var portraitBounds = new DeviceRect(
            portraitLeft,
            portraitTop,
            geometry.DeviceSize.Width,
            geometry.DeviceSize.Height);
        var anchor = new DevicePoint(
            portraitLeft + geometry.PanelAnchorDevice.X,
            portraitTop + geometry.PanelAnchorDevice.Y);

        var workAreaHeightDip = workArea.Height / dpi.Y;
        var focusSurfaceVisible = _panel.State == AttachedPanelState.ExpandedFocus || _panel.IsCompactSurfaceActive;
        var runningRibbon = _panel.IsCompactSurfaceActive;
        var panelWidthDip = runningRibbon ? 220 : AttachedPanelVisualMetrics.CalculateWidth(geometry.LogicalSize.Width, focusSurfaceVisible);
        var panelHeightDip = runningRibbon ? Math.Min(142, workAreaHeightDip * AttachedPanelVisualMetrics.WorkAreaRatio) : AttachedPanelVisualMetrics.CalculateHeight(
            _panel.State,
            _panel.IsCompactSurfaceActive,
            _panel.BlocksAutoCollapse,
            workAreaHeightDip, _panelView.QuickActionsExpanded, focusSurfaceVisible);
        // Reserve the largest expanded footprint so switching sections never moves the portrait.
        var reservedHeightDip = runningRibbon ? panelHeightDip : AttachedPanelVisualMetrics.CalculateReservedHeight(workAreaHeightDip);
        PanelHost.Width = panelWidthDip;
        PanelHost.Height = panelHeightDip;
        PanelHost.MaxHeight = panelHeightDip;
        _panelView.ApplyPhase0Clip(panelWidthDip, panelHeightDip, panelWidthDip / 22.0);
        PanelHost.Measure(new Size(panelWidthDip, panelHeightDip));
        var desired = new DeviceSize(
            Math.Max(1, (int)Math.Ceiling(panelWidthDip * dpi.X)),
            Math.Max(1, (int)Math.Ceiling(panelHeightDip * dpi.Y)));
        var panelWidth = Math.Min(desired.Width, workArea.Width);
        var panelHeight = Math.Min(desired.Height, (int)Math.Floor(workArea.Height * AttachedPanelVisualMetrics.WorkAreaRatio));
        var reservedHeight = Math.Min(
            Math.Max(1, (int)Math.Ceiling(reservedHeightDip * dpi.Y)),
            (int)Math.Floor(workArea.Height * AttachedPanelVisualMetrics.WorkAreaRatio));
        var marginX = Math.Min((int)Math.Round(16 * dpi.X), Math.Max(0, (workArea.Width - panelWidth) / 2));
        var marginY = Math.Min((int)Math.Round(16 * dpi.Y), Math.Max(0, (workArea.Height - reservedHeight) / 2));
        var entryHeight = (int)Math.Ceiling(AttachedPanelVisualMetrics.CalculateHeight(
            AttachedPanelState.Compact, false, false, workAreaHeightDip) * dpi.Y);
        var gap = Math.Max(1, (int)Math.Round(12 * dpi.X));
        var rightLeft = portraitBounds.Right + gap;
        var leftLeft = portraitBounds.Left - panelWidth - gap;
        // Choose a side using the widest entry/focus footprint, so changing
        // panel content does not push the icon rail across the portrait.
        var sideWidth = Math.Min(workArea.Width, Math.Max(panelWidth,
            (int)Math.Ceiling(AttachedPanelVisualMetrics.CalculateWidth(geometry.LogicalSize.Width, true) * dpi.X)));
        var rightFits = rightLeft + sideWidth <= workArea.Right - marginX;
        var leftFits = leftLeft >= workArea.Left + marginX;
        int preferredLeft;
        int preferredTop;
        if (runningRibbon)
        {
            // Leave room above the three-pixel ribbon for hover controls. Only
            // this transparent presentation moves; the portrait and owner stay put.
            preferredLeft = portraitBounds.Left + (portraitBounds.Width - panelWidth) / 2;
            preferredTop = portraitBounds.Bottom - (int)Math.Round(120 * dpi.Y);
        }
        else if (rightFits || leftFits)
        {
            var switchBuffer = (int)Math.Ceiling(32 * dpi.X);
            var useRight = rightFits && (!_panelOnLeft || !leftFits
                || rightLeft + sideWidth + switchBuffer <= workArea.Right - marginX);
            _panelOnLeft = !useRight;
            preferredLeft = useRight ? rightLeft : leftLeft;
            // Keep the base entries anchored; extra actions grow downward into
            // the already-reserved space instead of moving every icon upward.
            preferredTop = anchor.Y - entryHeight / 2;
        }
        else
        {
            preferredLeft = anchor.X - panelWidth / 2;
            var verticalGap = Math.Max(1, (int)Math.Round(12 * dpi.Y));
            var belowTop = portraitBounds.Bottom + verticalGap;
            var aboveTop = portraitBounds.Top - reservedHeight - verticalGap;
            preferredTop = belowTop + reservedHeight <= workArea.Bottom - marginY
                ? belowTop
                : aboveTop >= workArea.Top + marginY
                    ? aboveTop
                    : anchor.Y - entryHeight / 2;
        }

        _panelView.SetPlacementSide(_panelOnLeft);
        var panelBounds = new DeviceRect(
            Math.Clamp(preferredLeft, workArea.Left + marginX, workArea.Right - panelWidth - marginX),
            Math.Clamp(preferredTop, workArea.Top + marginY, workArea.Bottom - reservedHeight - marginY),
            panelWidth,
            panelHeight);
        var reservedPanelBounds = new DeviceRect(
            panelBounds.Left,
            Math.Clamp(panelBounds.Top, workArea.Top, workArea.Bottom - reservedHeight),
            panelWidth,
            reservedHeight);
        _panelRelativeBounds = new DeviceRect(panelBounds.Left - portraitBounds.Left,
            panelBounds.Top - portraitBounds.Top, panelBounds.Width, panelBounds.Height);
        PanelHost.MaxHeight = panelBounds.Height / dpi.Y;

        var hostLeft = Math.Min(portraitBounds.Left, reservedPanelBounds.Left);
        var hostTop = Math.Min(portraitBounds.Top, reservedPanelBounds.Top);
        var hostRight = Math.Max(portraitBounds.Right, reservedPanelBounds.Right);
        var hostBottom = Math.Max(portraitBounds.Bottom, reservedPanelBounds.Bottom);
        _portraitOffsetX = (portraitBounds.Left - hostLeft) / dpi.X;
        _portraitOffsetY = (portraitBounds.Top - hostTop) / dpi.Y;
        Canvas.SetLeft(Portrait, _portraitOffsetX);
        Canvas.SetTop(Portrait, _portraitOffsetY);
        Canvas.SetLeft(PanelHost, (panelBounds.Left - hostLeft) / dpi.X);
        Canvas.SetTop(PanelHost, (panelBounds.Top - hostTop) / dpi.Y);
        SyncDropOverlayLayout();
        Left = hostLeft / dpi.X;
        Top = hostTop / dpi.Y;
        Width = HostCanvas.Width = (hostRight - hostLeft) / dpi.X;
        Height = HostCanvas.Height = (hostBottom - hostTop) / dpi.Y;
        _stablePanelLayoutPrepared = true;
        return panelBounds;
    }

    private void OnPanelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AttachedPanelViewModel.State)
            or nameof(AttachedPanelViewModel.IsCompactSurfaceActive)
            or nameof(AttachedPanelViewModel.BlocksAutoCollapse))
        {
            ApplyPanelState();
        }
    }

    private void ApplyPanelState()
    {
        PanelHost.Visibility = !_suppressAttachedPanel
            && (_panel.IsCompactSurfaceActive || (!_marginEntriesOnly && _panel.State != AttachedPanelState.Collapsed)
                || (_marginEntriesOnly && _panel.State == AttachedPanelState.ExpandedFocus))
            ? Visibility.Visible
            : Visibility.Collapsed;
        if ((_suppressAttachedPanel || _panel.State == AttachedPanelState.Collapsed) && _geometry is not null && !_stablePanelLayoutPrepared)
        {
            CollapsePanelLayout();
        }
    }

    private void CollapsePanelLayout()
    {
        var geometry = _geometry!;
        var portraitLeft = Left + _portraitOffsetX;
        var portraitTop = Top + _portraitOffsetY;
        _portraitOffsetX = 0;
        _portraitOffsetY = 0;
        Canvas.SetLeft(Portrait, 0);
        Canvas.SetTop(Portrait, 0);
        SyncDropOverlayLayout();
        Left = portraitLeft;
        Top = portraitTop;
        Width = HostCanvas.Width = geometry.LogicalSize.Width;
        Height = HostCanvas.Height = geometry.LogicalSize.Height;
    }

    private void OnWindowPreviewDragOver(object sender, DragEventArgs e)
    {
        if (!WindowsShellIconExtractor.HasDroppablePayload(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        SetFileDropHighlight(true);
    }

    private void OnWindowPreviewDragLeave(object sender, DragEventArgs e)
    {
        if (!WindowsShellIconExtractor.HasDroppablePayload(e.Data)) return;
        SetFileDropHighlight(false);
    }

    private void OnWindowPreviewDrop(object sender, DragEventArgs e)
    {
        if (!WindowsShellIconExtractor.HasDroppablePayload(e.Data)) return;
        e.Handled = true;
        SetFileDropHighlight(false);
        var paths = WindowsShellIconExtractor.TryExtractDroppedLocalPaths(e.Data);
        if (paths.Count > 0)
        {
            FilesDropped?.Invoke(paths);
            return;
        }
        var text = WindowsShellIconExtractor.TryExtractDroppedText(e.Data);
        if (text is not null)
        {
            TextDropped?.Invoke(text);
        }
    }

    private void SyncDropOverlayLayout()
    {
        Canvas.SetLeft(DropChargeOverlay, _portraitOffsetX);
        Canvas.SetTop(DropChargeOverlay, _portraitOffsetY);
        if (DropChargeOverlay.Visibility == Visibility.Visible)
        {
            UpdateDropChargeOverlay();
        }
    }

    private void UpdateDropChargeOverlay()
    {
        if (!_fileDropActive && _windowCatchProgress <= 0.0)
        {
            DropChargeOverlay.Visibility = Visibility.Collapsed;
            ChargeArcPath.Visibility = Visibility.Collapsed;
            ChargeArcPath.Data = null;
            return;
        }

        var width = _geometry?.LogicalSize.Width ?? (DropChargeOverlay.Width > 0 ? DropChargeOverlay.Width : 200.0);
        var height = _geometry?.LogicalSize.Height ?? (DropChargeOverlay.Height > 0 ? DropChargeOverlay.Height : 240.0);
        DropChargeOverlay.Width = width;
        DropChargeOverlay.Height = height;

        var radius = Math.Max(36.0, Math.Min(width, height) * 0.32);
        DropHalo.Width = radius * 2.0;
        DropHalo.Height = radius * 2.0;

        if (_fileDropActive)
        {
            DropHalo.Stroke = FileHaloStroke;
            DropHalo.Fill = FileHaloFill;
            DropChargeLabel.Text = "松手喂给玛修";
            ChargeArcPath.Visibility = Visibility.Collapsed;
            ChargeArcPath.Data = null;
        }
        else
        {
            var locked = _windowCatchProgress >= 0.999;
            DropHalo.Stroke = locked ? LockedHaloStroke : CatchHaloStroke;
            DropHalo.Fill = locked ? LockedHaloFill : CatchHaloFill;
            var appText = string.IsNullOrWhiteSpace(_windowCatchApp) ? "窗口" : _windowCatchApp;
            DropChargeLabel.Text = locked ? $"已接住 · {appText}" : $"接住 · {appText}";
            ChargeArcPath.Stroke = locked ? LockedHaloStroke : CatchArcStroke;

            var cx = width / 2.0;
            var cy = height / 2.0;
            if (locked)
            {
                ChargeArcPath.Data = new EllipseGeometry(new Point(cx, cy), radius, radius);
            }
            else
            {
                const double startAngle = -Math.PI / 2.0;
                var endAngle = startAngle + (_windowCatchProgress * Math.PI * 2.0);
                var startPt = new Point(cx + radius * Math.Cos(startAngle), cy + radius * Math.Sin(startAngle));
                var endPt = new Point(cx + radius * Math.Cos(endAngle), cy + radius * Math.Sin(endAngle));
                var figure = new PathFigure(
                    startPt,
                    [new ArcSegment(endPt, new Size(radius, radius), 0, _windowCatchProgress > 0.5, SweepDirection.Clockwise, true)],
                    false);
                ChargeArcPath.Data = new PathGeometry([figure]);
            }
            ChargeArcPath.Visibility = Visibility.Visible;
        }

        DropChargeOverlay.Visibility = Visibility.Visible;
    }

    private static SolidColorBrush CreateFrozenBrush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
