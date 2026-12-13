using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using LiangTu.App.Infrastructure;

namespace LiangTu.App.Windows;

/// <summary>
/// 单行横向紧凑磨砂悬浮图标右键工具栏（高 38px 以内、4px 内边距、12px 圆角、30x30 热区、15px/1.5px 描边图标、1x16px 细竖线分隔）。
/// </summary>
public sealed class CardActionDockWindow : Window
{
    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;
    private const int VkMButton = 0x04;
    private const int VkEscape = 0x1B;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const double OuterShadowMargin = 12;

    // 柔和半透明冷调浅灰磨砂质感（降低纯白在暗色桌面下的刺眼感，同时在亮色背景保持清晰层次）
    private static readonly Brush CapsuleFillBrush = CreateFrostedFillBrush();
    private static readonly SolidColorBrush CapsuleBorderBrush = CreateFrozenBrush(Color.FromArgb(150, 255, 255, 255));
    private static readonly SolidColorBrush DividerBrush = CreateFrozenBrush(Color.FromArgb(46, 36, 42, 48));
    private static readonly SolidColorBrush IconPrimaryBrush = CreateFrozenBrush(Color.FromRgb(44, 50, 58));
    private static readonly SolidColorBrush IconAccentBrush = CreateFrozenBrush(Color.FromRgb(82, 152, 138));
    private static readonly SolidColorBrush IconDangerBrush = CreateFrozenBrush(Color.FromRgb(182, 92, 92));
    private static readonly SolidColorBrush ItemHoverFillBrush = CreateFrozenBrush(Color.FromArgb(30, 36, 42, 48));

    private readonly Border _capsule;
    private readonly TranslateTransform _capsuleSlide = new();
    private readonly List<DockActionItem> _items = [];
    private readonly DispatcherTimer _inputWatchTimer;
    private readonly DispatcherTimer _hoverGraceTimer;
    private readonly Func<bool>? _isPointerOnSourceCard;

    private bool _wasPointerDown;
    private bool _wasEscDown;
    private bool _closingAnimated;
    private bool _pointerEnteredDockOnce;
    private DockActionItem? _pressedItem;

    public CardActionDockWindow(Func<bool>? isPointerOnSourceCard = null)
    {
        _isPointerOnSourceCard = isPointerOnSourceCard;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowActivated = false;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;

        var row = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        AddItem(row, "preview", "打开预览", IconPrimaryBrush, IconAccentBrush, BuildPreviewIcon());
        AddItem(row, "edit", "标注编辑", IconPrimaryBrush, IconAccentBrush, BuildEditIcon());
        AddItem(row, "copy", "复制", IconPrimaryBrush, IconAccentBrush, BuildCopyIcon());
        AddItem(row, "save-as", "另存为", IconPrimaryBrush, IconAccentBrush, BuildSaveAsIcon());
        AddItem(row, "reveal", "打开文件位置", IconPrimaryBrush, IconAccentBrush, BuildFolderRevealIcon());

        row.Children.Add(CreateVerticalDivider());

        AddItem(row, "detach", "取下到桌面", IconPrimaryBrush, IconAccentBrush, BuildDetachIcon());
        AddItem(row, "pin", "复制贴到桌面", IconPrimaryBrush, IconAccentBrush, BuildPinCopyIcon());

        row.Children.Add(CreateVerticalDivider());

        AddItem(row, "delete", "移入回收站", IconDangerBrush, IconDangerBrush, BuildTrashIcon());

        // 外框内边距 4px + 按钮 30px = 内容 38px（含 1px 描边严格控制在 38px 视觉高度）
        _capsule = new Border
        {
            Margin = new Thickness(OuterShadowMargin),
            Padding = new Thickness(4, 3, 4, 3),
            Height = 38,
            Background = CapsuleFillBrush,
            BorderBrush = CapsuleBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            RenderTransform = _capsuleSlide,
            Opacity = 0,
            Effect = new DropShadowEffect
            {
                BlurRadius = 18,
                Direction = 270,
                ShadowDepth = 4,
                Opacity = 0.20,
                Color = Color.FromRgb(16, 22, 20),
            },
            Child = row,
        };

        _capsule.MouseMove += Capsule_MouseMove;
        _capsule.MouseEnter += Capsule_MouseEnter;
        _capsule.MouseLeave += Capsule_MouseLeave;
        Content = _capsule;

        _inputWatchTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(25),
        };
        _inputWatchTimer.Tick += InputWatchTimer_Tick;

