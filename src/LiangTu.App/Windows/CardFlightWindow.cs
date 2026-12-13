using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using LiangTu.App.Infrastructure;

namespace LiangTu.App.Windows;

/// <summary>
/// 覆盖目标显示器的透明点击穿透飞行层：承载「截图飞入」与「桌面卡片原位返回」两条路径。
/// 所有渲染元素在构造时一次性分配，每帧只更新属性与变换，避免渲染期 GC 抖动。
/// </summary>
public sealed class CardFlightWindow : Window
{
    private static readonly SolidColorBrush FrameFillBrush = CreateFrozenBrush(Color.FromArgb(248, 255, 255, 255));
    private static readonly SolidColorBrush FrameBorderBrush = CreateFrozenBrush(Color.FromRgb(220, 225, 233));
    private static readonly SolidColorBrush PinBodyBrush = CreateFrozenBrush(Color.FromRgb(183, 135, 89));
    private static readonly SolidColorBrush PinBorderBrush = CreateFrozenBrush(Color.FromRgb(122, 74, 45));
    private static readonly SolidColorBrush PinSpringBrush = CreateFrozenBrush(Color.FromRgb(110, 102, 95));

    private readonly MonitorGeometry _monitor;
    private readonly Rect _screenOriginPixels;
    private readonly Func<Rect?> _resolveTargetScreenPixels;
    private readonly double _startTilt;
    private readonly double _targetTilt;
    private readonly bool _startWithChrome;
    private readonly TimeSpan _flightDuration;
    private readonly Action _onLanded;

    private readonly Canvas _stage = new();
    private readonly Canvas _cardStage = new();
    private readonly Border _frameBorder = new();
    private readonly System.Windows.Controls.Image _photo = new();
    private readonly RectangleGeometry _photoClip = new();
    private readonly Grid _pinVisual;
    private readonly RotateTransform _rotation = new();
    private readonly DropShadowEffect _shadow = new()
    {
        BlurRadius = 18,
        Direction = 270,
        ShadowDepth = 4,
        Opacity = 0,
        Color = Color.FromRgb(17, 23, 20),
    };

    private readonly Stopwatch _clock = new();
    private Rect _localOrigin;
    private Rect _lastLocalTarget;
    private bool _hasTarget;
    private double _arcHeightDip;
    private double _dynamicRollSign;
    private bool _landedNotified;

    public CardFlightWindow(
        MonitorGeometry monitor,
        BitmapSource source,
        Rect screenOriginPixels,
        Func<Rect?> resolveTargetScreenPixels,
        double startTilt,
        double targetTilt,
        bool startWithChrome,
        Action onLanded,
        TimeSpan? duration = null)
    {
        _monitor = monitor;
        _screenOriginPixels = screenOriginPixels;
        _resolveTargetScreenPixels = resolveTargetScreenPixels;
        _startTilt = startTilt;
        _targetTilt = targetTilt;
        _startWithChrome = startWithChrome;
        _onLanded = onLanded;
        _flightDuration = duration ?? TimeSpan.FromMilliseconds(320);

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        IsHitTestVisible = false;

        var scale = monitor.Scale > 0 ? monitor.Scale : 1d;
        Left = monitor.Bounds.Left / scale;
        Top = monitor.Bounds.Top / scale;
        Width = monitor.Bounds.Width / scale;
        Height = monitor.Bounds.Height / scale;

        RenderOptions.SetBitmapScalingMode(_photo, BitmapScalingMode.HighQuality);
        _photo.Source = source;
        _photo.Stretch = Stretch.UniformToFill;
        _photo.Clip = _photoClip;

        _frameBorder.Background = FrameFillBrush;
        _frameBorder.BorderBrush = FrameBorderBrush;
        _frameBorder.Effect = _shadow;
        _frameBorder.Child = _photo;

        _pinVisual = BuildPinVisual();
        _cardStage.RenderTransform = _rotation;
        _cardStage.Children.Add(_frameBorder);
        _cardStage.Children.Add(_pinVisual);
        _stage.Children.Add(_cardStage);
        Content = _stage;

        SourceInitialized += OnSourceInitialized;
        Closed += OnWindowClosed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExstyle);
        NativeMethods.SetWindowLong(
            hwnd,
            NativeMethods.GwlExstyle,
            style | NativeMethods.WsExToolwindow | NativeMethods.WsExNoactivate | NativeMethods.WsExTransparent);
        NativeMethods.SetWindowPos(
            hwnd,
            new nint(-1),
            _monitor.Bounds.Left,
            _monitor.Bounds.Top,
            _monitor.Bounds.Width,
            _monitor.Bounds.Height,
            NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);

