using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using FgoPet.Core.Geometry;

namespace FgoPet.App.CardDeck;

internal enum ScreenCapturePhase
{
    Idle,
    Selecting,
    AdjustableBox,
    Resizing,
    DraggingPhotoCard,
    Completed,
    Cancelled,
}

internal enum ScreenCaptureHandle
{
    None,
    Interior,
    NorthWest,
    North,
    NorthEast,
    East,
    SouthEast,
    South,
    SouthWest,
    West,
}

/// <summary>
/// Pure state machine for Spec §4.1 adjustable region capture and photo-card drag-to-feed.
/// </summary>
internal sealed class ScreenCaptureOverlayStateMachine
{
    public const double MinSelectionSize = 16.0;
    public const double CenterDragThreshold = 4.0;

    private readonly double _boundsWidth;
    private readonly double _boundsHeight;
    private Point _anchorPt;
    private Point _dragStartPt;
    private Rect _initialRect;
    private ScreenCaptureHandle _activeHandle;
    private bool _pendingCenterDrag;

    public ScreenCaptureOverlayStateMachine(double boundsWidth, double boundsHeight)
    {
        _boundsWidth = Math.Max(MinSelectionSize, boundsWidth);
        _boundsHeight = Math.Max(MinSelectionSize, boundsHeight);
    }

    public ScreenCapturePhase Phase { get; private set; } = ScreenCapturePhase.Idle;

    public Rect SelectionRect { get; private set; }

    public Point PhotoCardCenter { get; private set; }

    public bool IsOverPortraitTarget { get; private set; }

    public bool IsMaskVisible =>
        Phase is ScreenCapturePhase.Idle
            or ScreenCapturePhase.Selecting
            or ScreenCapturePhase.AdjustableBox
            or ScreenCapturePhase.Resizing;

    public ScreenCaptureHandle HitTestHandle(Point pt, double radius = 8.0)
    {
        if (Phase != ScreenCapturePhase.AdjustableBox || SelectionRect.IsEmpty)
        {
            return ScreenCaptureHandle.None;
        }

        var r = SelectionRect;
        if (Near(pt, r.TopLeft, radius)) return ScreenCaptureHandle.NorthWest;
        if (Near(pt, r.TopRight, radius)) return ScreenCaptureHandle.NorthEast;
        if (Near(pt, r.BottomRight, radius)) return ScreenCaptureHandle.SouthEast;
        if (Near(pt, r.BottomLeft, radius)) return ScreenCaptureHandle.SouthWest;

        var withinX = pt.X >= r.Left - radius && pt.X <= r.Right + radius;
        var withinY = pt.Y >= r.Top - radius && pt.Y <= r.Bottom + radius;

        if (withinX && Math.Abs(pt.Y - r.Top) <= radius) return ScreenCaptureHandle.North;
        if (withinX && Math.Abs(pt.Y - r.Bottom) <= radius) return ScreenCaptureHandle.South;
        if (withinY && Math.Abs(pt.X - r.Left) <= radius) return ScreenCaptureHandle.West;
        if (withinY && Math.Abs(pt.X - r.Right) <= radius) return ScreenCaptureHandle.East;

        return r.Contains(pt) ? ScreenCaptureHandle.Interior : ScreenCaptureHandle.None;
    }

    public void OnPointerDown(Point rawPt)
    {
        if (Phase is ScreenCapturePhase.Completed or ScreenCapturePhase.Cancelled)
        {
            return;
        }

        var pt = ClampPoint(rawPt);
        _pendingCenterDrag = false;
        IsOverPortraitTarget = false;

        if (Phase == ScreenCapturePhase.AdjustableBox)
        {
            var handle = HitTestHandle(pt);
            if (handle == ScreenCaptureHandle.Interior)
            {
                _pendingCenterDrag = true;
                _dragStartPt = pt;
                _initialRect = SelectionRect;
                return;
            }

            if (handle != ScreenCaptureHandle.None)
            {
                Phase = ScreenCapturePhase.Resizing;
                _activeHandle = handle;
                _dragStartPt = pt;
                _initialRect = SelectionRect;
                return;
            }
        }

        Phase = ScreenCapturePhase.Selecting;
        _anchorPt = pt;
        SelectionRect = new Rect(pt, pt);
    }

