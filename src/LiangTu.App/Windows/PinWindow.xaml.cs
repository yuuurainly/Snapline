using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangTu.App.Infrastructure;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class PinWindow : Window
{
    /// <summary>
    /// 四周透明阴影边距 14*2=28 + 等距窄白框 (Padding 8 + Border 1)*2=18，合计 46 DIP。
    /// 保证任何宽高比图片四周都是严格等距 8px 窄白框，零多余死白。
    /// </summary>
    public const double OuterShadowMargin = 14;
    public const double PaperBorderAndPadding = 9;
    public const double FrameChromeSize = (OuterShadowMargin + PaperBorderAndPadding) * 2;

    private readonly DispatcherTimer _saveTimer;
    private readonly DateTimeOffset _createdAt;
    private readonly bool _showReturnToRope;
    private readonly Rect? _detachOriginPixels;
    private readonly double _sourceRopeTiltDegrees;
    private double _imageAspectRatio = 1d;
    private bool _savingEnabled;
    private bool _dragging;
    private bool _resizing;
    private bool _returning;
    private (int X, int Y) _dragStartCursor;
    private Point _dragStartWindow;
    private (int X, int Y) _resizeStartCursor;
    private double _resizeStartPhotoWidth;

    public PinWindow(
        Guid pinId,
        Guid? imageId,
        BitmapSource image,
        PinInstanceState? restoredState = null,
        bool showReturnToRope = false,
        double sourceTiltDegrees = 0,
        Rect? detachOriginScreenPixels = null)
    {
        Id = pinId;
        ImageId = imageId;
        Picture = image;
        _showReturnToRope = showReturnToRope;
        _sourceRopeTiltDegrees = sourceTiltDegrees;
        _detachOriginPixels = detachOriginScreenPixels;
        _imageAspectRatio = ComputeAspectRatio(image);
        _createdAt = restoredState?.CreatedAt ?? DateTimeOffset.UtcNow;

        InitializeComponent();
        PinImage.Source = image;
        // 桌面停留角度最终恒为 0°；若从绳上取下则先置为绳上倾角，在 Loaded 时 220ms 平滑归正到 0°。
        PaperTilt.Angle = detachOriginScreenPixels.HasValue ? sourceTiltDegrees : 0;
        ReturnPinButton.Visibility = showReturnToRope
            ? Visibility.Visible
            : Visibility.Collapsed;

        var (defaultWidth, defaultHeight) = ComputeTightWindowSize(image.PixelWidth, image.PixelHeight, maxPhotoWidth: 540, maxPhotoHeight: 420);
        if (restoredState is not null)
        {
            // 对旧版不等比缓存尺寸按当前原图比例自动收紧修正，彻底消除历史贴图上下死白
            var targetPhotoW = Math.Max(96, restoredState.Width - FrameChromeSize);
            Width = targetPhotoW + FrameChromeSize;
            Height = Math.Round(targetPhotoW / _imageAspectRatio) + FrameChromeSize;
            Left = restoredState.X;
            Top = restoredState.Y;
        }
        else
        {
            Width = defaultWidth;
            Height = defaultHeight;
        }

        Opacity = restoredState?.Opacity ?? 1;
        Topmost = restoredState?.IsTopmost ?? true;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            PinStateChanged?.Invoke(this, EventArgs.Empty);
        };
        LocationChanged += (_, _) => ScheduleSave();
        SizeChanged += (_, _) => ScheduleSave();
        Loaded += OnPinLoaded;
        Closing += (_, _) => CaptureReturnBounds();
        Closed += (_, _) => _saveTimer.Stop();
    }

    public event EventHandler? PinStateChanged;

    public event EventHandler? ReturnToRopeRequested;

    public Guid Id { get; }

    public Guid? ImageId { get; }

    public BitmapSource Picture { get; private set; }

    public bool IsReturningToRope => _returning;

    /// <summary>
    /// 关闭前记录的桌面相框屏幕物理像素矩形（供原位返回动画作为起点）。
    /// </summary>
    public Rect ReturnBounds { get; private set; }

    public PinInstanceState State => new(
        Id,
        ImageId,
        Left,
        Top,
        Width,
        Height,
        Opacity,
        Topmost,
        _createdAt);

    public static (double WindowWidth, double WindowHeight) ComputeTightWindowSize(
        int pixelWidth,
        int pixelHeight,
        double maxPhotoWidth = 540,
        double maxPhotoHeight = 420,
        double minShortEdge = 110)
    {
        var pw = Math.Max(1, pixelWidth);
        var ph = Math.Max(1, pixelHeight);
        var aspect = (double)pw / ph;

        var naturalW = pw / 1.45;
        var naturalH = ph / 1.45;
        var downScale = Math.Min(1d, Math.Min(maxPhotoWidth / naturalW, maxPhotoHeight / naturalH));
        var photoW = naturalW * downScale;
        var photoH = naturalH * downScale;

        var shortEdge = Math.Min(photoW, photoH);
        if (shortEdge < minShortEdge)
        {
            var upScale = minShortEdge / Math.Max(1, shortEdge);
            if (photoW * upScale <= maxPhotoWidth * 1.25 && photoH * upScale <= maxPhotoHeight * 1.25)
            {
                photoW *= upScale;
                photoH = photoW / aspect;
            }
        }

        photoW = Math.Max(88, Math.Round(photoW));
        photoH = Math.Max(64, Math.Round(photoW / aspect));
        return (photoW + FrameChromeSize, photoH + FrameChromeSize);
    }

    public void UpdateImage(BitmapSource image)
    {
        Picture = image;
        _imageAspectRatio = ComputeAspectRatio(image);
        PinImage.Source = image;
        var photoW = Math.Max(88, Width - FrameChromeSize);
        Height = Math.Round(photoW / _imageAspectRatio) + FrameChromeSize;
        UpdatePhotoClip();
        UpdateStatus();
    }

    public void UpdateStatus()
    {
        TopmostMenuItem.IsChecked = Topmost;
        PinStatusText.Text = _showReturnToRope
            ? $"已取下 · {Math.Round(Opacity * 100)}%"
            : $"贴图 · {Math.Round(Opacity * 100)}%";
    }

    private static double ComputeAspectRatio(BitmapSource image)
    {
        var pw = Math.Max(1, image.PixelWidth);
        var ph = Math.Max(1, image.PixelHeight);
        return (double)pw / ph;
    }

    private void OnPinLoaded(object sender, RoutedEventArgs e)
    {
        UpdatePhotoClip();
        UpdateStatus();

        if (_detachOriginPixels is { Width: > 2, Height: > 2 } originPx && SystemParameters.ClientAreaAnimation)
        {
            PlayDetachExpandAndLevelAnimation(originPx);
        }
        else
        {
            PaperTilt.Angle = 0;
            _savingEnabled = true;
            CaptureReturnBounds();
            if (IsMouseOver)
            {
                AnimateChromeHover(visible: true);
            }
        }
    }

    /// <summary>
    /// 从晾衣绳卡位（或拖拽释放瞬间幽灵卡）平滑展开至桌面尺寸与位置，
    /// 同时在 220ms 内将旋转角平滑归零为 0°（水平）。
    /// </summary>
    private void PlayDetachExpandAndLevelAnimation(Rect originScreenPixels)
    {
        var targetLeft = Left;
        var targetTop = Top;
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1d;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1d;

        var originWidthDip = originScreenPixels.Width / scaleX;
        var originHeightDip = originScreenPixels.Height / scaleY;
        var originCenterXDip = (originScreenPixels.X / scaleX) + (originWidthDip / 2);
        var originCenterYDip = (originScreenPixels.Y / scaleY) + (originHeightDip / 2);

        var targetFrameWidth = Math.Max(40, Width - (OuterShadowMargin * 2));
        var targetFrameHeight = Math.Max(40, Height - (OuterShadowMargin * 2));
        var startScale = Math.Clamp(
            Math.Min(originWidthDip / targetFrameWidth, originHeightDip / targetFrameHeight),
            0.28,
            1.0);

        var startLeft = originCenterXDip - (Width / 2);
        var startTop = originCenterYDip - (Height / 2);

        var posDuration = TimeSpan.FromMilliseconds(240);
        var tiltDuration = TimeSpan.FromMilliseconds(220);
        var posEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        Left = startLeft;
        Top = startTop;
        PaperScale.ScaleX = startScale;
        PaperScale.ScaleY = startScale;
        PaperTilt.Angle = _sourceRopeTiltDegrees;

        var leftAnim = new DoubleAnimation(startLeft, targetLeft, posDuration) { EasingFunction = posEase };
        var topAnim = new DoubleAnimation(startTop, targetTop, posDuration) { EasingFunction = posEase };
        leftAnim.Completed += (_, _) =>
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            Left = targetLeft;
            Top = targetTop;
            _savingEnabled = true;
            CaptureReturnBounds();
            ScheduleSave();
            if (IsMouseOver)
            {
                AnimateChromeHover(visible: true);
            }
        };

        BeginAnimation(LeftProperty, leftAnim);
        BeginAnimation(TopProperty, topAnim);
        PaperScale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(startScale, 1.0, posDuration) { EasingFunction = posEase });
        PaperScale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(startScale, 1.0, posDuration) { EasingFunction = posEase });

        var tiltAnim = new DoubleAnimation(_sourceRopeTiltDegrees, 0.0, tiltDuration) { EasingFunction = posEase };
        tiltAnim.Completed += (_, _) =>
        {
            PaperTilt.BeginAnimation(RotateTransform.AngleProperty, null);
            PaperTilt.Angle = 0;
        };
        PaperTilt.BeginAnimation(RotateTransform.AngleProperty, tiltAnim);
    }

    private void PhotoViewport_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdatePhotoClip();
    }

    private void UpdatePhotoClip()
    {
        if (PhotoViewport.ActualWidth <= 0 || PhotoViewport.ActualHeight <= 0)
        {
            return;
        }

        PhotoViewport.Clip = new RectangleGeometry(
            new Rect(0, 0, PhotoViewport.ActualWidth, PhotoViewport.ActualHeight),
            6,
            6);
    }

    private void CaptureReturnBounds()
    {
        if (!IsLoaded || PresentationSource.FromVisual(PaperFrame) is null || PaperFrame.ActualWidth <= 0)
        {
            return;
        }

        var topLeft = PaperFrame.PointToScreen(new Point(0, 0));
        var bottomRight = PaperFrame.PointToScreen(new Point(PaperFrame.ActualWidth, PaperFrame.ActualHeight));
        ReturnBounds = new Rect(topLeft, bottomRight);
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        AnimateChromeHover(visible: true);
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_dragging && !_resizing)
        {
            AnimateChromeHover(visible: false);
        }
    }

    private void AnimateChromeHover(bool visible)
    {
        var target = visible ? 1d : 0d;
        var statusTarget = visible && Opacity < 0.995 ? 1d : 0d;
        ClosePinButton.IsHitTestVisible = visible;
        if (_showReturnToRope)
        {
            ReturnPinButton.IsHitTestVisible = visible;
        }

        if (!SystemParameters.ClientAreaAnimation)
        {
            ClosePinButton.Opacity = target;
            if (_showReturnToRope)
            {
                ReturnPinButton.Opacity = target;
            }

            StatusBadge.Opacity = statusTarget;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(140);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ClosePinButton.BeginAnimation(OpacityProperty, new DoubleAnimation(target, duration) { EasingFunction = ease });
        if (_showReturnToRope)
        {
            ReturnPinButton.BeginAnimation(OpacityProperty, new DoubleAnimation(target, duration) { EasingFunction = ease });
        }

        StatusBadge.BeginAnimation(OpacityProperty, new DoubleAnimation(statusTarget, duration) { EasingFunction = ease });
    }

    private void PaperFrame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || _returning || _resizing)
        {
            return;
        }

        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        _dragging = true;
        _dragStartCursor = ScreenGeometry.GetCursorPosition();
        _dragStartWindow = new Point(Left, Top);
        AnimateDragLift(lifted: true);
        PaperFrame.CaptureMouse();
        e.Handled = true;
    }

    private void PaperFrame_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var cursor = ScreenGeometry.GetCursorPosition();
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1d;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1d;
        Left = _dragStartWindow.X + ((cursor.X - _dragStartCursor.X) / scaleX);
        Top = _dragStartWindow.Y + ((cursor.Y - _dragStartCursor.Y) / scaleY);
    }

    private void PaperFrame_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        PaperFrame.ReleaseMouseCapture();
        AnimateDragLift(lifted: false);
        CaptureReturnBounds();
        if (!IsMouseOver)
        {
            AnimateChromeHover(visible: false);
        }

        e.Handled = true;
    }

    private void PaperFrame_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            AnimateDragLift(lifted: false);
        }
    }

    private void ResizeHotSpot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || _returning)
        {
            return;
        }

        _resizing = true;
        _resizeStartCursor = ScreenGeometry.GetCursorPosition();
        _resizeStartPhotoWidth = Math.Max(88, Width - FrameChromeSize);
        ResizeHotSpot.CaptureMouse();
        e.Handled = true;
    }

    private void ResizeHotSpot_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_resizing)
        {
            return;
        }

        var cursor = ScreenGeometry.GetCursorPosition();
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1d;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1d;
        var dx = (cursor.X - _resizeStartCursor.X) / scaleX;
        var dy = (cursor.Y - _resizeStartCursor.Y) / scaleY;
        var delta = (dx + (dy * _imageAspectRatio)) * 0.5;

        var nextPhotoWidth = Math.Clamp(_resizeStartPhotoWidth + delta, 96, 1280);
        var nextPhotoHeight = Math.Round(nextPhotoWidth / _imageAspectRatio);
        if (nextPhotoHeight < 64)
        {
            nextPhotoHeight = 64;
            nextPhotoWidth = Math.Round(nextPhotoHeight * _imageAspectRatio);
        }

        Width = Math.Round(nextPhotoWidth) + FrameChromeSize;
        Height = nextPhotoHeight + FrameChromeSize;
    }

    private void ResizeHotSpot_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_resizing)
        {
            return;
        }

        _resizing = false;
        ResizeHotSpot.ReleaseMouseCapture();
        CaptureReturnBounds();
        ScheduleSave();
        if (!IsMouseOver)
        {
            AnimateChromeHover(visible: false);
        }

        e.Handled = true;
    }

    private void ResizeHotSpot_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _resizing = false;
    }

    private void AnimateDragLift(bool lifted)
    {
        var targetScale = lifted ? 1.022 : 1.0;
        var targetLift = lifted ? -2.0 : 0.0;
        var targetShadowDepth = lifted ? 8.0 : 4.0;
        var targetShadowBlur = lifted ? 24.0 : 18.0;
        var targetPinScale = lifted ? 1.08 : 1.0;
        var targetPinLift = lifted ? -2.5 : 0.0;

        if (!SystemParameters.ClientAreaAnimation)
        {
            PaperScale.ScaleX = PaperScale.ScaleY = targetScale;
            PaperLift.Y = targetLift;
            PaperShadow.ShadowDepth = targetShadowDepth;
            PaperShadow.BlurRadius = targetShadowBlur;
            PinButtonScale.ScaleX = PinButtonScale.ScaleY = targetPinScale;
            PinButtonLift.Y = targetPinLift;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(140);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PaperScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = ease });
        PaperScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetScale, duration) { EasingFunction = ease });
        PaperLift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetLift, duration) { EasingFunction = ease });
        PaperShadow.BeginAnimation(DropShadowEffect.ShadowDepthProperty, new DoubleAnimation(targetShadowDepth, duration) { EasingFunction = ease });
        PaperShadow.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(targetShadowBlur, duration) { EasingFunction = ease });

        if (_showReturnToRope)
        {
            PinButtonScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetPinScale, duration) { EasingFunction = ease });
            PinButtonScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetPinScale, duration) { EasingFunction = ease });
            PinButtonLift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(targetPinLift, duration) { EasingFunction = ease });
        }
    }

    private void PinImage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            return;
        }

        Opacity = Math.Clamp(Opacity + (e.Delta > 0 ? 0.05 : -0.05), 0.2, 1);
        UpdateStatus();
        StatusBadge.Opacity = Opacity < 0.995 ? 1 : 0;
        ScheduleSave();
        e.Handled = true;
    }

    private void OpacityMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string value })
        {
            Opacity = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            UpdateStatus();
            StatusBadge.Opacity = Opacity < 0.995 ? 1 : 0;
            ScheduleSave();
        }
    }

    private void TopmostMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Topmost = TopmostMenuItem.IsChecked;
        UpdateStatus();
        ScheduleSave();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ReturnPinButton_Click(object sender, RoutedEventArgs e)
    {
        if (_returning)
        {
            return;
        }

        _returning = true;
        ReturnPinButton.IsEnabled = false;
        CaptureReturnBounds();
        ReturnToRopeRequested?.Invoke(this, EventArgs.Empty);
    }

    private void CloseMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ScheduleSave()
    {
        if (!_savingEnabled)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }
}
