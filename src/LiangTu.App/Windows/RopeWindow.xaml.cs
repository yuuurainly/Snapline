using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiangTu.App.Controls;
using LiangTu.App.Infrastructure;
using LiangTu.App.Services;
using LiangTu.App.ViewModels;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class RopeWindow : Window
{
    private const double ContentHeight = 204;
    private const string RopeDragFormat = "LiangTu.RopeItem";
    private const double EntryStaggerMs = 45;
    private static readonly TimeSpan EntryFlyDuration = TimeSpan.FromMilliseconds(420);
    private static readonly TimeSpan EntrySwingDuration = TimeSpan.FromMilliseconds(720);
    private static readonly TimeSpan ScrollAnimationDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan EdgeBounceDuration = TimeSpan.FromMilliseconds(180);
    private readonly ImageLibraryService _library;
    private readonly SettingsService _settings;
    private readonly ClipboardService _clipboard;
    private readonly ClipboardCaptureCoordinator _clipboardCapture;
    private readonly HotkeyService _hotkeys;
    private readonly ClipboardMonitor _clipboardMonitor;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _holdHintTimer;
    private readonly DispatcherTimer _longPressTimer;
    private readonly DispatcherTimer _singleClickTimer;
    private readonly DispatcherTimer _scrollInteractionTimer;
    private readonly HashSet<Guid> _knownRopeImageIds = [];
    private readonly HashSet<Guid> _pendingHangImageIds = [];
    private bool _pinPressActive;
    private FrameworkElement? _pressedPin;
    private readonly ObservableCollection<RopeImageViewModel> _visibleRopeItems = [];
    private IReadOnlyList<RopeImageViewModel> _allRopeViewModels = [];
    private RopeAutoHideStateMachine _visibility;
    private HwndSource? _source;
    private RopeImageViewModel? _pressedItem;
    private RopeImageViewModel? _pendingSingleClickItem;
    private Point _pressPosition;
    private bool _dragging;
    private bool _detaching;
    private bool _longPressTriggered;
    private bool _doubleClickTriggered;
    private int _externalInteractionDepth;
    private int _hoverInteractionDepth;
    private int _animationVersion;
    private bool _windowAnimationRunning;
    private bool _hasLoadedRope;
    private bool _refreshInProgress;
    private bool _refreshRequested;
    private double _scrollTarget;
    private bool _scrollToEndRequested;
    private RopeCardsPanel? _cardsPanel;
    private MonitorGeometry? _monitor;
    private bool _scrollInteractionActive;
    private Border? _activeHoldHint;
    private ListBoxItem? _dragContainer;
    private TranslateTransform? _detachTransform;
    private double _visibleTop;
    private double _hiddenTop;
    private HotZoneWindow? _hotZone;
    private readonly UndoDeleteService _undoDelete = new();
    private readonly DispatcherTimer _deleteCommitTimer;
    private readonly DispatcherTimer _missingFileTimer;
    private DetachGhostWindow? _detachGhost;
    private const int MaxConcurrentCaptureFlights = 3;
    private RopeImageViewModel? _pendingDelete;
    private readonly HashSet<Guid> _deletingInFlightIds = [];
    private RopeImageViewModel? _actionItem;
    private CardActionDockWindow? _actionDock;
    private readonly TranslateTransform _bounceTransform;
    private readonly HashSet<Guid> _returningFlightImageIds = [];
    private readonly Dictionary<Guid, PendingCaptureFlight> _pendingCaptureFlights = [];
    private int _activeCaptureFlightCount;

    public RopeWindow(
        ImageLibraryService library,
        SettingsService settings,
        ClipboardService clipboard,
        ClipboardCaptureCoordinator clipboardCapture,
        HotkeyService hotkeys,
        ClipboardMonitor clipboardMonitor)
    {
        _library = library;
        _settings = settings;
        _clipboard = clipboard;
        _clipboardCapture = clipboardCapture;
        _hotkeys = hotkeys;
        _clipboardMonitor = clipboardMonitor;
        _visibility = CreateVisibilityState();
        InitializeComponent();
        RopeList.ItemsSource = _visibleRopeItems;
        Height = ContentHeight;
        _monitor = ScreenGeometry.GetMonitorFromPoint(0, 0);
        var monitorTop = _monitor.Bounds.Top / _monitor.Scale;
        Left = _monitor.Bounds.Left / _monitor.Scale;
        Top = monitorTop - ContentHeight;
        _visibleTop = monitorTop;
        _hiddenTop = Top;
        Width = _monitor.Bounds.Width / _monitor.Scale;
        RopeContent.Opacity = 0;
        RopeSlideTransform.Y = -ContentHeight;
        IsHitTestVisible = false;

        _hideTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _hideTimer.Tick += HideTimer_Tick;

        _holdHintTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(220),
        };
        _holdHintTimer.Tick += HoldHintTimer_Tick;

        _longPressTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(420),
        };
        _longPressTimer.Tick += LongPressTimer_Tick;

        _singleClickTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(
                Math.Max(180, System.Windows.Forms.SystemInformation.DoubleClickTime)),
        };
        _singleClickTimer.Tick += SingleClickTimer_Tick;

        _scrollInteractionTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1200),
        };
        _scrollInteractionTimer.Tick += ScrollInteractionTimer_Tick;

        _deleteCommitTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(4600),
        };
        _deleteCommitTimer.Tick += DeleteCommitTimer_Tick;

        _missingFileTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(15),
        };
        _missingFileTimer.Tick += MissingFileTimer_Tick;
        _bounceTransform = new TranslateTransform();
        RopeList.RenderTransform = _bounceTransform;

        SourceInitialized += RopeWindow_SourceInitialized;
        Closed += RopeWindow_Closed;
        Loaded += RopeWindow_Loaded;
        Deactivated += (_, _) => CancelPointerGesture();
        SizeChanged += (_, _) => ApplyRopePresentation();
        _library.RopeChanged += Library_RopeChanged;
        _clipboardMonitor.ClipboardChanged += ClipboardMonitor_ClipboardChanged;
        _hotkeys.Pressed += Hotkeys_Pressed;
        Loaded += async (_, _) => await PruneMissingFilesAsync();
        _missingFileTimer.Start();
    }

    public event EventHandler<ImageAsset>? EditRequested;

    public event EventHandler<ImageAsset>? PreviewRequested;

    public event EventHandler<string>? ToastRequested;

    public event EventHandler<ImageAsset>? PinRequested;

    public event Action<string, Action>? UndoToastRequested;

    public event EventHandler? RegionScreenshotRequested;

    public event EventHandler? WindowScreenshotRequested;

    public event EventHandler? PinClipboardRequested;

    public event EventHandler? LibraryRequested;

    public event EventHandler<RopeDetachRequest>? DetachRequested;

    public bool IsExpanded => _visibility.IsVisible;

    public void ShowRope()
    {
        if (_visibility.IsVisible && !_windowAnimationRunning)
        {
            return;
        }

        if (_visibility.State == RopeVisibilityState.Revealing && _windowAnimationRunning)
        {
            return;
        }

        _hideTimer.Stop();
        _visibility.Show(DateTimeOffset.UtcNow);
        PlayDropAnimation();
        _hideTimer.Start();
        _ = RefreshAsync();
    }

    public void HideRopeAnimated()
    {
        if (!_visibility.IsVisible && _visibility.State != RopeVisibilityState.Revealing)
        {
            return;
        }

        CloseCardActionsDock(immediate: true);
        EndScrollInteraction();
        _hideTimer.Stop();
        _visibility.ForceBeginHide();
        PlayReturnAnimation();
    }

    public void HideImmediately()
    {
        CloseCardActionsDock(immediate: true);
        EndScrollInteraction();
        _visibility.HideImmediately();
        _hideTimer.Stop();
        StopRevealMotion(preserveCurrent: false);
        RopeSlideTransform.Y = -ContentHeight;
        RopeContent.Opacity = 0;
        Top = _hiddenTop;
        IsHitTestVisible = false;
        _windowAnimationRunning = false;
        _hotZone?.SetContentVisible(false);
    }

    public void PauseAutoHide()
    {
        _externalInteractionDepth++;
        if (_externalInteractionDepth == 1)
        {
            _visibility.BeginInteraction(DateTimeOffset.UtcNow);
        }
    }

    public void ResumeAutoHide()
    {
        if (_externalInteractionDepth == 0)
        {
            return;
        }

        _externalInteractionDepth--;
        if (_externalInteractionDepth == 0)
        {
            _visibility.EndInteraction(DateTimeOffset.UtcNow);
            if (_visibility.IsVisible)
            {
                _hideTimer.Start();
            }
        }
    }

    public void ApplySettings()
    {
        var wasVisible = _visibility.IsVisible;
        _hideTimer.Stop();
        _visibility = CreateVisibilityState();
        if (_externalInteractionDepth > 0 || _hoverInteractionDepth > 0)
        {
            _visibility.BeginInteraction(DateTimeOffset.UtcNow);
        }

        var failedHotkeys = _hotkeys.Register(_settings.Current);
        if (failedHotkeys.Count > 0)
        {
            ToastRequested?.Invoke(this, "部分快捷键未能注册，可能已被其他程序占用。");
        }

        if (wasVisible)
        {
            _visibility.Show(DateTimeOffset.UtcNow);
            _visibility.CompleteShow(DateTimeOffset.UtcNow);
            _hideTimer.Start();
        }
        else
        {
            _visibility.HideImmediately();
            HideImmediately();
        }
    }

    public async Task RefreshAsync()
    {
        if (_refreshInProgress)
        {
            _refreshRequested = true;
            return;
        }

        _refreshInProgress = true;
        try
        {
            var pendingHiddenId = _undoDelete.PendingImageId;
            var items = (await _library.GetRopeItemsAsync())
                .Where(item => item.Image.Id != pendingHiddenId && !_deletingInFlightIds.Contains(item.Image.Id))
                .OrderBy(item => item.SortPosition)
                .ToList();
            var newImageIds = _hasLoadedRope
                ? items
                    .Where(item => !_knownRopeImageIds.Contains(item.Image.Id)
                                   && !_returningFlightImageIds.Contains(item.Image.Id))
                    .Select(item => item.Image.Id)
                    .ToList()
                : [];
            var viewModels = new List<RopeImageViewModel>(items.Count);
            var unavailableThumbnailCount = 0;
            foreach (var item in items)
            {
                BitmapSource thumbnail;
                var unavailable = false;
                try
                {
                    thumbnail = await _library.GetThumbnailAsync(item.Image);
                }
                catch (Exception ex) when (IsUnavailableThumbnailError(ex))
                {
                    thumbnail = CreateUnavailableThumbnail();
                    unavailable = true;
                    unavailableThumbnailCount++;
                }

                viewModels.Add(new RopeImageViewModel(item, thumbnail, unavailable));
            }

            _knownRopeImageIds.Clear();
            _knownRopeImageIds.UnionWith(items.Select(item => item.Image.Id));
            _hasLoadedRope = true;
            foreach (var imageId in newImageIds)
            {
                _pendingHangImageIds.Add(imageId);
            }
            if (newImageIds.Count > 0)
            {
                // 最新的一张在最右侧；新图到达后把绳子滚到最右，让新卡片直接可见。
                _scrollToEndRequested = true;
            }

            _allRopeViewModels = viewModels;
            ApplyRopePresentation();
            EmptyState.Visibility = viewModels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (unavailableThumbnailCount > 0)
            {
                ToastRequested?.Invoke(
                    this,
                    $"{unavailableThumbnailCount} 张图片的缩略图不可用，原图记录已保留。");
            }

            await Dispatcher.InvokeAsync(PlayPendingHangAnimations, DispatcherPriority.Loaded);
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"刷新晾衣绳失败：{ex.Message}");
        }
        finally
        {
            _refreshInProgress = false;
            if (_refreshRequested)
            {
                _refreshRequested = false;
                _ = RefreshAsync();
            }
        }
    }

    private static bool IsUnavailableThumbnailError(Exception exception)
    {
        return exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException
            or InvalidOperationException
            or ArgumentException;
    }

    private static BitmapSource CreateUnavailableThumbnail()
    {
        var pixels = new byte[]
        {
            232, 236, 238, 255,
            226, 230, 232, 255,
            226, 230, 232, 255,
            219, 224, 226, 255,
        };
        var thumbnail = BitmapSource.Create(
            2,
            2,
            96,
            96,
            PixelFormats.Bgra32,
            null,
            pixels,
            8);
        thumbnail.Freeze();
        return thumbnail;
    }

    private RopeAutoHideStateMachine CreateVisibilityState()
    {
        return new RopeAutoHideStateMachine(
            _settings.Current.AutoHide,
            TimeSpan.FromSeconds(_settings.Current.AutoHideSeconds));
    }

    private void RopeWindow_Loaded(object sender, RoutedEventArgs e)
    {
        PositionOnActiveMonitor();
        EnsureHotZone();
        ShowRope();
    }

    private void RopeWindow_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WindowProc);
        _hotkeys.Attach(handle);
        var failedHotkeys = _hotkeys.Register(_settings.Current);
        if (failedHotkeys.Count > 0)
        {
            ToastRequested?.Invoke(this, "部分快捷键未能注册，可能已被其他程序占用。");
        }

        try
        {
            _clipboardMonitor.Attach(handle);
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"无法监听剪贴板：{ex.Message}");
        }
    }

    private void RopeWindow_Closed(object? sender, EventArgs e)
    {
        if (_undoDelete.PendingImageId is not null)
        {
            _ = CommitPendingDeleteAsync(silentToast: true);
        }

        CloseCardActionsDock(immediate: true);
        if (_hotZone is not null)
        {
            _hotZone.RevealRequested -= HotZone_RevealRequested;
            _hotZone.Close();
            _hotZone = null;
        }

        _source?.RemoveHook(WindowProc);
        _hideTimer.Stop();
        _holdHintTimer.Stop();
        _longPressTimer.Stop();
        _singleClickTimer.Stop();
        _scrollInteractionTimer.Stop();
        _hotkeys.Pressed -= Hotkeys_Pressed;
        _clipboardMonitor.ClipboardChanged -= ClipboardMonitor_ClipboardChanged;
        _library.RopeChanged -= Library_RopeChanged;
    }

    private nint WindowProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_hotkeys.ProcessWindowMessage(message, wParam))
        {
            handled = true;
            return 0;
        }

        if (_clipboardMonitor.ProcessWindowMessage(message))
        {
            handled = true;
            return 0;
        }

        if (message == NativeMethods.WmDisplayChange)
        {
            _ = Dispatcher.InvokeAsync(PositionOnActiveMonitor);
        }

        return 0;
    }

    private void Hotkeys_Pressed(object? sender, GlobalHotkey hotkey)
    {
        Dispatcher.InvokeAsync(() =>
        {
            switch (hotkey)
            {
                case GlobalHotkey.RegionScreenshot:
                    RegionScreenshotRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case GlobalHotkey.WindowScreenshot:
                    WindowScreenshotRequested?.Invoke(this, EventArgs.Empty);
                    break;
                case GlobalHotkey.PinClipboard:
                    PinClipboardRequested?.Invoke(this, EventArgs.Empty);
                    break;
            }
        });
    }

    private async void ClipboardMonitor_ClipboardChanged(object? sender, EventArgs e)
    {
        try
        {
            await _clipboardCapture.CaptureLatestAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"剪贴板收图失败：{ex.Message}");
        }
    }

    private void Library_RopeChanged(object? sender, EventArgs e)
    {
        Dispatcher.InvokeAsync(async () => await RefreshAsync());
    }

    private void HideTimer_Tick(object? sender, EventArgs e)
    {
        if (_visibility.Tick(DateTimeOffset.UtcNow))
        {
            _hideTimer.Stop();
            PlayReturnAnimation();
        }
    }

    private void RopeCard_MouseEnter(object sender, MouseEventArgs e)
    {
        BeginHoverInteraction();
        if (sender is Grid { DataContext: RopeImageViewModel hovered } && _actionItem?.Id == hovered.Id)
        {
            _actionDock?.NotifySourceCardMouseEnter();
        }

        if (sender is Grid { DataContext: RopeImageViewModel { IsDetached: true } })
        {
            return;
        }

        SetCardTrashVisibility(sender, visible: true);
        AnimateCardHover(sender, enlarged: true);
        if (sender is Grid card)
        {
            AnimateCardTilt(card, 0);
        }
    }

    private void RopeCard_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is Grid { DataContext: RopeImageViewModel leaving } && _actionItem?.Id == leaving.Id)
        {
            _actionDock?.NotifySourceCardMouseLeave();
        }

        if (sender is Grid { DataContext: RopeImageViewModel { IsDetached: true } })
        {
            EndHoverInteraction();
            return;
        }

        SetCardTrashVisibility(sender, visible: false);
        AnimateCardHover(sender, enlarged: false);
        if (sender is Grid card)
        {
            AnimateCardTilt(card, StaticTiltFor(card));
        }

        EndHoverInteraction();
    }

    private void AnimateCardHover(object sender, bool enlarged)
    {
        if (sender is not Grid card)
        {
            return;
        }

        var (scale, _) = EnsureCardVisualTransform(card);
        var target = enlarged ? HoverScale : 1;
        if (!ShouldAnimate)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = target;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(enlarged ? 140 : 120);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(
            ScaleTransform.ScaleXProperty,
            new DoubleAnimation(target, duration) { EasingFunction = easing });
        scale.BeginAnimation(
            ScaleTransform.ScaleYProperty,
            new DoubleAnimation(target, duration) { EasingFunction = easing });
    }

    private double HoverScale => TryFindResource("RopeHoverScale") is double value ? value : 1.035;

    private static double StaticTiltFor(FrameworkElement card)
    {
        return card.DataContext is RopeImageViewModel viewModel
            ? StaticTiltForId(viewModel.Id)
            : 0;
    }

    private static double StaticTiltForId(Guid id)
    {
        var bytes = id.ToByteArray();
        uint hash = 2166136261;
        foreach (var b in bytes)
        {
            hash ^= b;
            hash *= 16777619;
        }

        var maxAngle = Application.Current?.TryFindResource("RopeTiltDegrees") is double value ? value : 2.5;
        var magnitude = maxAngle * (0.64 + ((hash >> 5) & 7) * 0.048);
        return ((hash >> 9) & 1) == 0 ? magnitude : -magnitude;
    }

    private void RopeCard_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Grid card)
        {
            ApplyCardTilt(card, StaticTiltFor(card));
        }
    }

    private static void ApplyCardTilt(Grid card, double angle)
    {
        var (_, rotation) = EnsureCardVisualTransform(card);
        rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        rotation.Angle = angle;
    }

    private void AnimateCardTilt(Grid card, double target)
    {
        var (_, rotation) = EnsureCardVisualTransform(card);
        if (!ShouldAnimate)
        {
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            rotation.Angle = target;
            return;
        }

        rotation.BeginAnimation(
            RotateTransform.AngleProperty,
            new DoubleAnimation(target, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private static TranslateTransform EnsureCardTranslate(Grid card)
    {
        if (card.RenderTransform is TransformGroup group
            && group.Children.OfType<TranslateTransform>().FirstOrDefault() is { } existing)
        {
            return existing;
        }

        var created = new TranslateTransform();
        if (card.RenderTransform is TransformGroup target)
        {
            target.Children.Add(created);
        }
        else
        {
            var fallback = new TransformGroup();
            fallback.Children.Add(new ScaleTransform(1, 1));
            fallback.Children.Add(new RotateTransform());
            fallback.Children.Add(created);
            card.RenderTransform = fallback;
        }

        return created;
    }

    private static (ScaleTransform Scale, RotateTransform Rotation) EnsureCardVisualTransform(Grid card)
    {
        if (card.RenderTransform is TransformGroup existing
            && existing.Children.OfType<ScaleTransform>().FirstOrDefault() is { } existingScale
            && existing.Children.OfType<RotateTransform>().FirstOrDefault() is { } existingRotation)
        {
            return (existingScale, existingRotation);
        }

        var scale = new ScaleTransform(1, 1);
        var rotation = new RotateTransform();
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(rotation);
        card.RenderTransform = group;
        return (scale, rotation);
    }

    private void SetCardTrashVisibility(object sender, bool visible)
    {
        if (sender is not DependencyObject root)
        {
            return;
        }

        var button = FindTemplateElement<Button>(root, "CardTrashButton");
        if (button is null)
        {
            return;
        }

        button.BeginAnimation(UIElement.OpacityProperty, null);
        if (!ShouldAnimate)
        {
            button.Opacity = visible ? 1 : 0;
            button.IsHitTestVisible = visible;
            return;
        }

        button.IsHitTestVisible = visible;
        button.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(
                visible ? 1 : 0,
                TimeSpan.FromMilliseconds(visible ? 140 : 100))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void InteractiveArea_MouseEnter(object sender, MouseEventArgs e)
    {
        BeginHoverInteraction();
    }

    private void InteractiveArea_MouseLeave(object sender, MouseEventArgs e)
    {
        EndHoverInteraction();
    }

    private void BeginHoverInteraction()
    {
        _hoverInteractionDepth++;
        if (_hoverInteractionDepth == 1)
        {
            _visibility.BeginInteraction(DateTimeOffset.UtcNow);
        }
    }

    private void EndHoverInteraction()
    {
        if (_hoverInteractionDepth == 0)
        {
            return;
        }

        _hoverInteractionDepth--;
        if (_hoverInteractionDepth == 0)
        {
            _visibility.EndInteraction(DateTimeOffset.UtcNow);
            if (_visibility.IsVisible)
            {
                _hideTimer.Start();
            }
        }
    }

    public void MoveToMonitor(MonitorGeometry monitor)
    {
        var changed = _monitor is null
                      || _monitor.Handle != monitor.Handle
                      || Math.Abs(_monitor.Scale - monitor.Scale) > 0.01;
        if (!changed)
        {
            return;
        }

        StopRevealMotion(preserveCurrent: false);
        ApplyMonitorGeometry(monitor);
        if (_visibility.IsVisible)
        {
            Top = _visibleTop;
            RopeSlideTransform.Y = 0;
            RopeContent.Opacity = 1;
        }
        else
        {
            Top = _hiddenTop;
            RopeSlideTransform.Y = -ContentHeight;
            RopeContent.Opacity = 0;
        }
    }

    private void PositionOnActiveMonitor()
    {
        ApplyMonitorGeometry(ScreenGeometry.GetMonitorFromCursor());
        StopRevealMotion(preserveCurrent: false);
        if (_visibility.IsVisible)
        {
            Top = _visibleTop;
            RopeSlideTransform.Y = 0;
            RopeContent.Opacity = 1;
        }
        else
        {
            Top = _hiddenTop;
            RopeSlideTransform.Y = -ContentHeight;
            RopeContent.Opacity = 0;
        }
    }

    private void ApplyMonitorGeometry(MonitorGeometry monitor)
    {
        _monitor = monitor;
        var scale = monitor.Scale <= 0 ? 1 : monitor.Scale;
        _visibleTop = monitor.Bounds.Top / scale;
        _hiddenTop = _visibleTop - ContentHeight - 12;
        Left = monitor.Bounds.Left / scale;
        Width = monitor.Bounds.Width / scale;
        _hotZone?.PositionOn(monitor);
    }

    private void EnsureHotZone()
    {
        if (_hotZone is not null)
        {
            return;
        }

        _hotZone = new HotZoneWindow();
        _hotZone.RevealRequested += HotZone_RevealRequested;
        _hotZone.PositionOn(_monitor ?? ScreenGeometry.GetMonitorFromPoint(0, 0));
        _hotZone.Show();
    }

    private void HotZone_RevealRequested(object? sender, EventArgs e)
    {
        ShowRope();
    }

    private bool ShouldAnimate => _settings.Current.RopeAnimationEnabled && SystemParameters.ClientAreaAnimation;

    private void PlayDropAnimation()
    {
        var (currentY, currentOpacity) = StopRevealMotion(preserveCurrent: true);
        // 若此前窗口处于休眠隐藏位，先将窗口定位到顶部可视锚点并从顶部外侧滑入
        if (Top < _visibleTop - 1)
        {
            Top = _visibleTop;
            currentY = -ContentHeight;
            currentOpacity = 0;
            RopeSlideTransform.Y = currentY;
            RopeContent.Opacity = currentOpacity;
        }

        IsHitTestVisible = true;
        _windowAnimationRunning = true;
        _hotZone?.SetContentVisible(true);

        if (!ShouldAnimate)
        {
            RopeSlideTransform.Y = 0;
            RopeContent.Opacity = 1;
            _windowAnimationRunning = false;
            _visibility.CompleteShow(DateTimeOffset.UtcNow);
            PlayPendingHangAnimations();
            return;
        }

        var version = ++_animationVersion;
        var progressLeft = Math.Clamp(Math.Abs(currentY) / ContentHeight, 0.25, 1.0);
        var slideDuration = TimeSpan.FromMilliseconds(Math.Round(240 * progressLeft));
        var fadeDuration = TimeSpan.FromMilliseconds(Math.Max(60, Math.Round(120 * (1.0 - Math.Clamp(currentOpacity, 0, 1)))));

        var slideAnim = new DoubleAnimation(currentY, 0, slideDuration)
        {
            EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd,
        };
        var fadeAnim = new DoubleAnimation(currentOpacity, 1, fadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd,
        };

        slideAnim.Completed += (_, _) =>
        {
            if (version != _animationVersion)
            {
                return;
            }

            RopeSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
            RopeContent.BeginAnimation(UIElement.OpacityProperty, null);
            RopeSlideTransform.Y = 0;
            RopeContent.Opacity = 1;
            Top = _visibleTop;
            IsHitTestVisible = true;
            _windowAnimationRunning = false;
            _visibility.CompleteShow(DateTimeOffset.UtcNow);
            PlayRevealCardsSway();
            PlayPendingHangAnimations();
        };

        RopeContent.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
        RopeSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideAnim);
    }

    private void PlayReturnAnimation()
    {
        CloseCardActionsDock(immediate: true);
        var (currentY, currentOpacity) = StopRevealMotion(preserveCurrent: true);
        if (Top < _visibleTop - 1)
        {
            RopeSlideTransform.Y = -ContentHeight;
            RopeContent.Opacity = 0;
            _hotZone?.SetContentVisible(false);
            _windowAnimationRunning = false;
            _visibility.CompleteHide();
            return;
        }

        IsHitTestVisible = false;
        _windowAnimationRunning = true;

        if (!ShouldAnimate)
        {
            RopeSlideTransform.Y = -ContentHeight;
            RopeContent.Opacity = 0;
            Top = _hiddenTop;
            _hotZone?.SetContentVisible(false);
            _windowAnimationRunning = false;
            _visibility.CompleteHide();
            return;
        }

        var version = ++_animationVersion;
        var progressLeft = Math.Clamp(1.0 - (Math.Abs(currentY) / ContentHeight), 0.25, 1.0);
        var slideDuration = TimeSpan.FromMilliseconds(Math.Round(200 * progressLeft));
        var fadeDuration = TimeSpan.FromMilliseconds(Math.Max(70, Math.Round(175 * progressLeft)));

        var slideAnim = new DoubleAnimation(currentY, -ContentHeight, slideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.HoldEnd,
        };
        var fadeAnim = new DoubleAnimation(currentOpacity, 0, fadeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.HoldEnd,
        };

        slideAnim.Completed += (_, _) =>
        {
            if (version != _animationVersion)
            {
                return;
            }

            RopeSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
            RopeContent.BeginAnimation(UIElement.OpacityProperty, null);
            RopeSlideTransform.Y = -ContentHeight;
            RopeContent.Opacity = 0;
            Top = _hiddenTop;
            _hotZone?.SetContentVisible(false);
            _windowAnimationRunning = false;
            _visibility.CompleteHide();
        };

        RopeContent.BeginAnimation(UIElement.OpacityProperty, fadeAnim);
        RopeSlideTransform.BeginAnimation(TranslateTransform.YProperty, slideAnim);
    }

    private (double CurrentY, double CurrentOpacity) StopRevealMotion(bool preserveCurrent = false)
    {
        var currentY = RopeSlideTransform.Y;
        var currentOpacity = RopeContent.Opacity;
        _animationVersion++;
        BeginAnimation(TopProperty, null);
        RopeSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        RopeContent.BeginAnimation(UIElement.OpacityProperty, null);
        if (preserveCurrent)
        {
            RopeSlideTransform.Y = currentY;
            RopeContent.Opacity = currentOpacity;
        }

        return (currentY, currentOpacity);
    }

    /// <summary>
    /// 晾衣绳下滑到位瞬间，为挂在绳上的可见卡片叠加轻量阻尼摆动（±1.6°~2.3° 错相，300ms 衰减归稳）。
    /// </summary>
    private void PlayRevealCardsSway()
    {
        if (!ShouldAnimate || _visibleRopeItems.Count == 0)
        {
            return;
        }

        var viewport = Math.Max(1, RopeList.ActualWidth);
        var swayOrder = 0;
        foreach (var item in _visibleRopeItems)
        {
            if (_pendingHangImageIds.Contains(item.Id)
                || RopeList.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container
                || FindTemplateElement<Grid>(container, "RopeCardRoot") is not { } card
                || card.IsMouseOver)
            {
                continue;
            }

            // 仅对当前视口可见区内的卡片施加微晃，避免大列表无意义动画开销
            var posInList = container.TranslatePoint(new Point(0, 0), RopeList);
            if (posInList.X + container.ActualWidth < -24 || posInList.X > viewport + 24)
            {
                continue;
            }

            var restingTilt = StaticTiltForId(item.Id);
            var (_, rotation) = EnsureCardVisualTransform(card);
            var phaseDelay = TimeSpan.FromMilliseconds(Math.Min(72, swayOrder * 14));
            var direction = (swayOrder % 2 == 0) ? 1.0 : -1.0;
            var amplitude = 1.7 + ((swayOrder % 3) * 0.35);
            swayOrder++;

            var sway = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromMilliseconds(300),
                BeginTime = phaseDelay,
            };
            sway.KeyFrames.Add(new EasingDoubleKeyFrame(
                restingTilt + (direction * amplitude),
                KeyTime.FromTimeSpan(TimeSpan.Zero)));
            sway.KeyFrames.Add(new EasingDoubleKeyFrame(
                restingTilt - (direction * amplitude * 0.42),
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(125)),
                new CubicEase { EasingMode = EasingMode.EaseOut }));
            sway.KeyFrames.Add(new EasingDoubleKeyFrame(
                restingTilt + (direction * amplitude * 0.14),
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(215)),
                new CubicEase { EasingMode = EasingMode.EaseInOut }));
            sway.KeyFrames.Add(new EasingDoubleKeyFrame(
                restingTilt,
                KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
                new CubicEase { EasingMode = EasingMode.EaseOut }));
            rotation.BeginAnimation(RotateTransform.AngleProperty, sway);
        }
    }

    private void PlayPendingHangAnimations()
    {
        ScheduleStaticTiltSettle();
        if (!IsLoaded
            || !_visibility.IsVisible
            || _windowAnimationRunning
            || _pendingHangImageIds.Count == 0
            || RopeList.Items.Count == 0)
        {
            return;
        }

        if (!ShouldAnimate)
        {
            _pendingHangImageIds.Clear();
            _pendingCaptureFlights.Clear();
            return;
        }

        RopeList.UpdateLayout();
        var animationIndex = 0;
        foreach (var imageId in _pendingHangImageIds.ToList())
        {
            var item = RopeList.Items
                .OfType<RopeImageViewModel>()
                .FirstOrDefault(candidate => candidate.Id == imageId);
            if (item is null
                || RopeList.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container)
            {
                if (item is null)
                {
                    _pendingHangImageIds.Remove(imageId);
                    _pendingCaptureFlights.Remove(imageId);
                }

                continue;
            }

            _pendingHangImageIds.Remove(imageId);
            if (_pendingCaptureFlights.Remove(imageId, out var flightSpec)
                && _activeCaptureFlightCount < MaxConcurrentCaptureFlights)
            {
                LaunchCaptureScreenFlight(item, container, flightSpec);
                continue;
            }

            var delay = TimeSpan.FromMilliseconds(animationIndex++ * EntryStaggerMs);
            container.Opacity = 0;
            container.IsHitTestVisible = false;
            var card = FindTemplateElement<Grid>(container, "RopeCardRoot");
            TranslateTransform? fly = null;
            if (card is not null)
            {
                var restingTilt = StaticTiltFor(card);
                var (scale, rotation) = EnsureCardVisualTransform(card);
                fly = EnsureCardTranslate(card);

                // 剪贴板/导入等无选区来源：在绳子窗口内快速垂落并以同一套阻尼曲线回稳到静态倾角，无跳变。
                var startY = -Math.Clamp(card.ActualHeight + 24, 48, 110);
                var flyDuration = EntryFlyDuration;
                var flyY = new DoubleAnimationUsingKeyFrames
                {
                    Duration = flyDuration,
                    BeginTime = delay,
                    FillBehavior = FillBehavior.Stop,
                };
                flyY.KeyFrames.Add(new EasingDoubleKeyFrame(startY, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                flyY.KeyFrames.Add(new EasingDoubleKeyFrame(
                    3.6,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(270)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                flyY.KeyFrames.Add(new EasingDoubleKeyFrame(
                    -1.2,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(355)),
                    new CubicEase { EasingMode = EasingMode.EaseInOut }));
                flyY.KeyFrames.Add(new EasingDoubleKeyFrame(
                    0,
                    KeyTime.FromTimeSpan(flyDuration),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                fly.BeginAnimation(TranslateTransform.YProperty, flyY);
                flyY.Completed += (_, _) =>
                {
                    container.IsHitTestVisible = true;
                    ApplyCardTilt(card, restingTilt);
                };
                RestoreHitTestAfterDelay(container, delay + flyDuration + TimeSpan.FromMilliseconds(80));

                var sign = restingTilt >= 0 ? 1 : -1;
                var swing = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(560),
                    BeginTime = delay,
                };
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(restingTilt - (sign * 3.2), KeyTime.FromTimeSpan(TimeSpan.Zero)));
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    restingTilt + (sign * 1.5),
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(290)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    restingTilt - (sign * 0.45),
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(430)),
                    new CubicEase { EasingMode = EasingMode.EaseInOut }));
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    restingTilt,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(560)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                rotation.BeginAnimation(RotateTransform.AngleProperty, swing);

                var settle = new DoubleAnimation(1, flyDuration)
                {
                    BeginTime = delay,
                    From = 0.92,
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
            }

            var reveal = new DoubleAnimation(
                1,
                TimeSpan.FromMilliseconds(200))
            {
                BeginTime = delay,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            if (fly is null)
            {
                reveal.Completed += (_, _) => container.IsHitTestVisible = true;
            }

            container.BeginAnimation(OpacityProperty, reveal);
        }
    }

    private void ScheduleStaticTiltSettle()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1100),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ApplyStaticTiltsToVisibleCards();
        };
        timer.Start();
    }

    private void ApplyStaticTiltsToVisibleCards()
    {
        foreach (var item in RopeList.Items.OfType<RopeImageViewModel>())
        {
            if (RopeList.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container
                || FindTemplateElement<Grid>(container, "RopeCardRoot") is not { } card
                || card.IsMouseOver)
            {
                continue;
            }

            ApplyCardTilt(card, StaticTiltFor(card));
        }
    }

    private void RestoreHitTestAfterDelay(UIElement container, TimeSpan delay)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = delay < TimeSpan.FromMilliseconds(100)
                ? TimeSpan.FromMilliseconds(100)
                : delay,
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            container.IsHitTestVisible = true;
        };
        timer.Start();
    }

    private void ApplyRopePresentation()
    {
        if (_allRopeViewModels.Count == 0)
        {
            _visibleRopeItems.Clear();
            _scrollTarget = 0;
            _scrollToEndRequested = false;
            CardsPanel?.BeginAnimation(RopeCardsPanel.ScrollOffsetProperty, null);
            if (CardsPanel is { } emptyPanel)
            {
                emptyPanel.ScrollOffset = 0;
            }

            return;
        }

        var selectedId = (RopeList.SelectedItem as RopeImageViewModel)?.Id;
        SynchronizeVisibleItems(_allRopeViewModels);
        RopeList.Margin = new Thickness(86, 2, 86, 0);

        // 先让面板按新的一排卡片完成排布，再以面板实测的滚动范围为准。
        RopeList.UpdateLayout();
        var maximumScroll = CardsPanel?.MaxScroll ?? ComputeRowMetrics().MaxScroll;
        _scrollTarget = _scrollToEndRequested
            ? maximumScroll
            : Math.Clamp(_scrollTarget, 0, maximumScroll);
        _scrollToEndRequested = false;
        CardsPanel?.BeginAnimation(RopeCardsPanel.ScrollOffsetProperty, null);
        if (CardsPanel is { } panel)
        {
            panel.ScrollOffset = _scrollTarget;
        }


        if (selectedId is not null)
        {
            var selectedIndex = -1;
            for (var index = 0; index < _visibleRopeItems.Count; index++)
            {
                if (_visibleRopeItems[index].Id == selectedId)
                {
                    selectedIndex = index;
                    break;
                }
            }

            RopeList.SelectedIndex = selectedIndex;
        }

        if (RopeList.SelectedIndex < 0 && _visibleRopeItems.Count > 0)
        {
            RopeList.SelectedIndex = _visibleRopeItems.Count - 1;
        }

        SyncHoveredCardState();
    }

    /// <summary>
    /// 删除卡片后邻居滑入当前鼠标下方时 WPF 不会自动重发 MouseEnter，
    /// 主动同步当前鼠标命中的卡片悬停态，使右上角 × 按钮立即可点击，支持连续快速删除。
    /// </summary>
    private void SyncHoveredCardState()
    {
        Dispatcher.BeginInvoke(
            DispatcherPriority.Input,
            new Action(() =>
            {
                if (!IsLoaded || !_visibility.IsVisible)
                {
                    return;
                }

                foreach (var entry in _visibleRopeItems)
                {
                    if (RopeList.ItemContainerGenerator.ContainerFromItem(entry) is not ListBoxItem container
                        || FindTemplateElement<Grid>(container, "RopeCardRoot") is not { } card)
                    {
                        continue;
                    }

                    if (card.IsMouseOver && !entry.IsDetached)
                    {
                        SetCardTrashVisibility(card, visible: true);
                        AnimateCardHover(card, enlarged: true);
                        AnimateCardTilt(card, 0);
                    }
                }
            }));
    }

    private RopeCardsPanel? CardsPanel => _cardsPanel ??= FindDescendant<RopeCardsPanel>(RopeList);

    private RopeRowMetrics ComputeRowMetrics()
    {
        var available = RopeList.ActualWidth;
        if (double.IsNaN(available) || available <= 0)
        {
            available = Math.Max(0, Width - 172);
        }

        return RopeLayoutPolicy.Measure(
            _visibleRopeItems.Select(item => item.FrameWidth).ToList(),
            available,
            CardsPanel?.Spacing ?? RopeLayoutPolicy.DefaultSpacing);
    }

    private void ScrollToSelectedCard()
    {
        var index = RopeList.SelectedIndex;
        if (index < 0 || index >= _visibleRopeItems.Count)
        {
            return;
        }

        var metrics = ComputeRowMetrics();
        var left = metrics.Left;
        for (var candidate = 0; candidate < index; candidate++)
        {
            left += _visibleRopeItems[candidate].FrameWidth + (CardsPanel?.Spacing ?? RopeLayoutPolicy.DefaultSpacing);
        }

        var right = left + _visibleRopeItems[index].FrameWidth;
        var viewport = Math.Max(0, RopeList.ActualWidth);
        var viewLeft = left - _scrollTarget;
        if (viewLeft < 0)
        {
            _scrollTarget = Math.Clamp(_scrollTarget + viewLeft - 16, 0, metrics.MaxScroll);
        }
        else if (right - _scrollTarget > viewport)
        {
            _scrollTarget = Math.Clamp(_scrollTarget + right - viewport + 16, 0, metrics.MaxScroll);
        }
        else
        {
            return;
        }

        AnimateScroll(_scrollTarget);
    }

    private void AnimateScroll(double target)
    {
        var panel = CardsPanel;
        if (panel is null)
        {
            return;
        }

        var from = panel.ScrollOffset;
        panel.BeginAnimation(RopeCardsPanel.ScrollOffsetProperty, null);
        if (Math.Abs(from - target) < 0.5)
        {
            return;
        }

        if (!ShouldAnimate)
        {
            panel.ScrollOffset = target;
            return;
        }

        panel.BeginAnimation(
            RopeCardsPanel.ScrollOffsetProperty,
            new DoubleAnimation(from, target, ScrollAnimationDuration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void SynchronizeVisibleItems(IReadOnlyList<RopeImageViewModel> target)
    {
        for (var index = _visibleRopeItems.Count - 1; index >= 0; index--)
        {
            if (target.All(item => item.Id != _visibleRopeItems[index].Id))
            {
                _visibleRopeItems.RemoveAt(index);
            }
        }

        for (var index = 0; index < target.Count; index++)
        {
            var desired = target[index];
            var existing = -1;
            for (var candidate = index; candidate < _visibleRopeItems.Count; candidate++)
            {
                if (_visibleRopeItems[candidate].Id == desired.Id)
                {
                    existing = candidate;
                    break;
                }
            }

            if (existing < 0)
            {
                _visibleRopeItems.Insert(index, desired);
                continue;
            }

            if (existing != index)
            {
                _visibleRopeItems.Move(existing, index);
            }

            if (_visibleRopeItems[index].Id == desired.Id)
            {
                // 同一张图在多次刷新间保持同一个视图模型实例，避免列表容器被重建；
                // 但当取下/归位状态或缩略图可用性变化时，替换实例以驱动占位 UI 立即切换。
                if ((_visibleRopeItems[index].ThumbnailUnavailable && !desired.ThumbnailUnavailable)
                    || _visibleRopeItems[index].IsDetached != desired.IsDetached)
                {
                    _visibleRopeItems[index] = desired;
                }

                continue;
            }

            _visibleRopeItems[index] = desired;
        }
    }

    private void RopeList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _holdHintTimer.Stop();
        _longPressTimer.Stop();
        HideHoldHint();
        _dragging = false;
        _detaching = false;
        _longPressTriggered = false;
        _doubleClickTriggered = e.ClickCount > 1;

        if (FindTaggedAncestor(e.OriginalSource as DependencyObject, "Delete") is not null
            || FindTaggedAncestor(e.OriginalSource as DependencyObject, "Detach") is not null)
        {
            CancelPendingSingleClick();
            _pressedItem = null;
            return;
        }

        _pressedItem = FindItem(e.OriginalSource as DependencyObject);
        _pressPosition = e.GetPosition(this);

        if (_pressedItem is null || _pressedItem.IsDetached)
        {
            _pressedItem = null;
            return;
        }

        RopeList.SelectedItem = _pressedItem;
        StopCardMotion(_pressedItem);
        Activate();
        RopeList.Focus();
        if (_doubleClickTriggered)
        {
            // 双击的按下事件必须继续冒泡，ListBox 才会触发 MouseDoubleClick；
            // 这里只取消单击等待与长按计时，避免与双击预览冲突。
            CancelPendingSingleClick();
            _holdHintTimer.Stop();
            _longPressTimer.Stop();
            return;
        }

        _holdHintTimer.Start();
        _longPressTimer.Start();
    }

    private void RopeList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _holdHintTimer.Stop();
        _longPressTimer.Stop();
        HideHoldHint();

        if (_detaching)
        {
            _pinPressActive = false;
            CompleteDetach();
            e.Handled = true;
            return;
        }

        if (_pinPressActive)
        {
            _pinPressActive = false;
            CancelPendingSingleClick();
            _pressedItem = null;
            e.Handled = true;
            return;
        }

        if (_dragging || _longPressTriggered || _doubleClickTriggered || _pressedItem is null)
        {
            if (_longPressTriggered && !_dragging && _pressedItem is not null)
            {
                EditRequested?.Invoke(this, _pressedItem.Item.Image);
                e.Handled = true;
            }

            _pressedItem = null;
            return;
        }

        CancelPendingSingleClick();
        _pendingSingleClickItem = _pressedItem;
        _singleClickTimer.Start();
        _pressedItem = null;
    }

    private void RopeList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        CloseCardActionsDock();
        if (_dragging || _detaching || _allRopeViewModels.Count == 0)
        {
            return;
        }

        HoldAutoHideForScrolling();

        var maximumScroll = CardsPanel?.MaxScroll ?? ComputeRowMetrics().MaxScroll;
        if (maximumScroll <= 0)
        {
            e.Handled = true;
            return;
        }

        var rawTarget = _scrollTarget - e.Delta;
        if (rawTarget < 0 || rawTarget > maximumScroll)
        {
            PlayEdgeBounce(rawTarget < 0 ? 1 : -1);
        }

        _scrollTarget = Math.Clamp(rawTarget, 0, maximumScroll);
        AnimateScroll(_scrollTarget);
        e.Handled = true;
    }

    private void PlayEdgeBounce(int direction)
    {
        if (!ShouldAnimate)
        {
            return;
        }

        var bounce = new DoubleAnimationUsingKeyFrames
        {
            Duration = EdgeBounceDuration,
        };
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(
            0,
            KeyTime.FromTimeSpan(TimeSpan.Zero)));
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(
            7 * direction,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        bounce.KeyFrames.Add(new EasingDoubleKeyFrame(
            0,
            KeyTime.FromTimeSpan(EdgeBounceDuration),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        _bounceTransform.BeginAnimation(TranslateTransform.XProperty, bounce);
    }

    private void HoldAutoHideForScrolling()
    {
        if (!_scrollInteractionActive)
        {
            _scrollInteractionActive = true;
            PauseAutoHide();
        }

        _scrollInteractionTimer.Stop();
        _scrollInteractionTimer.Start();
    }

    private void ScrollInteractionTimer_Tick(object? sender, EventArgs e)
    {
        _scrollInteractionTimer.Stop();
        EndScrollInteraction();
    }

    private void EndScrollInteraction()
    {
        if (!_scrollInteractionActive)
        {
            return;
        }

        _scrollInteractionActive = false;
        _scrollInteractionTimer.Stop();
        ResumeAutoHide();
    }

    private void RopeList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        CancelPendingSingleClick();
        var item = FindItem(e.OriginalSource as DependencyObject);
        if (item is null || item.IsDetached)
        {
            return;
        }

        PreviewRequested?.Invoke(this, item.Item.Image);
        e.Handled = true;
    }

    private void SingleClickTimer_Tick(object? sender, EventArgs e)
    {
        _singleClickTimer.Stop();
        var item = _pendingSingleClickItem;
        _pendingSingleClickItem = null;
        if (item is not null)
        {
            CopyItem(item);
        }
    }

    private void CancelPendingSingleClick()
    {
        _singleClickTimer.Stop();
        _pendingSingleClickItem = null;
    }

    private void CancelPointerGesture()
    {
        _holdHintTimer.Stop();
        _longPressTimer.Stop();
        HideHoldHint();
        if (_dragContainer is not null)
        {
            _dragContainer.RenderTransform = null;
            _dragContainer.Opacity = 1;
        }

        if (RopeList.IsMouseCaptured)
        {
            RopeList.ReleaseMouseCapture();
        }

        _dragContainer = null;
        _detachTransform = null;
        _dragging = false;
        _detaching = false;
        _longPressTriggered = false;
        _doubleClickTriggered = false;
        _pinPressActive = false;
        if (_pressedPin is not null)
        {
            AnimateClothespin(_pressedPin, pressed: false);
            _pressedPin = null;
        }

        _pressedItem = null;
        DetachHint.Visibility = Visibility.Collapsed;
        CloseDetachGhost();
    }

    private void CloseDetachGhost()
    {
        if (_detachGhost is null)
        {
            return;
        }

        _detachGhost.Close();
        _detachGhost = null;
    }

    private void RopeList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var current = e.GetPosition(this);
        if (_detaching)
        {
            UpdateDetachVisual(current);
            return;
        }

        if (_pressedItem is null || _dragging)
        {
            return;
        }

        if (_pinPressActive)
        {
            _pinPressActive = false;
            _longPressTimer.Stop();
            _holdHintTimer.Stop();
            HideHoldHint();
            BeginDetachDrag(current);
            return;
        }

        if (Math.Abs(current.X - _pressPosition.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(current.Y - _pressPosition.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _longPressTimer.Stop();
        _holdHintTimer.Stop();
        HideHoldHint();

        if (_longPressTriggered)
        {
            BeginDetachDrag(current);
            return;
        }

        _dragging = true;
        CloseCardActionsDock(immediate: true);
        _visibility.BeginInteraction(DateTimeOffset.UtcNow);
        var container = RopeList.ItemContainerGenerator.ContainerFromItem(_pressedItem) as ListBoxItem;
        if (container is not null)
        {
            container.Opacity = 0.55;
        }

        try
        {
            var data = new DataObject();
            data.SetData(RopeDragFormat, _pressedItem.Item.Id);
            data.SetData(DataFormats.FileDrop, new[] { _pressedItem.Item.Image.FilePath });
            data.SetData(
                "Preferred DropEffect",
                new MemoryStream(BitConverter.GetBytes(1)));
            DragDrop.DoDragDrop(
                RopeList,
                data,
                DragDropEffects.Copy);
        }
        finally
        {
            if (container is not null)
            {
                container.Opacity = 1;
            }

            _visibility.EndInteraction(DateTimeOffset.UtcNow);
            _pressedItem = null;
        }
    }

    private void LongPressTimer_Tick(object? sender, EventArgs e)
    {
        _longPressTimer.Stop();
        _holdHintTimer.Stop();
        if (_pressedItem is null || _dragging || _detaching)
        {
            return;
        }

        _longPressTriggered = true;
        var container = RopeList.ItemContainerGenerator.ContainerFromItem(_pressedItem) as ListBoxItem;
        var holdText = FindTemplateElement<TextBlock>(container, "HoldHintText");
        if (holdText is not null)
        {
            holdText.Text = "松开编辑，拖动取下";
        }
    }

    private void HoldHintTimer_Tick(object? sender, EventArgs e)
    {
        _holdHintTimer.Stop();
        if (_pressedItem is null)
        {
            return;
        }

        var container = RopeList.ItemContainerGenerator.ContainerFromItem(_pressedItem) as ListBoxItem;
        var holdText = FindTemplateElement<TextBlock>(container, "HoldHintText");
        if (holdText is not null)
        {
            holdText.Text = _longPressTriggered ? "松开编辑，拖动取下" : "按住拖动可取下";
        }

        _activeHoldHint = FindTemplateElement<Border>(container, "HoldHint");
        if (_activeHoldHint is null)
        {
            return;
        }

        _activeHoldHint.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(120))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }


    private void BeginDetachDrag(Point current)
    {
        if (_pressedItem is null)
        {
            return;
        }

        CloseCardActionsDock(immediate: true);
        StopCardMotion(_pressedItem);
        _dragging = true;
        _detaching = true;
        _visibility.BeginInteraction(DateTimeOffset.UtcNow);
        _dragContainer = RopeList.ItemContainerGenerator.ContainerFromItem(_pressedItem) as ListBoxItem;
        if (_dragContainer is not null)
        {
            _detachTransform = new TranslateTransform();
            _dragContainer.RenderTransform = _detachTransform;
            _dragContainer.Opacity = 0.82;
        }

        DetachHint.Visibility = Visibility.Visible;
        RopeList.CaptureMouse();
        var dpi = VisualTreeHelper.GetDpi(this);
        _detachGhost = new DetachGhostWindow(_pressedItem.Thumbnail, dpi.DpiScaleX, dpi.DpiScaleY);
        _detachGhost.Show();
        UpdateDetachVisual(current);
    }

    private void UpdateDetachVisual(Point current)
    {
        _detachGhost?.MoveTo(PointToScreen(current));

        if (_detachTransform is null)
        {
            return;
        }

        _detachTransform.X = current.X - _pressPosition.X;
        _detachTransform.Y = current.Y - _pressPosition.Y;
    }

    private async void CompleteDetach()
    {
        var item = _pressedItem;
        var releasePoint = Mouse.GetPosition(RopeContent);
        var ghostBounds = _detachGhost?.TryGetScreenBoundsPixels();
        RopeList.ReleaseMouseCapture();
        DetachHint.Visibility = Visibility.Collapsed;
        CloseDetachGhost();
        if (_dragContainer is not null)
        {
            _dragContainer.RenderTransform = null;
            _dragContainer.Opacity = 1;
        }

        _dragContainer = null;
        _detachTransform = null;
        _detaching = false;
        _dragging = false;
        _pinPressActive = false;
        if (_pressedPin is not null)
        {
            AnimateClothespin(_pressedPin, pressed: false);
            _pressedPin = null;
        }

        _pressedItem = null;
        _visibility.EndInteraction(DateTimeOffset.UtcNow);

        if (item is null)
        {
            return;
        }

        var insideRope = releasePoint.X >= 0
                         && releasePoint.X <= RopeContent.ActualWidth
                         && releasePoint.Y >= 0
                         && releasePoint.Y <= RopeContent.ActualHeight;
        var pulledDown = releasePoint.Y - _pressPosition.Y > 34;
        if (insideRope && !pulledDown)
        {
            var target = FindItem(
                RopeList.InputHitTest(Mouse.GetPosition(RopeList)) as DependencyObject);
            if (target is not null && target.Id != item.Id)
            {
                await _library.MoveRopeItemAsync(
                    item.Item.Id,
                    RopeList.Items.IndexOf(target));
            }

            return;
        }

        var (screenX, screenY) = ScreenGeometry.GetCursorPosition();
        var originBounds = ghostBounds ?? TryGetCardPhotoScreenRectPixels(item.Id);
        DetachRequested?.Invoke(
            this,
            new RopeDetachRequest(item.Item.Image, screenX, screenY, StaticTiltForId(item.Id), originBounds));
    }

    private void RopeList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || RopeList.Items.Count == 0)
        {
            return;
        }

        var direction = e.Key == Key.Left ? -1 : 1;
        RopeList.SelectedIndex = Math.Clamp(RopeList.SelectedIndex + direction, 0, RopeList.Items.Count - 1);
        ScrollToSelectedCard();
        e.Handled = true;
    }

    private async void ExpandedSurface_Drop(object sender, DragEventArgs e)
    {
        _visibility.BeginInteraction(DateTimeOffset.UtcNow);
        DropHint.Visibility = Visibility.Collapsed;
        try
        {
            if (e.Data.GetDataPresent(RopeDragFormat)
                && e.Data.GetData(RopeDragFormat) is Guid ropeItemId)
            {
                var target = FindItem(e.OriginalSource as DependencyObject);
                var targetIndex = target is null ? RopeList.Items.Count - 1 : RopeList.Items.IndexOf(target);
                await _library.MoveRopeItemAsync(ropeItemId, targetIndex);
                e.Effects = DragDropEffects.Copy;
                return;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop)
                && e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var file in files.Where(IsSupportedImage))
                {
                    await _library.ImportFileAsync(file);
                }

                e.Effects = DragDropEffects.Copy;
            }
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"导入失败：{ex.Message}");
        }
        finally
        {
            _visibility.EndInteraction(DateTimeOffset.UtcNow);
            e.Handled = true;
        }
    }

    private void ExpandedSurface_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(RopeDragFormat))
        {
            var target = FindItem(e.OriginalSource as DependencyObject)
                         ?? RopeList.Items.OfType<RopeImageViewModel>().LastOrDefault();
            if (target is not null)
            {
                RopeList.SelectedItem = target;
                RopeList.ScrollIntoView(target);
            }

            DropHint.Visibility = Visibility.Collapsed;
            e.Effects = DragDropEffects.Copy;
        }
        else
        {
            DropHint.Visibility = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? Visibility.Visible
                : Visibility.Collapsed;
            e.Effects = DragDropEffects.Copy;
        }

        e.Handled = true;
    }

    private void RopeContent_DragLeave(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
    }

    private async void MissingFileTimer_Tick(object? sender, EventArgs e) =>
        await PruneMissingFilesAsync();

    private async Task PruneMissingFilesAsync()
    {
        if (_detaching || _dragging)
        {
            return;
        }

        var removed = await _library.PruneMissingAssetsAsync();
        if (removed <= 0)
        {
            return;
        }

        await RefreshAsync();
        ToastRequested?.Invoke(this, $"已移除 {removed} 张文件不存在的图片");
    }

    private async void CopyItem(RopeImageViewModel item)
    {
        try
        {
            var image = await _library.LoadFullImageAsync(item.Item.Image);
            _clipboard.CopyImage(image);
            ToastRequested?.Invoke(this, "已复制原图");
        }
        catch (FileNotFoundException)
        {
            await PruneMissingFilesAsync();
            ToastRequested?.Invoke(this, "图片文件已被删除，已移除卡片");
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"复制失败：{ex.Message}");
        }
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not RopeImageViewModel item)
        {
            return;
        }

        _holdHintTimer.Stop();
        _longPressTimer.Stop();
        HideHoldHint();
        _pressedItem = null;
        RequestDelete(item);
    }

    private void RequestDelete(RopeImageViewModel item)
    {
        // 先将上一张待提交删除推入后台落盘，绝不 await 阻塞当前第二张卡片的即时乐观移除
        if (_undoDelete.PendingImageId is not null)
        {
            _ = CommitPendingDeleteAsync(silentToast: true);
        }

        if (!_undoDelete.Begin(item.Item.Image.Id))
        {
            return;
        }

        _pendingDelete = item;
        var imageId = item.Item.Image.Id;
        for (var index = _visibleRopeItems.Count - 1; index >= 0; index--)
        {
            if (_visibleRopeItems[index].Id == imageId)
            {
                _visibleRopeItems.RemoveAt(index);
            }
        }

        _allRopeViewModels = _allRopeViewModels
            .Where(viewModel => viewModel.Id != imageId)
            .ToList();
        EmptyState.Visibility = _allRopeViewModels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyRopePresentation();

        UndoToastRequested?.Invoke(
            "已移入回收站",
            () => UndoDelete(imageId));

        _deleteCommitTimer.Stop();
        _deleteCommitTimer.Start();
    }

    private async void UndoDelete(Guid imageId)
    {
        if (!_undoDelete.TryUndo(imageId))
        {
            return;
        }

        _deleteCommitTimer.Stop();
        _pendingDelete = null;
        await RefreshAsync();
        ToastRequested?.Invoke(this, "已恢复");
    }

    private async void DeleteCommitTimer_Tick(object? sender, EventArgs e)
    {
        await CommitPendingDeleteAsync(silentToast: true);
    }

    private async Task CommitPendingDeleteAsync(bool silentToast = false)
    {
        _deleteCommitTimer.Stop();
        var imageId = _undoDelete.TakePending();
        var item = _pendingDelete;
        _pendingDelete = null;
        if (imageId is null || item is null)
        {
            return;
        }

        _deletingInFlightIds.Add(imageId.Value);
        try
        {
            await _library.DeleteAssetsAsync([item.Item.Image]);
            if (!silentToast)
            {
                ToastRequested?.Invoke(this, "已移入回收站");
            }
        }
        catch (FileNotFoundException)
        {
            await PruneMissingFilesAsync();
            ToastRequested?.Invoke(this, "图片文件已被删除，已移除卡片");
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"删除失败：{ex.Message}");
            await RefreshAsync();
        }
        finally
        {
            _deletingInFlightIds.Remove(imageId.Value);
        }
    }

    private void Clothespin_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RopeImageViewModel { IsDetached: false } item } pin)
        {
            return;
        }

        _pinPressActive = true;
        _pressedPin = pin;
        _pressedItem = item;
        _pressPosition = e.GetPosition(this);
        RopeList.SelectedItem = item;
        Activate();
        RopeList.Focus();
        RopeList.CaptureMouse();
        AnimateClothespin(pin, pressed: true);
        e.Handled = true;
    }

    private void Clothespin_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement pin)
        {
            AnimateClothespin(pin, pressed: false);
        }

        if (!_pinPressActive)
        {
            return;
        }

        _pinPressActive = false;
        _pressedPin = null;
        if (!_detaching)
        {
            _pressedItem = null;
        }

        e.Handled = true;
    }

    private void AnimateClothespin(FrameworkElement pin, bool pressed)
    {
        var scale = pin.RenderTransform as ScaleTransform;
        if (scale is null)
        {
            scale = new ScaleTransform(1, 1);
            pin.RenderTransformOrigin = new Point(0.5, 0.5);
            pin.RenderTransform = scale;
        }

        var target = pressed ? 0.93 : 1;
        if (!ShouldAnimate)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            scale.ScaleX = scale.ScaleY = target;
            return;
        }

        var duration = TimeSpan.FromMilliseconds(120);
        var easing = new CubicEase { EasingMode = EasingMode.EaseOut };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(target, duration) { EasingFunction = easing });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(target, duration) { EasingFunction = easing });
    }

    private void RopeImage_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: RopeImageViewModel { IsDetached: false } item })
        {
            _holdHintTimer.Stop();
            _longPressTimer.Stop();
            HideHoldHint();
            _pressedItem = null;
            ShowCardActions(item);
            e.Handled = true;
        }
    }

    private void ShowCardActions(RopeImageViewModel item)
    {
        CloseCardActionsDock(immediate: true);
        _actionItem = item;

        var cardRect = TryGetCardPhotoScreenRectPixels(item.Id) ?? Rect.Empty;
        var (cx, cy) = ScreenGeometry.GetCursorPosition();
        var dock = new CardActionDockWindow(() => IsPointerOverCard(item.Id));
        _actionDock = dock;
        PauseAutoHide();

        dock.ActionSelected += (_, action) => ExecuteCardAction(item, action);
        dock.Closed += (_, _) =>
        {
            if (ReferenceEquals(_actionDock, dock))
            {
                _actionDock = null;
                _actionItem = null;
            }

            ResumeAutoHide();
        };
        dock.ShowNearCard(cardRect, new Point(cx, cy));
    }

    private void CloseCardActionsDock(bool immediate = false)
    {
        if (_actionDock is null)
        {
            return;
        }

        var dock = _actionDock;
        dock.Dismiss(immediate);
    }

    private bool IsPointerOverCard(Guid imageId)
    {
        var item = _visibleRopeItems.FirstOrDefault(candidate => candidate.Id == imageId);
        return item is not null
               && RopeList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem { IsMouseOver: true };
    }

    private void ExecuteCardAction(RopeImageViewModel item, string action)
    {
        switch (action)
        {
            case "preview":
                PreviewRequested?.Invoke(this, item.Item.Image);
                break;
            case "edit":
                EditRequested?.Invoke(this, item.Item.Image);
                break;
            case "copy":
                CopyItem(item);
                break;
            case "save-as":
                SaveImageAs(item);
                break;
            case "reveal":
                RevealInExplorer(item);
                break;
            case "detach":
                DetachCardBelowSlot(item);
                break;
            case "pin":
                PinRequested?.Invoke(this, item.Item.Image);
                break;
            case "delete":
                RequestDelete(item);
                break;
        }
    }

    private void SaveImageAs(RopeImageViewModel item)
    {
        var sourcePath = item.Item.Image.FilePath;
        if (!File.Exists(sourcePath))
        {
            ToastRequested?.Invoke(this, "原图文件不存在，无法另存为");
            return;
        }

        PauseAutoHide();
        try
        {
            var ext = Path.GetExtension(sourcePath);
            if (string.IsNullOrWhiteSpace(ext))
            {
                ext = ".png";
            }

            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = "另存图片为",
                FileName = Path.GetFileName(sourcePath),
                DefaultExt = ext,
                Filter = "PNG 图片 (*.png)|*.png|JPEG 图片 (*.jpg;*.jpeg)|*.jpg;*.jpeg|所有文件 (*.*)|*.*",
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            var destExt = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (destExt is ".jpg" or ".jpeg" && !string.Equals(ext, destExt, StringComparison.OrdinalIgnoreCase))
            {
                var bitmap = ImageCodec.Load(sourcePath);
                var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = File.Create(dialog.FileName);
                encoder.Save(stream);
            }
            else
            {
                File.Copy(sourcePath, dialog.FileName, overwrite: true);
            }

            ToastRequested?.Invoke(this, "已另存图片");
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"另存失败：{ex.Message}");
        }
        finally
        {
            ResumeAutoHide();
        }
    }

    private void RevealInExplorer(RopeImageViewModel item)
    {
        var path = item.Item.Image.FilePath;
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
                {
                    UseShellExecute = true,
                });
            }
            else if (Path.GetDirectoryName(path) is { } folder && Directory.Exists(folder))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"")
                {
                    UseShellExecute = true,
                });
            }
            else
            {
                ToastRequested?.Invoke(this, "图片所在路径不存在");
            }
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"打开文件位置失败：{ex.Message}");
        }
    }

    private void DetachCardBelowSlot(RopeImageViewModel item)
    {
        var rect = TryGetCardPhotoScreenRectPixels(item.Id);
        var monitor = _monitor ?? ScreenGeometry.GetMonitorFromCursor();
        int dropX;
        int dropY;
        if (rect is { Width: > 0 } slot)
        {
            dropX = (int)Math.Round(slot.X + (slot.Width / 2));
            dropY = (int)Math.Round(slot.Bottom + (116 * monitor.Scale));
        }
        else
        {
            var cursor = ScreenGeometry.GetCursorPosition();
            dropX = cursor.X;
            dropY = cursor.Y + (int)Math.Round(96 * monitor.Scale);
        }

        DetachRequested?.Invoke(
            this,
            new RopeDetachRequest(item.Item.Image, dropX, dropY, StaticTiltForId(item.Id), rect));
    }

    private void BasketButton_Click(object sender, RoutedEventArgs e)
    {
        LibraryRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private static FrameworkElement? FindTaggedAncestor(
        DependencyObject? source,
        string tag)
    {
        while (source is not null)
        {
            if (source is FrameworkElement element
                && string.Equals(element.Tag as string, tag, StringComparison.Ordinal))
            {
                return element;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private RopeImageViewModel? FindItem(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement element && element.DataContext is RopeImageViewModel item)
            {
                return item;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private void HideHoldHint()
    {
        if (_activeHoldHint is null)
        {
            return;
        }

        _activeHoldHint.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(90))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        _activeHoldHint = null;
    }

    private void StopCardMotion(RopeImageViewModel item)
    {
        if (RopeList.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container)
        {
            return;
        }

        var card = FindTemplateElement<Grid>(container, "RopeCardRoot");
        if (card?.RenderTransform is not TransformGroup group)
        {
            return;
        }

        if (group.Children.OfType<RotateTransform>().FirstOrDefault() is { } rotation)
        {
            rotation.BeginAnimation(RotateTransform.AngleProperty, null);
            rotation.Angle = 0;
        }

        if (group.Children.OfType<TranslateTransform>().FirstOrDefault() is { } translate)
        {
            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.X = 0;
            translate.Y = 0;
        }
    }

    private static T? FindDescendant<T>(DependencyObject? root)
        where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? FindTemplateElement<T>(DependencyObject? root, string name)
        where T : FrameworkElement
    {
        if (root is null)
        {
            return null;
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T element && element.Name == name)
            {
                return element;
            }

            var nested = FindTemplateElement<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool IsSupportedImage(string path)
    {
        return Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".tif" or ".tiff";
    }

    public void RevealImmediatelyForIncomingCapture()
    {
        EnsureRevealedImmediatelyForFlight();
    }

    public async Task PlayCaptureFlightImmediateAsync(
        Guid imageId,
        BitmapSource sourceImage,
        Rect originScreenPixels,
        MonitorGeometry monitor)
    {
        QueueCaptureFlight(imageId, sourceImage, originScreenPixels, monitor);
        EnsureRevealedImmediatelyForFlight();
        await RefreshAsync();
        PlayPendingHangAnimations();
    }

    public void QueueCaptureFlight(
        Guid imageId,
        BitmapSource sourceImage,
        Rect originScreenPixels,
        MonitorGeometry monitor)
    {
        _pendingCaptureFlights[imageId] = new PendingCaptureFlight(sourceImage, originScreenPixels, monitor);
    }

    private void LaunchCaptureScreenFlight(
        RopeImageViewModel item,
        ListBoxItem container,
        PendingCaptureFlight spec)
    {
        var imageId = item.Id;
        var restingTilt = StaticTiltForId(imageId);
        container.BeginAnimation(OpacityProperty, null);
        container.Opacity = 0;
        container.IsHitTestVisible = false;

        if (FindTemplateElement<Grid>(container, "RopeCardRoot") is { } initialCard)
        {
            ApplyCardTilt(initialCard, restingTilt);
        }

        _activeCaptureFlightCount++;
        var landedHandled = false;
        var flight = new CardFlightWindow(
            spec.Monitor,
            spec.Source,
            spec.OriginScreenPixels,
            () => TryGetCardPhotoScreenRectPixels(imageId),
            startTilt: 0,
            targetTilt: restingTilt,
            startWithChrome: false,
            onLanded: () =>
            {
                if (landedHandled)
                {
                    return;
                }

                landedHandled = true;
                _activeCaptureFlightCount = Math.Max(0, _activeCaptureFlightCount - 1);
                if (RopeList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem liveContainer)
                {
                    liveContainer.BeginAnimation(OpacityProperty, null);
                    liveContainer.Opacity = 1;
                    liveContainer.IsHitTestVisible = true;
                }

                PlayCardLandingDamping(imageId, restingTilt);
            },
            duration: TimeSpan.FromMilliseconds(320));
        flight.Show();
        RestoreHitTestAfterDelay(container, TimeSpan.FromMilliseconds(520));
    }

    private sealed record PendingCaptureFlight(
        BitmapSource Source,
        Rect OriginScreenPixels,
        MonitorGeometry Monitor);

    public async Task ReturnDetachedCardAsync(
        ImageAsset asset,
        BitmapSource picture,
        Rect returnBoundsPixels,
        double startTiltDegrees,
        bool hasReservedRopeSlot)
    {
        _returningFlightImageIds.Add(asset.Id);
        PauseAutoHide();
        try
        {
            var originCenterX = returnBoundsPixels.Width > 0
                ? (int)Math.Round(returnBoundsPixels.X + (returnBoundsPixels.Width / 2))
                : ScreenGeometry.GetCursorPosition().X;
            var originCenterY = returnBoundsPixels.Height > 0
                ? (int)Math.Round(returnBoundsPixels.Y + (returnBoundsPixels.Height / 2))
                : ScreenGeometry.GetCursorPosition().Y;
            var monitor = ScreenGeometry.GetMonitorFromPoint(originCenterX, originCenterY);
            MoveToMonitor(monitor);

            if (!hasReservedRopeSlot)
            {
                await _library.PromoteToRopeAsync(asset);
            }

            EnsureRevealedImmediatelyForFlight();
            await RefreshAsync();
            _pendingHangImageIds.Remove(asset.Id);
            ScrollCardIntoViewportImmediate(asset.Id);

            if (!ShouldAnimate || returnBoundsPixels.Width <= 2 || returnBoundsPixels.Height <= 2)
            {
                if (hasReservedRopeSlot)
                {
                    await _library.ReattachToRopeAsync(asset.Id);
                }

                await RefreshAsync();
                return;
            }

            var targetTilt = StaticTiltForId(asset.Id);
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var flight = new CardFlightWindow(
                monitor,
                picture,
                returnBoundsPixels,
                () => TryGetCardPhotoScreenRectPixels(asset.Id),
                startTiltDegrees,
                targetTilt,
                startWithChrome: true,
                onLanded: () => tcs.TrySetResult(),
                duration: TimeSpan.FromMilliseconds(330));
            flight.Show();
            await tcs.Task;

            if (hasReservedRopeSlot)
            {
                await _library.ReattachToRopeAsync(asset.Id);
            }

            await RefreshAsync();
            RopeList.UpdateLayout();
            PlayCardLandingDamping(asset.Id, targetTilt);
        }
        finally
        {
            _returningFlightImageIds.Remove(asset.Id);
            ResumeAutoHide();
        }
    }

    private void EnsureRevealedImmediatelyForFlight()
    {
        _hideTimer.Stop();
        if (!_visibility.IsVisible)
        {
            _visibility.Show(DateTimeOffset.UtcNow);
        }

        StopRevealMotion(preserveCurrent: false);
        Top = _visibleTop;
        RopeSlideTransform.Y = 0;
        RopeContent.Opacity = 1;
        IsHitTestVisible = true;
        _windowAnimationRunning = false;
        _hotZone?.SetContentVisible(true);
        _visibility.CompleteShow(DateTimeOffset.UtcNow);
        _hideTimer.Start();
    }

    private void ScrollCardIntoViewportImmediate(Guid imageId)
    {
        RopeList.UpdateLayout();
        var index = -1;
        for (var i = 0; i < _visibleRopeItems.Count; i++)
        {
            if (_visibleRopeItems[i].Id == imageId)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            return;
        }

        var metrics = ComputeRowMetrics();
        var spacing = CardsPanel?.Spacing ?? RopeLayoutPolicy.DefaultSpacing;
        var left = metrics.Left;
        for (var i = 0; i < index; i++)
        {
            left += _visibleRopeItems[i].FrameWidth + spacing;
        }

        var cardCenter = left + (_visibleRopeItems[index].FrameWidth / 2);
        var viewport = Math.Max(1, RopeList.ActualWidth);
        var edgeMargin = 42d;
        var viewLeft = left - _scrollTarget;
        var viewRight = viewLeft + _visibleRopeItems[index].FrameWidth;

        if (viewLeft < edgeMargin || viewRight > viewport - edgeMargin)
        {
            _scrollTarget = Math.Clamp(cardCenter - (viewport / 2), 0, metrics.MaxScroll);
            if (CardsPanel is { } panel)
            {
                panel.BeginAnimation(RopeCardsPanel.ScrollOffsetProperty, null);
                panel.ScrollOffset = _scrollTarget;
            }

            RopeList.UpdateLayout();
        }
    }

    private Rect? TryGetCardPhotoScreenRectPixels(Guid imageId)
    {
        var item = _visibleRopeItems.FirstOrDefault(candidate => candidate.Id == imageId);
        if (item is null
            || RopeList.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container)
        {
            return null;
        }

        FrameworkElement? target = FindTemplateElement<Grid>(container, "RopePhotoHost");
        if (target is null || target.Visibility != Visibility.Visible || target.ActualWidth <= 0)
        {
            target = FindTemplateElement<Border>(container, "DetachedSlotPlaceholder");
        }

        if (target is null || target.ActualWidth <= 0 || target.ActualHeight <= 0 || PresentationSource.FromVisual(target) is null)
        {
            return null;
        }

        var topLeft = target.PointToScreen(new Point(0, 0));
        var bottomRight = target.PointToScreen(new Point(target.ActualWidth, target.ActualHeight));
        return new Rect(topLeft, bottomRight);
    }

    private void PlayCardLandingDamping(Guid imageId, double restingTilt)
    {
        if (!ShouldAnimate)
        {
            return;
        }

        var item = _visibleRopeItems.FirstOrDefault(candidate => candidate.Id == imageId);
        if (item is null
            || RopeList.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container
            || FindTemplateElement<Grid>(container, "RopeCardRoot") is not { } card)
        {
            return;
        }

        var (_, rotation) = EnsureCardVisualTransform(card);
        var translate = EnsureCardTranslate(card);
        var duration = TimeSpan.FromMilliseconds(250);

        var bounceY = new DoubleAnimationUsingKeyFrames
        {
            Duration = duration,
            FillBehavior = FillBehavior.Stop,
        };
        bounceY.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        bounceY.KeyFrames.Add(new EasingDoubleKeyFrame(
            3.6,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(75)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        bounceY.KeyFrames.Add(new EasingDoubleKeyFrame(
            -1.1,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(165)),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        bounceY.KeyFrames.Add(new EasingDoubleKeyFrame(
            0,
            KeyTime.FromTimeSpan(duration),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        translate.BeginAnimation(TranslateTransform.YProperty, bounceY);

        var swing = new DoubleAnimationUsingKeyFrames
        {
            Duration = duration,
        };
        var sign = restingTilt >= 0 ? 1 : -1;
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(restingTilt + (sign * 3.0), KeyTime.FromTimeSpan(TimeSpan.Zero)));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(
            restingTilt - (sign * 1.25),
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(105)),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(
            restingTilt + (sign * 0.35),
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(185)),
            new CubicEase { EasingMode = EasingMode.EaseInOut }));
        swing.KeyFrames.Add(new EasingDoubleKeyFrame(
            restingTilt,
            KeyTime.FromTimeSpan(duration),
            new CubicEase { EasingMode = EasingMode.EaseOut }));
        rotation.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

}

public sealed record RopeDetachRequest(
    ImageAsset Asset,
    int ScreenX,
    int ScreenY,
    double SourceTiltDegrees = 0,
    Rect? OriginScreenBoundsPixels = null);