    public void OnPointerMove(Point rawPt, bool isOverPortrait = false)
    {
        var pt = ClampPoint(rawPt);
        switch (Phase)
        {
            case ScreenCapturePhase.Selecting:
                SelectionRect = NormalizeRect(_anchorPt, pt);
                break;

            case ScreenCapturePhase.AdjustableBox when _pendingCenterDrag:
                var dist = (pt - _dragStartPt).Length;
                if (dist >= CenterDragThreshold)
                {
                    _pendingCenterDrag = false;
                    Phase = ScreenCapturePhase.DraggingPhotoCard;
                    PhotoCardCenter = pt;
                    IsOverPortraitTarget = isOverPortrait;
                }
                break;

            case ScreenCapturePhase.Resizing:
                SelectionRect = ComputeResizedRect(_initialRect, _activeHandle, pt - _dragStartPt);
                break;

            case ScreenCapturePhase.DraggingPhotoCard:
                PhotoCardCenter = pt;
                IsOverPortraitTarget = isOverPortrait;
                break;
        }
    }

    public void OnPointerUp(Point rawPt, bool isOverPortrait = false)
    {
        var pt = ClampPoint(rawPt);
        switch (Phase)
        {
            case ScreenCapturePhase.Selecting:
                SelectionRect = NormalizeRect(_anchorPt, pt);
                if (SelectionRect.Width >= MinSelectionSize && SelectionRect.Height >= MinSelectionSize)
                {
                    Phase = ScreenCapturePhase.AdjustableBox;
                }
                else
                {
                    SelectionRect = Rect.Empty;
                    Phase = ScreenCapturePhase.Idle;
                }
                break;

            case ScreenCapturePhase.Resizing:
                SelectionRect = ComputeResizedRect(_initialRect, _activeHandle, pt - _dragStartPt);
                _activeHandle = ScreenCaptureHandle.None;
                Phase = ScreenCapturePhase.AdjustableBox;
                break;

            case ScreenCapturePhase.AdjustableBox:
                _pendingCenterDrag = false;
                break;

            case ScreenCapturePhase.DraggingPhotoCard:
                _pendingCenterDrag = false;
                if (isOverPortrait)
                {
                    IsOverPortraitTarget = true;
                    Phase = ScreenCapturePhase.Completed;
                }
                else
                {
                    IsOverPortraitTarget = false;
                    Phase = ScreenCapturePhase.AdjustableBox;
                }
                break;
        }
    }

    public void Cancel()
    {
        _pendingCenterDrag = false;
        IsOverPortraitTarget = false;
        Phase = ScreenCapturePhase.Cancelled;
    }

    private Point ClampPoint(Point pt) => new(
        Math.Clamp(pt.X, 0, _boundsWidth),
        Math.Clamp(pt.Y, 0, _boundsHeight));

    private static bool Near(Point a, Point b, double radius) =>
        Math.Abs(a.X - b.X) <= radius && Math.Abs(a.Y - b.Y) <= radius;

    private static Rect NormalizeRect(Point a, Point b) => new(
        Math.Min(a.X, b.X),
        Math.Min(a.Y, b.Y),
        Math.Abs(a.X - b.X),
        Math.Abs(a.Y - b.Y));

    private Rect ComputeResizedRect(Rect initial, ScreenCaptureHandle handle, Vector delta)
    {
        var left = initial.Left;
        var top = initial.Top;
        var right = initial.Right;
        var bottom = initial.Bottom;

        if (handle is ScreenCaptureHandle.NorthWest or ScreenCaptureHandle.West or ScreenCaptureHandle.SouthWest)
        {
            left = Math.Clamp(left + delta.X, 0, right - MinSelectionSize);
        }
        if (handle is ScreenCaptureHandle.NorthEast or ScreenCaptureHandle.East or ScreenCaptureHandle.SouthEast)
        {
            right = Math.Clamp(right + delta.X, left + MinSelectionSize, _boundsWidth);
        }
        if (handle is ScreenCaptureHandle.NorthWest or ScreenCaptureHandle.North or ScreenCaptureHandle.NorthEast)
        {
            top = Math.Clamp(top + delta.Y, 0, bottom - MinSelectionSize);
        }
        if (handle is ScreenCaptureHandle.SouthWest or ScreenCaptureHandle.South or ScreenCaptureHandle.SouthEast)
        {
            bottom = Math.Clamp(bottom + delta.Y, top + MinSelectionSize, _boundsHeight);
        }

        return new Rect(new Point(left, top), new Point(right, bottom));
    }
}

/// <summary>
/// Full-virtual-screen overlay for adjustable screenshot selection and photo-card drag-to-portrait feeding.
/// </summary>
internal sealed class CardDeckScreenCaptureOverlay : Window
{
    private readonly Func<DeviceRect?> _getPortraitBounds;
    private readonly Action<bool> _onPortraitHoverChanged;
    private readonly Action<DeviceRect> _onRegionCommitted;
    private readonly ScreenCaptureOverlayStateMachine _state;

