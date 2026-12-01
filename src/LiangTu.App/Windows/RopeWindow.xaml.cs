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
    private RopeImageViewModel? _pendingDelete;
    private RopeImageViewModel? _actionItem;
    private readonly TranslateTransform _bounceTransform;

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
        CardActionsPopup.Closed += (_, _) => ResumeAutoHide();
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
        if (_visibility.IsVisible)
        {
            return;
        }

        _hideTimer.Stop();
        _visibility.Show(DateTimeOffset.UtcNow);
        PlayDropAnimation();
        _hideTimer.Start();
        _ = RefreshAsync();
    }

    public void HideImmediately()
    {
        EndScrollInteraction();
        _visibility.HideImmediately();
        _hideTimer.Stop();
        StopTopAnimation();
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
            var items = (await _library.GetRopeItemsAsync())
                .OrderBy(item => item.SortPosition)
                .ToList();
            var newImageIds = _hasLoadedRope
                ? items
                    .Where(item => !_knownRopeImageIds.Contains(item.Image.Id))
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
        SetCardTrashVisibility(sender, visible: true);
        AnimateCardHover(sender, enlarged: true);
        if (sender is Grid card)
        {
            AnimateCardTilt(card, 0);
        }
    }

    private void RopeCard_MouseLeave(object sender, MouseEventArgs e)
    {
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
        if (card.DataContext is not RopeImageViewModel viewModel)
        {
            return 0;
        }

        var bytes = viewModel.Id.ToByteArray();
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

        StopTopAnimation();
        ApplyMonitorGeometry(monitor);
        Top = _visibility.IsVisible ? _visibleTop : _hiddenTop;
    }

    private void PositionOnActiveMonitor()
    {
        ApplyMonitorGeometry(ScreenGeometry.GetMonitorFromCursor());
        StopTopAnimation();
        Top = _visibility.IsVisible ? _visibleTop : _hiddenTop;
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
        var startTop = StopTopAnimation(preserveCurrent: true);
        Top = startTop;
        IsHitTestVisible = true;
        _windowAnimationRunning = true;
        _hotZone?.SetContentVisible(true);

        if (!ShouldAnimate)
        {
            Top = _visibleTop;
            _windowAnimationRunning = false;
            _visibility.CompleteShow(DateTimeOffset.UtcNow);
            PlayPendingHangAnimations();
            return;
        }

        var version = ++_animationVersion;
        var topAnimation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(380),
            FillBehavior = FillBehavior.HoldEnd,
        };
        topAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
            _visibleTop + 5,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(292)),
            new KeySpline(0.18, 0.86, 0.26, 1)));
        topAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
            _visibleTop - 1.2,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340)),
            new KeySpline(0.4, 0, 0.55, 1)));
        topAnimation.KeyFrames.Add(new SplineDoubleKeyFrame(
            _visibleTop,
            KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)),
            new KeySpline(0.25, 0.7, 0.35, 1)));
        topAnimation.Completed += (_, _) =>
        {
            if (version != _animationVersion)
            {
                return;
            }

            BeginAnimation(TopProperty, null);
            Top = _visibleTop;
            IsHitTestVisible = true;
            _windowAnimationRunning = false;
            _visibility.CompleteShow(DateTimeOffset.UtcNow);
            PlayPendingHangAnimations();
        };
        BeginAnimation(TopProperty, topAnimation);
    }

    private void PlayReturnAnimation()
    {
        var startTop = StopTopAnimation(preserveCurrent: true);
        Top = startTop;
        IsHitTestVisible = false;
        _windowAnimationRunning = true;

        if (!ShouldAnimate)
        {
            Top = _hiddenTop;
            _hotZone?.SetContentVisible(false);
            _windowAnimationRunning = false;
            _visibility.CompleteHide();
            return;
        }

        var version = ++_animationVersion;
        var topAnimation = new DoubleAnimation
        {
            To = _hiddenTop,
            Duration = TimeSpan.FromMilliseconds(300),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
            FillBehavior = FillBehavior.HoldEnd,
        };
        topAnimation.Completed += (_, _) =>
        {
            if (version != _animationVersion)
            {
                return;
            }

            BeginAnimation(TopProperty, null);
            Top = _hiddenTop;
            _hotZone?.SetContentVisible(false);
            _windowAnimationRunning = false;
            _visibility.CompleteHide();
        };
        BeginAnimation(TopProperty, topAnimation);
    }

    private double StopTopAnimation(bool preserveCurrent = false)
    {
        var currentTop = Top;
        _animationVersion++;
        BeginAnimation(TopProperty, null);
        if (preserveCurrent)
        {
            Top = currentTop;
        }

        return currentTop;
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
                }

                continue;
            }

            _pendingHangImageIds.Remove(imageId);
            var delay = TimeSpan.FromMilliseconds(animationIndex++ * EntryStaggerMs);
            container.Opacity = 0;
            container.IsHitTestVisible = false;
            var card = FindTemplateElement<Grid>(container, "RopeCardRoot");
            TranslateTransform? fly = null;
            if (card is not null)
            {
                var (scale, rotation) = EnsureCardVisualTransform(card);
                fly = EnsureCardTranslate(card);
                var swing = new DoubleAnimationUsingKeyFrames
                {
                    Duration = EntrySwingDuration,
                    BeginTime = delay,
                };
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    -2.8,
                    KeyTime.FromTimeSpan(TimeSpan.Zero)));
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    1.25,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(320)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    -0.35,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(540)),
                    new CubicEase { EasingMode = EasingMode.EaseInOut }));
                swing.KeyFrames.Add(new EasingDoubleKeyFrame(
                    0,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(720)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                rotation.BeginAnimation(RotateTransform.AngleProperty, swing);

                // 窗口只有 204px 高，跨屏幕飞行会被窗口边界裁掉；
                // 因此从绳子上方（窗口内）飞入，使用稳定可靠的默认起点。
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
                    startY * 0.12,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                flyY.KeyFrames.Add(new EasingDoubleKeyFrame(
                    0,
                    KeyTime.FromTimeSpan(flyDuration),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                fly.BeginAnimation(TranslateTransform.YProperty, flyY);
                flyY.Completed += (_, _) =>
                {
                    container.IsHitTestVisible = true;
                    ApplyCardTilt(card, StaticTiltFor(card));
                };
                RestoreHitTestAfterDelay(container, delay + flyDuration + TimeSpan.FromMilliseconds(80));

                var settle = new DoubleAnimation(1, flyDuration)
                {
                    BeginTime = delay,
                    From = 0.9,
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                };
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
            }

            var reveal = new DoubleAnimation(
                1,
                TimeSpan.FromMilliseconds(220))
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
                // 同一张图在多次刷新间保持同一个视图模型实例，避免列表容器被重建，
                // 从而让飞入/位移动画不中断，也避免整排卡片闪动。
                if (_visibleRopeItems[index].ThumbnailUnavailable && !desired.ThumbnailUnavailable)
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

        if (_pressedItem is null)
        {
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
        if (item is null)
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
        DetachRequested?.Invoke(
            this,
            new RopeDetachRequest(item.Item.Image, screenX, screenY));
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

    private async void RequestDelete(RopeImageViewModel item)
    {
        if (_undoDelete.PendingImageId is not null)
        {
            await CommitPendingDeleteAsync();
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
        ApplyRopePresentation();

        UndoToastRequested?.Invoke(
            "已移入回收站",
            () => UndoDelete(item.Item.Image.Id));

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
        await CommitPendingDeleteAsync();
    }

    private async Task CommitPendingDeleteAsync()
    {
        _deleteCommitTimer.Stop();
        var imageId = _undoDelete.TakePending();
        var item = _pendingDelete;
        _pendingDelete = null;
        if (imageId is null || item is null)
        {
            return;
        }

        try
        {
            await _library.DeleteAssetsAsync([item.Item.Image]);
            ToastRequested?.Invoke(this, "已移入回收站");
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
    }

    private void Clothespin_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: RopeImageViewModel item } pin)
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
        if (sender is FrameworkElement { DataContext: RopeImageViewModel item })
        {
            _holdHintTimer.Stop();
            _longPressTimer.Stop();
            HideHoldHint();
            _pressedItem = null;
            ShowCardActions(item, e.GetPosition(RopeContent));
            e.Handled = true;
        }
    }

    private void ShowCardActions(RopeImageViewModel item, Point position)
    {
        _actionItem = item;
        CardActionsPopup.DataContext = item;
        CardActionsPopup.IsOpen = false;

        var monitor = ScreenGeometry.GetMonitorFromPoint(0, 0);
        CardActionsPopup.HorizontalOffset = Math.Min(
            position.X,
            (monitor.Bounds.Width / monitor.Scale) - 176);
        CardActionsPopup.VerticalOffset = Math.Min(
            position.Y,
            ContentHeight - 12);
        CardActionsPopup.IsOpen = true;
        PauseAutoHide();
    }

    private void CardAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string action } || _actionItem is null)
        {
            return;
        }

        var item = _actionItem;
        _actionItem = null;
        CardActionsPopup.IsOpen = false;
        switch (action)
        {
            case "copy":
                CopyItem(item);
                break;
            case "open":
                OpenOriginalFile(item);
                break;
            case "edit":
                EditRequested?.Invoke(this, item.Item.Image);
                break;
            case "pin":
                PinRequested?.Invoke(this, item.Item.Image);
                break;
            case "delete":
                RequestDelete(item);
                break;
        }
    }

    private void OpenOriginalFile(RopeImageViewModel item)
    {
        try
        {
            Process.Start(new ProcessStartInfo(item.Item.Image.FilePath)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ToastRequested?.Invoke(this, $"打开失败：{ex.Message}");
        }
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

}

public sealed record RopeDetachRequest(
    ImageAsset Asset,
    int ScreenX,
    int ScreenY);
