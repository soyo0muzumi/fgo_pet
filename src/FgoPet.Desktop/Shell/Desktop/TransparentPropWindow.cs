using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using FgoPet.UiSdk;

namespace FgoPet.App.Windowing;

/// <summary>A native prop window whose input is limited to the current local document's hit regions.</summary>
public class TransparentPropWindow : Window
{
    private const int WmNcHitTest = 0x0084;
    private const int HitTransparent = -1;
    private const int HitClient = 1;
    private readonly FrameworkElement view;
    private HwndSource? hwnd;
    private Rect[] regions = [];

    public TransparentPropWindow(FrameworkElement view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (view is WebView2SurfaceHost { UsesTransparentComposition: false })
            throw new ArgumentException("The prop requires transparent WebView2 composition.", nameof(view));
        this.view = view;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        AllowsTransparency = true;
        ShowInTaskbar = false;
        Background = Brushes.Transparent;
        Content = view;
    }

    public bool IsClosed { get; private set; }

    public void UpdateHitRegions(IEnumerable<Rect> regionsInWindowDips)
    {
        VerifyAccess();
        ArgumentNullException.ThrowIfNull(regionsInWindowDips);
        var snapshot = regionsInWindowDips.Take(129).ToArray();
        if (snapshot.Length > 128 || snapshot.Any(region =>
                region.IsEmpty || region.Width <= 0 || region.Height <= 0 ||
                !double.IsFinite(region.X) || !double.IsFinite(region.Y) ||
                !double.IsFinite(region.Right) || !double.IsFinite(region.Bottom)))
        {
            regions = [];
            throw new ArgumentException("The prop hit regions are invalid.", nameof(regionsInWindowDips));
        }
        regions = snapshot;
    }

    internal bool HitTestLocal(Point point) =>
        point.X >= 0 && point.Y >= 0 && point.X < ActualWidth && point.Y < ActualHeight &&
        regions.Any(region => region.Contains(point));

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = PresentationSource.FromVisual(this) as HwndSource;
        hwnd?.AddHook(HitTestMessage);
    }

    private nint HitTestMessage(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != WmNcHitTest || hwnd is null || !IsVisible) return 0;
        long packed = lParam.ToInt64();
        var screen = new Point(unchecked((short)packed), unchecked((short)(packed >> 16)));
        handled = true;
        return HitTestLocal(PointFromScreen(screen)) ? HitClient : HitTransparent;
    }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        hwnd?.RemoveHook(HitTestMessage);
        hwnd = null;
        regions = [];
        if (view is IDisposable disposable) disposable.Dispose();
        base.OnClosed(e);
    }
}