    private readonly Canvas _canvas;
    private readonly Path _maskPath;
    private readonly Border _selectionFrame;
    private readonly Border _hintPill;
    private readonly TextBlock _hintText;
    private readonly Border _photoCard;
    private readonly TextBlock _photoCardLabel;

    public CardDeckScreenCaptureOverlay(
        Func<DeviceRect?> getPortraitBounds,
        Action<bool> onPortraitHoverChanged,
        Action<DeviceRect> onRegionCommitted)
    {
        _getPortraitBounds = getPortraitBounds ?? throw new ArgumentNullException(nameof(getPortraitBounds));
        _onPortraitHoverChanged = onPortraitHoverChanged ?? throw new ArgumentNullException(nameof(onPortraitHoverChanged));
        _onRegionCommitted = onRegionCommitted ?? throw new ArgumentNullException(nameof(onRegionCommitted));

        var vLeft = SystemParameters.VirtualScreenLeft;
        var vTop = SystemParameters.VirtualScreenTop;
        var vWidth = Math.Max(320, SystemParameters.VirtualScreenWidth);
        var vHeight = Math.Max(240, SystemParameters.VirtualScreenHeight);

        Left = vLeft;
        Top = vTop;
        Width = vWidth;
        Height = vHeight;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;

        _state = new ScreenCaptureOverlayStateMachine(vWidth, vHeight);

        _canvas = new Canvas
        {
            Width = vWidth,
            Height = vHeight,
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
        };

        _maskPath = new Path
        {
            Fill = new SolidColorBrush(Color.FromArgb(108, 10, 14, 24)),
            IsHitTestVisible = false,
        };

        _selectionFrame = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(141, 123, 255)),
            BorderThickness = new Thickness(2),
            Background = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        _hintText = new TextBlock
        {
            Text = "拖拽框选截图区域 · Esc 取消",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
        };

        _hintPill = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(220, 20, 24, 38)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(120, 141, 123, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(12, 5, 12, 5),
            Child = _hintText,
            IsHitTestVisible = false,
        };

        _photoCardLabel = new TextBlock
        {
            Text = "松手喂给玛修",
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _photoCard = new Border
        {
            Width = 148,
            Height = 96,
            CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.FromArgb(230, 32, 38, 62)),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(2),
            Child = _photoCardLabel,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        _canvas.Children.Add(_maskPath);
        _canvas.Children.Add(_selectionFrame);
        _canvas.Children.Add(_hintPill);
        _canvas.Children.Add(_photoCard);
        Content = _canvas;

        PreviewKeyDown += OnOverlayKeyDown;
        MouseLeftButtonDown += OnOverlayMouseLeftButtonDown;
        MouseMove += OnOverlayMouseMove;
        MouseLeftButtonUp += OnOverlayMouseLeftButtonUp;
        MouseRightButtonUp += (_, _) => CancelAndClose();
        Closed += (_, _) => _onPortraitHoverChanged(false);

        UpdateVisuals();
    }