        _hoverGraceTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _hoverGraceTimer.Tick += HoverGraceTimer_Tick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnWindowClosed;
    }

    public event EventHandler<string>? ActionSelected;

    public void NotifySourceCardMouseLeave()
    {
        if (_closingAnimated || _capsule.IsMouseOver)
        {
            return;
        }

        _hoverGraceTimer.Stop();
        _hoverGraceTimer.Start();
    }

    public void NotifySourceCardMouseEnter()
    {
        _hoverGraceTimer.Stop();
    }

    public void ShowNearCard(Rect cardScreenPixels, Point cursorScreenPixels)
    {
        _capsule.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var desiredDip = new System.Windows.Size(
            _capsule.DesiredSize.Width + (OuterShadowMargin * 2),
            _capsule.DesiredSize.Height + (OuterShadowMargin * 2));

        var refX = (int)Math.Round(cardScreenPixels.Width > 0
            ? cardScreenPixels.X + (cardScreenPixels.Width / 2)
            : cursorScreenPixels.X);
        var refY = (int)Math.Round(cardScreenPixels.Height > 0
            ? cardScreenPixels.Y + (cardScreenPixels.Height / 2)
            : cursorScreenPixels.Y);
        var monitor = ScreenGeometry.GetMonitorFromPoint(refX, refY);
        var scale = monitor.Scale > 0 ? monitor.Scale : 1d;

        var popupWidthPx = Math.Max(180, (int)Math.Ceiling(desiredDip.Width * scale));
        var popupHeightPx = Math.Max(52, (int)Math.Ceiling(desiredDip.Height * scale));
        var shadowPx = (int)Math.Round(OuterShadowMargin * scale);
        var work = monitor.WorkArea;

        // 单行横向工具栏优先水平居中置于卡片正下方（空间不足翻到上方），基于显示器 WorkingArea 物理像素防裁切
        int targetLeftPx;
        int targetTopPx;
        var gapPx = (int)Math.Round(6 * scale);
        if (cardScreenPixels.Width > 0 && cardScreenPixels.Height > 0)
        {
            var centerX = cardScreenPixels.X + (cardScreenPixels.Width / 2);
            targetLeftPx = (int)Math.Round(centerX - (popupWidthPx / 2.0));

            var belowTop = (int)Math.Round(cardScreenPixels.Bottom) + gapPx - shadowPx;
            var aboveTop = (int)Math.Round(cardScreenPixels.Top) - popupHeightPx - gapPx + shadowPx;
            targetTopPx = belowTop + popupHeightPx <= work.Bottom
                ? belowTop
                : (aboveTop >= work.Top ? aboveTop : belowTop);
        }
        else
        {
            targetLeftPx = (int)Math.Round(cursorScreenPixels.X - (popupWidthPx / 2.0));
            targetTopPx = (int)Math.Round(cursorScreenPixels.Y) + gapPx - shadowPx;
        }

        var clampedLeftPx = Math.Clamp(targetLeftPx, work.Left, Math.Max(work.Left, work.Right - popupWidthPx));
        var clampedTopPx = Math.Clamp(targetTopPx, work.Top, Math.Max(work.Top, work.Bottom - popupHeightPx));

        Left = clampedLeftPx / scale;
        Top = clampedTopPx / scale;
        Show();

        if (PresentationSource.FromVisual(this) is HwndSource hwndSource)
        {
            NativeMethods.SetWindowPos(
                hwndSource.Handle,
                new nint(-1),
                clampedLeftPx,
                clampedTopPx,
                popupWidthPx,
                popupHeightPx,
                NativeMethods.SwpNoActivate | NativeMethods.SwpShowWindow);
        }
    }

    public void Dismiss(bool immediate = false)
    {
        if (_closingAnimated)
        {
            return;
        }

        _closingAnimated = true;
        _inputWatchTimer.Stop();
        _hoverGraceTimer.Stop();

        if (immediate || !SystemParameters.ClientAreaAnimation)
        {
            Close();
            return;
        }

        var duration = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) => Close();
        _capsule.BeginAnimation(UIElement.OpacityProperty, fade);
        _capsuleSlide.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(-4, duration) { EasingFunction = ease });
    }

    private static Border CreateVerticalDivider()
    {
        return new Border
        {
            Width = 1,
            Height = 16,
            Margin = new Thickness(3, 0, 3, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = DividerBrush,
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        var style = NativeMethods.GetWindowLong(handle, NativeMethods.GwlExstyle);
        NativeMethods.SetWindowLong(
            handle,
            NativeMethods.GwlExstyle,
            style | NativeMethods.WsExToolwindow | NativeMethods.WsExNoactivate);
        HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
    }

    private static nint WindowProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmMouseActivate)
        {
            handled = true;
            return new nint(MaNoActivate);
        }

        return 0;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _wasPointerDown = IsAnyMouseButtonDown();
        _wasEscDown = IsKeyDown(VkEscape);
        _inputWatchTimer.Start();

        if (!SystemParameters.ClientAreaAnimation)
        {
            _capsule.Opacity = 1;
            _capsuleSlide.Y = 0;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _capsuleSlide.Y = -4;
        _capsule.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        _capsuleSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-4, 0, duration) { EasingFunction = ease });
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _inputWatchTimer.Stop();
        _hoverGraceTimer.Stop();
    }

    private void InputWatchTimer_Tick(object? sender, EventArgs e)
    {
        if (_closingAnimated)
        {
            return;
        }

        var escDown = IsKeyDown(VkEscape);
        if (escDown && !_wasEscDown)
        {
            Dismiss();
            return;
        }

        _wasEscDown = escDown;

        var pointerDown = IsAnyMouseButtonDown();
        if (pointerDown && !_wasPointerDown && !IsCursorInsideCapsule())
        {
            Dismiss();
            return;
        }

        _wasPointerDown = pointerDown;
    }

    private void HoverGraceTimer_Tick(object? sender, EventArgs e)
    {
        _hoverGraceTimer.Stop();
        if (_closingAnimated || _capsule.IsMouseOver)
        {
            return;
        }

        if (_isPointerOnSourceCard?.Invoke() == true && !_pointerEnteredDockOnce)
        {
            return;
        }

        if (_pointerEnteredDockOnce)
        {
            ResetAllItemScales();
        }
    }

    private bool IsCursorInsideCapsule()
    {
        if (!IsLoaded || PresentationSource.FromVisual(_capsule) is null)
        {
            return false;
        }

        var (cx, cy) = ScreenGeometry.GetCursorPosition();
        var topLeft = _capsule.PointToScreen(new Point(0, 0));
        var bottomRight = _capsule.PointToScreen(new Point(_capsule.ActualWidth, _capsule.ActualHeight));
        return cx >= topLeft.X - 2 && cx <= bottomRight.X + 2 && cy >= topLeft.Y - 2 && cy <= bottomRight.Y + 2;
    }

    private void Capsule_MouseEnter(object sender, MouseEventArgs e)
    {
        _pointerEnteredDockOnce = true;
        _hoverGraceTimer.Stop();
    }

    private void Capsule_MouseLeave(object sender, MouseEventArgs e)
    {
        _pressedItem = null;
        ResetAllItemScales();
        _hoverGraceTimer.Stop();
        _hoverGraceTimer.Start();
    }

    private void Capsule_MouseMove(object sender, MouseEventArgs e)
    {
        if (_closingAnimated)
        {
            return;
        }

        var pos = e.GetPosition(_capsule);
        var hoveredIndex = -1;
        var bestDistance = double.MaxValue;

        for (var i = 0; i < _items.Count; i++)
        {
            var button = _items[i].Button;
            var center = button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), _capsule);
            var dx = Math.Abs(pos.X - center.X);
            if (dx < bestDistance && dx <= 22)
            {
                bestDistance = dx;
                hoveredIndex = i;
            }
        }

        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            if (ReferenceEquals(item, _pressedItem))
            {
                continue;
            }

            var targetScale = 1.0;
            var hoverAlpha = false;
            if (hoveredIndex >= 0)
            {
                var diff = Math.Abs(i - hoveredIndex);
                if (diff == 0)
                {
                    targetScale = 1.20;
                    hoverAlpha = true;
                }
                else if (diff == 1)
                {
                    targetScale = 1.08;
                }
            }

            AnimateItemScale(item, targetScale, hoverAlpha);
        }
    }

    private void ResetAllItemScales()
    {
        foreach (var item in _items)
        {
            AnimateItemScale(item, 1.0, hovered: false);
        }
    }

    private static void AnimateItemScale(DockActionItem item, double scaleTarget, bool hovered)
    {
        item.Host.Background = hovered ? ItemHoverFillBrush : Brushes.Transparent;
        if (!SystemParameters.ClientAreaAnimation)
        {
            item.Scale.ScaleX = item.Scale.ScaleY = scaleTarget;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        item.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(scaleTarget, duration) { EasingFunction = ease });
        item.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(scaleTarget, duration) { EasingFunction = ease });
    }

    private void AddItem(
        System.Windows.Controls.Panel parent,
        string actionTag,
        string tooltipText,
        Brush primaryStroke,
        Brush secondaryStroke,
        UIElement iconElement)
    {
        var scale = new ScaleTransform(1, 1);
        var host = new Border
        {
            Width = 30,
            Height = 30,
            Margin = new Thickness(1, 0, 1, 0),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = scale,
            Child = iconElement,
            ToolTip = tooltipText,
        };
        ToolTipService.SetInitialShowDelay(host, 400);
        ToolTipService.SetPlacement(host, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        ToolTipService.SetVerticalOffset(host, 6);
        AutomationProperties.SetName(host, tooltipText);

        if (iconElement is Canvas iconCanvas)
        {
            foreach (var shape in iconCanvas.Children.OfType<Shape>())
            {
                shape.Stroke = ReferenceEquals(shape.Tag, "accent") ? secondaryStroke : primaryStroke;
            }
        }

        var record = new DockActionItem(actionTag, host, scale);
        host.MouseLeftButtonDown += (_, args) =>
        {
            _pressedItem = record;
            AnimateItemScale(record, 0.92, hovered: true);
            args.Handled = true;
        };
        host.MouseLeftButtonUp += (_, args) =>
        {
            var wasPressed = ReferenceEquals(_pressedItem, record);
            _pressedItem = null;
            args.Handled = true;
            if (wasPressed)
            {
                ActionSelected?.Invoke(this, record.Action);
                Dismiss(immediate: true);
            }
        };

        _items.Add(record);
        parent.Children.Add(host);
    }

    private static Canvas CreateIconCanvas()
    {
        return new Canvas
        {
            Width = 15,
            Height = 15,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
    }

    private static System.Windows.Shapes.Path MakeStrokePath(string data, bool accent = false)
    {
        return new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Tag = accent ? "accent" : null,
        };
    }

    private static UIElement BuildPreviewIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 1.2,7.5 C 3.1,4.2 5.3,3.1 7.5,3.1 C 9.7,3.1 11.9,4.2 13.8,7.5 C 11.9,10.8 9.7,11.9 7.5,11.9 C 5.3,11.9 3.1,10.8 1.2,7.5 Z"));
        c.Children.Add(MakeStrokePath("M 7.5,5.6 A 1.9,1.9 0 1 1 7.49,5.6 Z", accent: true));
        return c;
    }

    private static UIElement BuildEditIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 9.9,2.1 L 12.9,5.1 L 5.4,12.6 L 2.1,13.0 L 2.5,9.7 Z"));
        c.Children.Add(MakeStrokePath("M 8.5,3.5 L 11.5,6.5", accent: true));
        return c;
    }

    private static UIElement BuildCopyIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 5.2,5.2 L 12.2,5.2 C 12.7,5.2 13.0,5.5 13.0,6.0 L 13.0,12.2 C 13.0,12.7 12.7,13.0 12.2,13.0 L 6.0,13.0 C 5.5,13.0 5.2,12.7 5.2,12.2 Z"));
        c.Children.Add(MakeStrokePath("M 9.8,5.0 L 9.8,2.8 C 9.8,2.3 9.5,2.0 9.0,2.0 L 2.8,2.0 C 2.3,2.0 2.0,2.3 2.0,2.8 L 2.0,9.0 C 2.0,9.5 2.3,9.8 2.8,9.8 L 5.0,9.8", accent: true));
        return c;
    }

    private static UIElement BuildSaveAsIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 2.6,10.3 L 2.6,12.2 C 2.6,12.7 3.0,13.0 3.5,13.0 L 11.5,13.0 C 12.0,13.0 12.4,12.7 12.4,12.2 L 12.4,10.3"));
        c.Children.Add(MakeStrokePath("M 7.5,2.1 L 7.5,9.6 M 4.7,6.9 L 7.5,9.8 L 10.3,6.9", accent: true));
        return c;
    }

    private static UIElement BuildFolderRevealIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 1.8,4.2 C 1.8,3.6 2.2,3.2 2.8,3.2 L 5.8,3.2 L 7.2,4.7 L 12.2,4.7 C 12.8,4.7 13.2,5.1 13.2,5.7 L 13.2,11.4 C 13.2,12.0 12.8,12.4 12.2,12.4 L 2.8,12.4 C 2.2,12.4 1.8,12.0 1.8,11.4 Z"));
        c.Children.Add(MakeStrokePath("M 5.4,8.7 L 9.6,8.7", accent: true));
        return c;
    }

    private static UIElement BuildDetachIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 2.8,2.6 L 12.2,2.6"));
        c.Children.Add(MakeStrokePath("M 7.5,5.0 L 7.5,12.4 M 4.8,9.7 L 7.5,12.5 L 10.2,9.7", accent: true));
        return c;
    }

    private static UIElement BuildPinCopyIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 5.1,2.3 L 9.9,2.3 L 9.4,6.4 L 11.5,8.2 L 3.5,8.2 L 5.6,6.4 Z"));
        c.Children.Add(MakeStrokePath("M 7.5,8.4 L 7.5,12.8", accent: true));
        return c;
    }

    private static UIElement BuildTrashIcon()
    {
        var c = CreateIconCanvas();
        c.Children.Add(MakeStrokePath("M 2.6,4.2 L 12.4,4.2 M 5.5,4.2 L 5.5,2.6 L 9.5,2.6 L 9.5,4.2 M 4.0,4.4 L 4.6,12.4 L 10.4,12.4 L 11.0,4.4"));
        c.Children.Add(MakeStrokePath("M 6.4,6.7 L 6.5,10.2 M 8.6,6.7 L 8.5,10.2", accent: true));
        return c;
    }

    private static bool IsAnyMouseButtonDown()
    {
        return IsKeyDown(VkLButton) || IsKeyDown(VkRButton) || IsKeyDown(VkMButton);
    }

    private static bool IsKeyDown(int vk)
    {
        return (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush CreateFrostedFillBrush()
    {
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        gradient.GradientStops.Add(new GradientStop(Color.FromArgb(218, 239, 242, 245), 0));
        gradient.GradientStops.Add(new GradientStop(Color.FromArgb(212, 228, 233, 238), 1));
        gradient.Freeze();
        return gradient;
    }

    private sealed record DockActionItem(
        string Action,
        Border Host,
        ScaleTransform Scale)
    {
        public FrameworkElement Button => Host;
    }
}
