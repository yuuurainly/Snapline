using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using LiangTu.App.Infrastructure;

namespace LiangTu.App.Windows;

public partial class TrayMenuWindow : Window
{
    private const double OuterShadowMarginDip = 12.0;
    private const int VkLButton = 0x01;
    private const int VkRButton = 0x02;
    private const int VkMButton = 0x04;
    private const int VkEscape = 0x1B;

    private readonly DispatcherTimer _outsideWatchTimer;
    private bool _wasMouseDown;
    private bool _wasEscDown;
    private bool _dismissing;
    private double _entryOffsetDip = 6.0;

    public TrayMenuWindow()
    {
        InitializeComponent();

        _outsideWatchTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(28),
        };
        _outsideWatchTimer.Tick += OutsideWatchTimer_Tick;

        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => _outsideWatchTimer.Stop();
    }

    public event EventHandler<string>? ActionInvoked;

    public void ConfigureState(
        bool ropeVisible,
        bool autoCollect,
        bool startWithWindows,
        string regionHotkey,
        string windowHotkey,
        string pinHotkey)
    {
        ToggleRopeLabel.Text = ropeVisible ? "隐藏晾衣绳" : "显示晾衣绳";
        AutoCollectCheckMark.Visibility = autoCollect ? Visibility.Visible : Visibility.Collapsed;
        StartupCheckMark.Visibility = startWithWindows ? Visibility.Visible : Visibility.Collapsed;
        RegionShortcutText.Text = regionHotkey;
        WindowShortcutText.Text = windowHotkey;
        PinShortcutText.Text = pinHotkey;
    }

    public void ShowAtCursor(int cursorPixelX, int cursorPixelY)
    {
        _dismissing = false;
        HoverHighlightPill.BeginAnimation(OpacityProperty, null);
        HoverHighlightPill.Opacity = 0;

        MenuCard.Measure(new System.Windows.Size(200, double.PositiveInfinity));
        var totalDipWidth = 200 + (OuterShadowMarginDip * 2);
        var totalDipHeight = MenuCard.DesiredSize.Height + (OuterShadowMarginDip * 2);

        var monitor = ScreenGeometry.GetMonitorFromPoint(cursorPixelX, cursorPixelY);
        var scale = monitor.Scale > 0 ? monitor.Scale : 1d;
        var work = monitor.WorkArea;

        var popupWidthPx = (int)Math.Ceiling(totalDipWidth * scale);
        var popupHeightPx = Math.Max(160, (int)Math.Ceiling(totalDipHeight * scale));
        var shadowPx = (int)Math.Round(OuterShadowMarginDip * scale);
        var gapPx = (int)Math.Round(6 * scale);
        var edgeSafePx = (int)Math.Round(6 * scale);

        // 判断任务栏在屏幕顶部还是底部/侧边：默认在托盘图标上方 6px 弹出，若顶部任务栏则在下方 6px 弹出
        var taskbarAtTop = work.Top > monitor.Bounds.Top && cursorPixelY <= work.Top + (int)(24 * scale);
        int targetTopPx;
        if (taskbarAtTop)
        {
            var anchorBottom = Math.Max(cursorPixelY, work.Top);
            targetTopPx = anchorBottom + gapPx - shadowPx;
            _entryOffsetDip = -6.0;
        }
        else
        {
            var anchorTop = Math.Min(cursorPixelY, work.Bottom);
            targetTopPx = anchorTop - popupHeightPx - gapPx + shadowPx;
            _entryOffsetDip = 6.0;
        }

        var targetLeftPx = cursorPixelX - (popupWidthPx / 2);
        var minLeftPx = work.Left + edgeSafePx - shadowPx;
        var maxLeftPx = Math.Max(minLeftPx, work.Right - edgeSafePx - popupWidthPx + shadowPx);
        var minTopPx = work.Top + edgeSafePx - shadowPx;
        var maxTopPx = Math.Max(minTopPx, work.Bottom - edgeSafePx - popupHeightPx + shadowPx);

        var clampedLeftPx = Math.Clamp(targetLeftPx, minLeftPx, maxLeftPx);
        var clampedTopPx = Math.Clamp(targetTopPx, minTopPx, maxTopPx);

        Left = clampedLeftPx / scale;
        Top = clampedTopPx / scale;
        Width = totalDipWidth;
        Height = totalDipHeight;

        if (!IsVisible)
        {
            Show();
        }

        if (PresentationSource.FromVisual(this) is HwndSource hwndSource)
        {
            NativeMethods.SetWindowPos(
                hwndSource.Handle,
                new nint(-1),
                clampedLeftPx,
                clampedTopPx,
                popupWidthPx,
                popupHeightPx,
                NativeMethods.SwpShowWindow);
            NativeMethods.SetForegroundWindow(hwndSource.Handle);
        }

        Activate();
        Focus();

        _wasMouseDown = IsAnyMouseButtonDown();
        _wasEscDown = IsKeyDown(VkEscape);
        _outsideWatchTimer.Start();

        PlayOpenAnimation();
    }

    public void Dismiss(string? pendingAction = null)
    {
        if (_dismissing)
        {
            return;
        }

        _dismissing = true;
        _outsideWatchTimer.Stop();

        if (!SystemParameters.ClientAreaAnimation || !IsVisible)
        {
            Close();
            if (pendingAction is not null)
            {
                Dispatcher.BeginInvoke(() => ActionInvoked?.Invoke(this, pendingAction), DispatcherPriority.Background);
            }

            return;
        }

        var duration = TimeSpan.FromMilliseconds(110);
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(0, duration) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            Close();
            if (pendingAction is not null)
            {
                Dispatcher.BeginInvoke(() => ActionInvoked?.Invoke(this, pendingAction), DispatcherPriority.Background);
            }
        };

        MenuCard.BeginAnimation(OpacityProperty, fade);
        MenuSlideTransform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(_entryOffsetDip * 0.65, duration) { EasingFunction = ease });
    }

    private void PlayOpenAnimation()
    {
        MenuCard.BeginAnimation(OpacityProperty, null);
        MenuSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);

        if (!SystemParameters.ClientAreaAnimation)
        {
            MenuCard.Opacity = 1;
            MenuSlideTransform.Y = 0;
            return;
        }

        MenuCard.Opacity = 0;
        MenuSlideTransform.Y = _entryOffsetDip;
        var duration = TimeSpan.FromMilliseconds(150);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        MenuCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        MenuSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(_entryOffsetDip, 0, duration) { EasingFunction = ease });
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = NativeMethods.GetWindowLong(hwnd, NativeMethods.GwlExstyle);
        NativeMethods.SetWindowLong(hwnd, NativeMethods.GwlExstyle, exStyle | NativeMethods.WsExToolwindow);
    }

    private void MenuRow_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_dismissing || sender is not Border row)
        {
            return;
        }

        var isExit = string.Equals(row.Tag as string, "exit", StringComparison.Ordinal);
        HoverHighlightPill.Background = (Brush)FindResource(isExit ? "DangerSoftBrush" : "AccentSoftBrush");
        HoverHighlightPill.Height = row.ActualHeight > 0 ? row.ActualHeight : 30;

        var targetY = row.TranslatePoint(new Point(0, 0), ItemsStack).Y;
        var alreadyVisible = HoverHighlightPill.Opacity > 0.08;

        if (!alreadyVisible || !SystemParameters.ClientAreaAnimation)
        {
            HoverHighlightSlide.BeginAnimation(TranslateTransform.YProperty, null);
            HoverHighlightSlide.Y = targetY;
            HoverHighlightPill.BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(1, TimeSpan.FromMilliseconds(95)));
            return;
        }

        HoverHighlightSlide.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(targetY, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void ItemsStack_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_dismissing)
        {
            return;
        }

        HoverHighlightPill.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(110)));
    }

    private void MenuRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: string action })
        {
            e.Handled = true;
            Dismiss(action);
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
        }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        Dismiss();
    }

    private void OutsideWatchTimer_Tick(object? sender, EventArgs e)
    {
        if (_dismissing)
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

        var mouseDown = IsAnyMouseButtonDown();
        if (mouseDown && !_wasMouseDown && !IsCursorInsideMenuCard())
        {
            Dismiss();
            return;
        }

        _wasMouseDown = mouseDown;
    }

    private bool IsCursorInsideMenuCard()
    {
        if (!IsLoaded || PresentationSource.FromVisual(MenuCard) is null || MenuCard.ActualWidth <= 0)
        {
            return false;
        }

        var (cx, cy) = ScreenGeometry.GetCursorPosition();
        var topLeft = MenuCard.PointToScreen(new Point(0, 0));
        var bottomRight = MenuCard.PointToScreen(new Point(MenuCard.ActualWidth, MenuCard.ActualHeight));
        return cx >= topLeft.X - 2 && cx <= bottomRight.X + 2 && cy >= topLeft.Y - 2 && cy <= bottomRight.Y + 2;
    }

    private static bool IsAnyMouseButtonDown() =>
        IsKeyDown(VkLButton) || IsKeyDown(VkRButton) || IsKeyDown(VkMButton);

    private static bool IsKeyDown(int vk) =>
        (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
}