    private void OnOverlayKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CancelAndClose();
    }

    private void OnOverlayMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(_canvas);
        _state.OnPointerDown(pt);
        CaptureMouse();
        UpdateVisuals();
    }

    private void OnOverlayMouseMove(object sender, MouseEventArgs e)
    {
        var pt = e.GetPosition(_canvas);
        var overPortrait = IsPointOverPortrait(pt);
        _state.OnPointerMove(pt, overPortrait);

        if (_state.Phase == ScreenCapturePhase.AdjustableBox)
        {
            Cursor = _state.HitTestHandle(pt) switch
            {
                ScreenCaptureHandle.NorthWest or ScreenCaptureHandle.SouthEast => Cursors.SizeNWSE,
                ScreenCaptureHandle.NorthEast or ScreenCaptureHandle.SouthWest => Cursors.SizeNESW,
                ScreenCaptureHandle.North or ScreenCaptureHandle.South => Cursors.SizeNS,
                ScreenCaptureHandle.East or ScreenCaptureHandle.West => Cursors.SizeWE,
                ScreenCaptureHandle.Interior => Cursors.SizeAll,
                _ => Cursors.Cross,
            };
        }
        else if (_state.Phase == ScreenCapturePhase.DraggingPhotoCard)
        {
            Cursor = Cursors.Hand;
            _onPortraitHoverChanged(overPortrait);
        }

        UpdateVisuals();
    }

    private void OnOverlayMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var pt = e.GetPosition(_canvas);
        var overPortrait = IsPointOverPortrait(pt);
        ReleaseMouseCapture();
        _state.OnPointerUp(pt, overPortrait);

        if (_state.Phase == ScreenCapturePhase.Completed)
        {
            _onPortraitHoverChanged(false);
            var rect = _state.SelectionRect;
            var topLeftPx = PointToScreen(rect.TopLeft);
            var bottomRightPx = PointToScreen(rect.BottomRight);
            var deviceRect = new DeviceRect(
                (int)Math.Round(topLeftPx.X),
                (int)Math.Round(topLeftPx.Y),
                Math.Max(16, (int)Math.Round(bottomRightPx.X - topLeftPx.X)),
                Math.Max(16, (int)Math.Round(bottomRightPx.Y - topLeftPx.Y)));

            Hide();
            Close();
            _onRegionCommitted(deviceRect);
            return;
        }

        _onPortraitHoverChanged(false);
        UpdateVisuals();
    }

    private void CancelAndClose()
    {
        _state.Cancel();
        _onPortraitHoverChanged(false);
        Close();
    }

    private bool IsPointOverPortrait(Point canvasPoint)
    {
        if (_getPortraitBounds() is not { } bounds) return false;
        var screenPt = PointToScreen(canvasPoint);
        const int pad = 32;
        return screenPt.X >= bounds.Left - pad
            && screenPt.X <= bounds.Right + pad
            && screenPt.Y >= bounds.Top - pad
            && screenPt.Y <= bounds.Bottom + pad;
    }

    private void UpdateVisuals()
    {
        var fullGeom = new RectangleGeometry(new Rect(0, 0, Width, Height));
        if (_state.IsMaskVisible)
        {
            _maskPath.Visibility = Visibility.Visible;
            if (_state.SelectionRect.IsEmpty || _state.SelectionRect.Width < 2 || _state.SelectionRect.Height < 2)
            {
                _maskPath.Data = fullGeom;
                _selectionFrame.Visibility = Visibility.Collapsed;
                _hintText.Text = "拖拽框选截图区域 · Esc 取消";
                Canvas.SetLeft(_hintPill, Math.Max(20, (Width - 220) / 2));
                Canvas.SetTop(_hintPill, 32);
            }
            else
            {
                var r = _state.SelectionRect;
                _maskPath.Data = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    fullGeom,
                    new RectangleGeometry(r));
                _selectionFrame.Width = r.Width;
                _selectionFrame.Height = r.Height;
                Canvas.SetLeft(_selectionFrame, r.Left);
                Canvas.SetTop(_selectionFrame, r.Top);
                _selectionFrame.Visibility = Visibility.Visible;

                _hintText.Text = _state.Phase == ScreenCapturePhase.AdjustableBox
                    ? $"拖动边缘微调 ({(int)r.Width}×{(int)r.Height}) · 按住中心拖给玛修 · Esc 取消"
                    : $"{(int)r.Width} × {(int)r.Height}";
                Canvas.SetLeft(_hintPill, Math.Clamp(r.Left, 12, Math.Max(12, Width - 340)));
                Canvas.SetTop(_hintPill, r.Bottom + 10 <= Height - 44 ? r.Bottom + 10 : Math.Max(12, r.Top - 36));
            }
            _hintPill.Visibility = Visibility.Visible;
            _photoCard.Visibility = Visibility.Collapsed;
        }
        else if (_state.Phase == ScreenCapturePhase.DraggingPhotoCard)
        {
            // Hide full-screen dim mask so Mash is completely visible while dragging the photo card
            _maskPath.Visibility = Visibility.Collapsed;
            _selectionFrame.Visibility = Visibility.Collapsed;
            _hintPill.Visibility = Visibility.Collapsed;

            _photoCardLabel.Text = _state.IsOverPortraitTarget ? "✨ 松手即刻喂给玛修" : "📸 拖到玛修身上松手";
            _photoCard.BorderBrush = _state.IsOverPortraitTarget
                ? new SolidColorBrush(Color.FromRgb(69, 209, 164))
                : Brushes.White;
            Canvas.SetLeft(_photoCard, _state.PhotoCardCenter.X - _photoCard.Width / 2);
            Canvas.SetTop(_photoCard, _state.PhotoCardCenter.Y - _photoCard.Height / 2);
            _photoCard.Visibility = Visibility.Visible;
        }
    }
}
