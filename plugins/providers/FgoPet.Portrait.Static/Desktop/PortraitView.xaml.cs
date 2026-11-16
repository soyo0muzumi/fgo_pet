using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using FgoPet.Core.Geometry;

namespace FgoPet.App.Portraits;

/// <summary>
/// Stable two-layer layered portrait: one fixed body image and one replaceable
/// expression overlay placed on the shared logical geometry.
/// </summary>
public partial class PortraitView : UserControl
{
    private PortraitSnapshot? _snapshot;

    public PortraitView() => InitializeComponent();

    internal BitmapSource? BodySourceForTest => BodyImage.Source as BitmapSource;

    internal BitmapSource? ExpressionSourceForTest => ExpressionImage.Source as BitmapSource;

    internal double OverlayLeftForTest => Canvas.GetLeft(ExpressionImage);

    internal double OverlayTopForTest => Canvas.GetTop(ExpressionImage);

    internal double OverlayWidthForTest => ExpressionImage.Width;

    internal double OverlayHeightForTest => ExpressionImage.Height;

    public void Load(PortraitSnapshot snapshot, PortraitGeometry geometry)
    {
        _snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        ArgumentNullException.ThrowIfNull(geometry);

        BodyImage.Source = snapshot.Body;
        PreviousExpressionImage.Source = null;
        PreviousExpressionImage.BeginAnimation(OpacityProperty, null);
        PreviousExpressionImage.Opacity = 0;
        ExpressionImage.BeginAnimation(OpacityProperty, null);
        ExpressionImage.Opacity = 1;
        ExpressionImage.Source = snapshot.Images[snapshot.DefaultExpressionId];

        Root.Width = geometry.LogicalSize.Width;
        Root.Height = geometry.LogicalSize.Height;
        Place(BodyImage, geometry.BodyLogicalRect);
        Place(PreviousExpressionImage, geometry.OverlayLogicalRect);
        Place(ExpressionImage, geometry.OverlayLogicalRect);
    }

    public void SetExpression(string assetId)
    {
        var snapshot = _snapshot ?? throw new InvalidOperationException("Load must be called before SetExpression.");
        if (assetId == snapshot.BodyId || !snapshot.Images.TryGetValue(assetId, out var image))
        {
            throw new ArgumentException($"未知的表情素材 ID: {assetId}", nameof(assetId));
        }

        var previous = ExpressionImage.Source;
        // Replace only the overlay source; the body visual and outer size stay fixed.
        ExpressionImage.Source = image;

        if (IsLoaded && previous is not null && !ReferenceEquals(previous, image))
        {
            PreviousExpressionImage.Source = previous;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var duration = new Duration(TimeSpan.FromMilliseconds(180));
            PreviousExpressionImage.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(1.0, 0.0, duration) { EasingFunction = ease });
            ExpressionImage.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0.0, 1.0, duration) { EasingFunction = ease });
        }
    }

    private void OnPortraitMouseEnter(object sender, MouseEventArgs e)
    {
        if (!IsLoaded) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(220));
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(1.015, duration) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(1.015, duration) { EasingFunction = ease });
        RootTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(-2.0, duration) { EasingFunction = ease });
    }

    private void OnPortraitMouseLeave(object sender, MouseEventArgs e)
    {
        if (!IsLoaded) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = new Duration(TimeSpan.FromMilliseconds(260));
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, duration) { EasingFunction = ease });
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, duration) { EasingFunction = ease });
        RootTranslate.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(0.0, duration) { EasingFunction = ease });
    }

    private void OnPortraitMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsLoaded) return;
        var scaleXAnim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(240) };
        scaleXAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.024, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(75)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        scaleXAnim.KeyFrames.Add(new EasingDoubleKeyFrame(IsMouseOver ? 1.015 : 1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }));

        var scaleYAnim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(240) };
        scaleYAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.976, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(75)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        scaleYAnim.KeyFrames.Add(new EasingDoubleKeyFrame(IsMouseOver ? 1.015 : 1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }));

        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, scaleXAnim);
        RootScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, scaleYAnim);
    }

    private static void Place(FrameworkElement element, LogicalRect rectangle)
    {
        Canvas.SetLeft(element, rectangle.X);
        Canvas.SetTop(element, rectangle.Y);
        element.Width = rectangle.Width;
        element.Height = rectangle.Height;
    }
}