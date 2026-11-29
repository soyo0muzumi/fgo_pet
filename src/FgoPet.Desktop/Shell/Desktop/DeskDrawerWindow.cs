using System.Windows;
using FgoPet.Core.Geometry;

namespace FgoPet.App.Windowing;

public sealed class DeskDrawerWindow(FrameworkElement view) : TransparentPropWindow(view)
{
    private DeviceRect? placement;

    public bool TryDock(DeviceRect workArea, Dpi2 dpi, double widthDip, double heightDip,
        double preferredTopDip, bool alignRight, IReadOnlyList<DeviceRect> occupied)
    {
        VerifyAccess();
        if (!double.IsFinite(dpi.X) || dpi.X <= 0 || !double.IsFinite(dpi.Y) || dpi.Y <= 0 ||
            !double.IsFinite(widthDip) || widthDip <= 0 || !double.IsFinite(heightDip) || heightDip <= 0 ||
            !double.IsFinite(preferredTopDip) || workArea.Width < 1 || workArea.Height < 1)
            return false;
        int width = (int)Math.Clamp(Math.Ceiling(widthDip * dpi.X), 1, workArea.Width);
        int height = (int)Math.Clamp(Math.Ceiling(heightDip * dpi.Y), 1, workArea.Height);
        int x = alignRight ? workArea.Right - width : workArea.Left;
        var preferredTop = workArea.Top + preferredTopDip * dpi.Y;
        var obstacles = occupied.Where(bounds => bounds.Width > 0 && bounds.Height > 0 &&
            bounds.Left < x + width && bounds.Right > x).ToArray();
        int start = (int)Math.Clamp(Math.Round(preferredTop), workArea.Top, workArea.Bottom - height);
        var candidates = new List<int> { start, workArea.Top, workArea.Bottom - height };
        foreach (var obstacle in obstacles)
        {
            if (obstacle.Bottom <= workArea.Bottom - height) candidates.Add(obstacle.Bottom);
            if (obstacle.Top >= workArea.Top + height) candidates.Add(obstacle.Top - height);
        }
        var top = candidates.Where(candidate => candidate >= workArea.Top && candidate <= workArea.Bottom - height &&
                obstacles.All(obstacle => candidate + height <= obstacle.Top || candidate >= obstacle.Bottom))
            .OrderBy(candidate => Math.Abs((long)candidate - start)).Select(candidate => (int?)candidate).FirstOrDefault();
        if (top is null) return false;

        placement = new(x, top.Value, width, height);
        Left = x / dpi.X;
        Top = top.Value / dpi.Y;
        Width = width / dpi.X;
        Height = height / dpi.Y;
        TransientSurfacePlacement.ApplyNativeBounds(this, placement.Value);
        return true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (placement is { } bounds) TransientSurfacePlacement.ApplyNativeBounds(this, bounds);
    }
}
