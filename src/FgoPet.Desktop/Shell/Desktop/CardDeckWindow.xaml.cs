using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FgoPet.Core.Geometry;
using FgoPet.UiSdk;

namespace FgoPet.App.CardDeck;

/// <summary>Transparent, click-through WebView2 deck window anchored over the lower portrait torso.</summary>
public partial class CardDeckWindow : Window
{
    public const double DefaultWidthDip = 540;
    public const double DefaultHeightDip = 300;
    public const double ExpandedPropHeightDip = 348;

    private const int WmNcHitTest = 0x0084;
    private const int WmDpiChanged = 0x02E0;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;
    private const int WmCaptureChanged = 0x0215;
    private const int VkLButton = 0x01;
    private static readonly IntPtr HtTransparent = new(-1);
    private static readonly IntPtr HtClient = new(1);

    private HwndSource? _source;
    private IReadOnlyList<CardDeckHitRect> _hitRegions = Array.Empty<CardDeckHitRect>();
    private CardDeckMode _mode = CardDeckMode.IdlePeek;
    private string _side = "center";
    private Dpi2 _dpi = new(1.0, 1.0);
    private WebView2SurfaceHost? _surface;
    private bool _pointerDragActive;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    public CardDeckWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        PreviewMouseLeftButtonDown += OnWindowPreviewMouseLeftButtonDown;
        PreviewMouseLeftButtonUp += OnWindowPreviewMouseLeftButtonUp;
        LostMouseCapture += OnWindowLostMouseCapture;
        Deactivated += OnWindowDeactivated;
        IsVisibleChanged += OnWindowIsVisibleChanged;
        PreviewDragEnter += OnWindowPreviewDragOver;
        PreviewDragOver += OnWindowPreviewDragOver;
        PreviewDragLeave += OnWindowPreviewDragLeave;
        PreviewDrop += OnWindowPreviewDrop;
        Closed += OnWindowClosed;
    }

    public event Action? EscapePressed;
    public event Action<IReadOnlyList<string>>? FilesDropped;
    public event Action<string>? TextDropped;
    public event Action<bool>? FileDragHoverChanged;

    public Dpi2 CurrentDpi => _dpi;

    public void AttachSurface(WebView2SurfaceHost surface)
    {
        ArgumentNullException.ThrowIfNull(surface);
        if (ReferenceEquals(_surface, surface)) return;
        DetachSurface();
        _surface = surface;
        SurfaceHost.Children.Add(surface);
    }

    public void UpdateHitState(CardDeckMode mode, string side, IReadOnlyList<CardDeckHitRect> regions)
    {
        _mode = mode;
        _side = NormalizeSide(side);
        _hitRegions = regions ?? Array.Empty<CardDeckHitRect>();
    }

    public void ApplyStateMeta(CardDeckMode mode, string side)
    {
        _mode = mode;
        _side = NormalizeSide(side);
        if (mode == CardDeckMode.IdlePeek) EndPointerDrag();
    }

    internal bool TryRequestCollapse()
    {
        if (_surface is not { State: WebSurfaceState.Ready }) return false;
        _surface.PostEvent(new { type = "deck.collapseRequested" });
        return true;
    }

    private static string NormalizeSide(string side) => side switch
    {
        "left" => "left",
        "right" => "right",
        _ => "center",
    };

    internal static bool IsPointInHitRegion(
        Point logicalPoint,
        IReadOnlyList<CardDeckHitRect> regions,
        CardDeckMode mode,
        string side,
        double windowWidth,
        double windowHeight,
        bool pointerDragActive = false)
    {
        if (pointerDragActive)
        {
            return logicalPoint.X >= 0 && logicalPoint.X <= windowWidth
                && logicalPoint.Y >= 0 && logicalPoint.Y <= windowHeight;
        }

        const double tolerance = 4.0;
        if (regions.Count > 0)
        {
            foreach (var r in regions)
            {
                if (logicalPoint.X >= r.X - tolerance && logicalPoint.X <= r.X + r.Width + tolerance
                    && logicalPoint.Y >= r.Y - tolerance && logicalPoint.Y <= r.Y + r.Height + tolerance)
                {
                    return true;
                }
            }
            return false;
        }

        // Safe fallback region before WebView2 finishes its first layout pass
        return mode switch
        {
            CardDeckMode.IdlePeek => false,
            CardDeckMode.Expanded => logicalPoint.X >= (windowWidth - 364) / 2 && logicalPoint.X <= (windowWidth + 364) / 2
                && logicalPoint.Y >= (windowHeight - 274) / 2 && logicalPoint.Y <= (windowHeight + 274) / 2,
            _ => logicalPoint.X >= (windowWidth - 192) / 2 && logicalPoint.X <= (windowWidth + 192) / 2
                && logicalPoint.Y >= (windowHeight - 258) / 2 && logicalPoint.Y <= (windowHeight + 258) / 2,
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _dpi = new Dpi2(dpi.DpiScaleX, dpi.DpiScaleY);
        var handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(OnWindowMessage);
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmLButtonDown:
                _pointerDragActive = true;
                break;

            case WmLButtonUp:
            case WmCaptureChanged:
                EndPointerDrag();
                break;

            case WmNcHitTest:
                if (_pointerDragActive && (GetAsyncKeyState(VkLButton) & 0x8000) == 0)
                {
                    EndPointerDrag();
                }
                var lParamValue = lParam.ToInt64();
                var screenPoint = new Point((short)(lParamValue & 0xFFFF), (short)((lParamValue >> 16) & 0xFFFF));
                var logical = PointFromScreen(screenPoint);
                handled = true;
                return IsPointInHitRegion(logical, _hitRegions, _mode, _side, Width, Height, _pointerDragActive)
                    ? HtClient
                    : HtTransparent;

            case WmDpiChanged:
                var value = wParam.ToInt64();
                _dpi = new Dpi2((short)(value & 0xFFFF) / 96.0, (short)((value >> 16) & 0xFFFF) / 96.0);
                break;
        }
        return IntPtr.Zero;
    }

    private void EndPointerDrag()
    {
        if (!_pointerDragActive) return;
        _pointerDragActive = false;
        _surface?.PostEvent(new { type = "deck.dragEnd" });
    }

    private void OnWindowPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => _pointerDragActive = true;

    private void OnWindowPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => EndPointerDrag();

    private void OnWindowLostMouseCapture(object sender, MouseEventArgs e) => EndPointerDrag();

    private void OnWindowDeactivated(object? sender, EventArgs e) => EndPointerDrag();

    private void OnWindowIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) EndPointerDrag();
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (!e.IsRepeat) EscapePressed?.Invoke();
    }

    private void OnWindowPreviewDragOver(object sender, DragEventArgs e)
    {
        if (!WindowsShellIconExtractor.HasDroppablePayload(e.Data)) return;
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
        FileDragHoverChanged?.Invoke(true);
    }

    private void OnWindowPreviewDragLeave(object sender, DragEventArgs e)
    {
        if (!WindowsShellIconExtractor.HasDroppablePayload(e.Data)) return;
        FileDragHoverChanged?.Invoke(false);
    }

    private void OnWindowPreviewDrop(object sender, DragEventArgs e)
    {
        if (!WindowsShellIconExtractor.HasDroppablePayload(e.Data)) return;
        e.Handled = true;
        FileDragHoverChanged?.Invoke(false);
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

    private void DetachSurface()
    {
        if (_surface is null) return;
        SurfaceHost.Children.Remove(_surface);
        _surface.Dispose();
        _surface = null;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _pointerDragActive = false;
        _source?.RemoveHook(OnWindowMessage);
        _source = null;
        SourceInitialized -= OnSourceInitialized;
        PreviewKeyDown -= OnWindowPreviewKeyDown;
        PreviewMouseLeftButtonDown -= OnWindowPreviewMouseLeftButtonDown;
        PreviewMouseLeftButtonUp -= OnWindowPreviewMouseLeftButtonUp;
        LostMouseCapture -= OnWindowLostMouseCapture;
        Deactivated -= OnWindowDeactivated;
        IsVisibleChanged -= OnWindowIsVisibleChanged;
        PreviewDragEnter -= OnWindowPreviewDragOver;
        PreviewDragOver -= OnWindowPreviewDragOver;
        PreviewDragLeave -= OnWindowPreviewDragLeave;
        PreviewDrop -= OnWindowPreviewDrop;
        Closed -= OnWindowClosed;
        DetachSurface();
    }
}