        _localOrigin = ScreenPixelsToLocal(_screenOriginPixels);
        if (_resolveTargetScreenPixels() is { Width: > 0, Height: > 0 } initialTarget)
        {
            _lastLocalTarget = ScreenPixelsToLocal(initialTarget);
            _hasTarget = true;
        }
        else
        {
            _lastLocalTarget = new Rect(Width / 2 - 64, 28, 128, 90);
        }

        var dx = (_lastLocalTarget.X + _lastLocalTarget.Width / 2) - (_localOrigin.X + _localOrigin.Width / 2);
        var dy = (_lastLocalTarget.Y + _lastLocalTarget.Height / 2) - (_localOrigin.Y + _localOrigin.Height / 2);
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        _arcHeightDip = Math.Clamp(distance * 0.11, 32, 58);
        _dynamicRollSign = Math.Abs(dx) < 8 ? 1 : Math.Sign(dx);

        _clock.Start();
        RenderFrame(null, EventArgs.Empty);
        CompositionTarget.Rendering += RenderFrame;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= RenderFrame;
        NotifyLandedOnce();
    }

    private void RenderFrame(object? sender, EventArgs e)
    {
        if (_resolveTargetScreenPixels() is { Width: > 0, Height: > 0 } liveTarget)
        {
            _lastLocalTarget = ScreenPixelsToLocal(liveTarget);
            _hasTarget = true;
        }
        else if (!_hasTarget)
        {
            Close();
            return;
        }

        var durationSec = Math.Max(0.12, _flightDuration.TotalSeconds);
        var elapsedSec = _clock.Elapsed.TotalSeconds;
        var t = Math.Clamp(elapsedSec / durationSec, 0, 1);
        // Quintic smoothstep: 起飞与落地速度、加速度平滑归零
        var ease = t * t * t * (10 + (t * (-15 + (6 * t))));

        var p0 = new Point(_localOrigin.X + (_localOrigin.Width / 2), _localOrigin.Y + (_localOrigin.Height / 2));
        var p2 = new Point(_lastLocalTarget.X + (_lastLocalTarget.Width / 2), _lastLocalTarget.Y + (_lastLocalTarget.Height / 2));
        var control = new Point(
            ((p0.X + p2.X) * 0.5) + (_dynamicRollSign * _arcHeightDip * 0.22),
            Math.Min(p0.Y, p2.Y) - _arcHeightDip);

        var oneMinus = 1 - ease;
        var centerX = (oneMinus * oneMinus * p0.X) + (2 * oneMinus * ease * control.X) + (ease * ease * p2.X);
        var centerY = (oneMinus * oneMinus * p0.Y) + (2 * oneMinus * ease * control.Y) + (ease * ease * p2.Y);

        var width = Math.Max(16, _localOrigin.Width + ((_lastLocalTarget.Width - _localOrigin.Width) * ease));
        var height = Math.Max(16, _localOrigin.Height + ((_lastLocalTarget.Height - _localOrigin.Height) * ease));

        double chrome;
        if (_startWithChrome)
        {
            chrome = 1d;
        }
        else
        {
            var raw = Math.Clamp((ease - 0.36) / 0.56, 0, 1);
            chrome = raw * raw * (3 - (2 * raw));
        }

        var pinFadeRaw = Math.Clamp((ease - 0.54) / 0.42, 0, 1);
        var pinOpacity = pinFadeRaw * pinFadeRaw * (3 - (2 * pinFadeRaw));

        var baseAngle = _startTilt + ((_targetTilt - _startTilt) * ease);
        var rollAmplitude = _startWithChrome ? 3.2 : 4.8;
        var dynamicRoll = _dynamicRollSign * rollAmplitude * Math.Sin(Math.PI * ease) * (1 - (0.38 * ease));

        _cardStage.Width = _frameBorder.Width = width;
        _cardStage.Height = _frameBorder.Height = height;
        Canvas.SetLeft(_cardStage, centerX - (width / 2));
        Canvas.SetTop(_cardStage, centerY - (height / 2));

        _rotation.CenterX = width / 2;
        _rotation.CenterY = -8 * pinOpacity;
        _rotation.Angle = baseAngle + dynamicRoll;

        var maxPad = _startWithChrome ? 6.0 * (1 - (0.45 * ease)) : 3.4;
        var pad = maxPad * chrome;
        var borderThickness = chrome;
        _frameBorder.Opacity = 0.28 + (0.72 * chrome);
        _frameBorder.BorderThickness = new Thickness(borderThickness);
        _frameBorder.CornerRadius = new CornerRadius(10 * (_startWithChrome ? 1 : ease));
        _photo.Margin = new Thickness(pad);

        var innerW = Math.Max(1, width - ((pad + borderThickness) * 2));
        var innerH = Math.Max(1, height - ((pad + borderThickness) * 2));
        var innerRadius = 6.5 * (_startWithChrome ? 1 : ease);
        _photoClip.Rect = new Rect(0, 0, innerW, innerH);
        _photoClip.RadiusX = innerRadius;
        _photoClip.RadiusY = innerRadius;

        _shadow.Opacity = 0.22 * chrome;
        _pinVisual.Opacity = pinOpacity;
        Canvas.SetLeft(_pinVisual, (width / 2) - 9);
        Canvas.SetTop(_pinVisual, -21);

        if (t < 1)
        {
            return;
        }

        NotifyLandedOnce();
        var fadeProgress = (elapsedSec - durationSec) / 0.055;
        Opacity = Math.Clamp(1 - fadeProgress, 0, 1);
        if (fadeProgress >= 1)
        {
            Close();
        }
    }

    private void NotifyLandedOnce()
    {
        if (_landedNotified)
        {
            return;
        }

        _landedNotified = true;
        _onLanded();
    }

    private Rect ScreenPixelsToLocal(Rect pixelRect)
    {
        var topLeft = PointFromScreen(new Point(pixelRect.Left, pixelRect.Top));
        var bottomRight = PointFromScreen(new Point(pixelRect.Right, pixelRect.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    private static Grid BuildPinVisual()
    {
        var grid = new Grid { Width = 18, Height = 26, Opacity = 0, IsHitTestVisible = false };
        grid.Children.Add(new Border
        {
            Width = 6.5,
            Height = 22,
            Margin = new Thickness(0, 2, 5, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Background = PinBodyBrush,
            BorderBrush = PinBorderBrush,
            BorderThickness = new Thickness(0.8),
            CornerRadius = new CornerRadius(2.5),
            RenderTransformOrigin = new Point(0.5, 0.1),
            RenderTransform = new RotateTransform(-3),
        });
        grid.Children.Add(new Border
        {
            Width = 6.5,
            Height = 22,
            Margin = new Thickness(5, 2, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Background = PinBodyBrush,
            BorderBrush = PinBorderBrush,
            BorderThickness = new Thickness(0.8),
            CornerRadius = new CornerRadius(2.5),
            RenderTransformOrigin = new Point(0.5, 0.1),
            RenderTransform = new RotateTransform(3),
        });
        grid.Children.Add(new Border
        {
            Width = 13,
            Height = 2,
            Margin = new Thickness(0, 14, 0, 0),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Background = PinSpringBrush,
            CornerRadius = new CornerRadius(1),
        });
        return grid;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
