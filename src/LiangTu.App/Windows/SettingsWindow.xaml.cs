using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiangTu.App.Infrastructure;
using LiangTu.Core;

namespace LiangTu.App.Windows;

public partial class SettingsWindow : Window
{
    private const double ThemeSegmentStepDip = 68.0;

    private readonly SettingsService _settings;
    private readonly AppSettings _initialSnapshot;
    private string _selectedTheme;
    private string _regionHotkey;
    private string _windowHotkey;
    private string _pinHotkey;
    private Button? _recordingButton;
    private bool _committedSave;

    public SettingsWindow(SettingsService settings)
    {
        _settings = settings;
        _initialSnapshot = settings.Clone();
        var current = settings.Current;
        _selectedTheme = ThemeService.Normalize(current.Theme);
        _regionHotkey = current.RegionHotkey;
        _windowHotkey = current.WindowHotkey;
        _pinHotkey = current.PinHotkey;

        InitializeComponent();

        VersionText.Text = $"v{ProductInfo.Version}";
        DirectoryBox.Text = current.ScreenshotsDirectory;
        AutoHideSecondsBox.Text = current.AutoHideSeconds.ToString();
        AutoHideCheck.IsChecked = current.AutoHide;
        AutoCollectCheck.IsChecked = current.AutoCollect;
        RopeAnimationCheck.IsChecked = current.RopeAnimationEnabled;
        StartupCheck.IsChecked = current.StartWithWindows;
        AutoHideSecondsBox.IsEnabled = current.AutoHide;

        RefreshHotkeyButtons();
        UpdateThemeSegmentVisual(_selectedTheme, animate: false);
        Loaded += SettingsWindow_Loaded;
    }

    private void SettingsWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var availableHeight = SystemParameters.WorkArea.Height - 36;
        Height = Math.Max(MinHeight, Math.Min(Height, availableHeight));
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source
            && FindAncestor<System.Windows.Controls.Primitives.ButtonBase>(source) is not null)
        {
            return;
        }

        if (_recordingButton is not null)
        {
            StopRecordingHotkey(restoreText: true);
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void AutoHideCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (AutoHideSecondsBox is not null)
        {
            AutoHideSecondsBox.IsEnabled = AutoHideCheck.IsChecked == true;
        }
    }

    private void ThemeSegment_Click(object sender, RoutedEventArgs e)
    {
        if (_recordingButton is not null)
        {
            StopRecordingHotkey(restoreText: true);
        }

        if (sender is Button { CommandParameter: string themeKey })
        {
            _selectedTheme = ThemeService.Normalize(themeKey);
            UpdateThemeSegmentVisual(_selectedTheme, animate: true);
            ThemeService.Apply(_selectedTheme);
        }
    }

    private void UpdateThemeSegmentVisual(string theme, bool animate)
    {
        var normalized = ThemeService.Normalize(theme);
        GlassThemeButton.Tag = normalized == ThemeService.Glass ? "active" : null;
        PaperThemeButton.Tag = normalized == ThemeService.Paper ? "active" : null;
        DuskThemeButton.Tag = normalized == ThemeService.Dusk ? "active" : null;

        var index = normalized switch
        {
            ThemeService.Paper => 1,
            ThemeService.Dusk => 2,
            _ => 0,
        };
        var targetX = index * ThemeSegmentStepDip;

        if (!animate || !SystemParameters.ClientAreaAnimation)
        {
            ThemeSegmentSlide.BeginAnimation(TranslateTransform.XProperty, null);
            ThemeSegmentSlide.X = targetX;
            return;
        }

        var anim = new DoubleAnimation(targetX, TimeSpan.FromMilliseconds(185))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        ThemeSegmentSlide.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void HotkeyCapsule_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button clicked)
        {
            return;
        }

        if (_recordingButton == clicked)
        {
            StopRecordingHotkey(restoreText: true);
            return;
        }

        StopRecordingHotkey(restoreText: true);
        _recordingButton = clicked;
        clicked.Tag = "recording";
        clicked.Content = "按下快捷键…";
        SetHotkeyHint("正在录制… 按下组合键或功能键（Esc 取消）", isError: false);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_recordingButton is not null)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                StopRecordingHotkey(restoreText: true);
                SetHotkeyHint("已取消录制 · 点击胶囊可重新绑定", isError: false);
                e.Handled = true;
                return;
            }

            if (IsModifierOnlyKey(key))
            {
                e.Handled = true;
                return;
            }

            var formatted = FormatHotkeyGesture(Keyboard.Modifiers, key);
            if (!HotkeyGesture.TryParse(formatted, out _))
            {
                SetHotkeyHint($"不支持按键“{key}”，请换一个组合键", isError: true);
                e.Handled = true;
                return;
            }

            var candidateRegion = _recordingButton == RegionHotkeyButton ? formatted : _regionHotkey;
            var candidateWindow = _recordingButton == WindowHotkeyButton ? formatted : _windowHotkey;
            var candidatePin = _recordingButton == PinHotkeyButton ? formatted : _pinHotkey;

            var validationCandidate = _settings.Clone();
            validationCandidate.RegionHotkey = candidateRegion;
            validationCandidate.WindowHotkey = candidateWindow;
            validationCandidate.PinHotkey = candidatePin;

            var validationError = HotkeyService.Validate(validationCandidate);
            if (validationError is not null)
            {
                SetHotkeyHint($"{validationError} 请按其他组合键", isError: true);
                e.Handled = true;
                return;
            }

            _regionHotkey = candidateRegion;
            _windowHotkey = candidateWindow;
            _pinHotkey = candidatePin;
            StopRecordingHotkey(restoreText: false);
            RefreshHotkeyButtons();

            // 快捷键实时保存并向系统注册生效（若用户最终点取消，OnClosing 会回滚至 _initialSnapshot）
            var liveSettings = _settings.Clone();
            liveSettings.RegionHotkey = _regionHotkey;
            liveSettings.WindowHotkey = _windowHotkey;
            liveSettings.PinHotkey = _pinHotkey;
            liveSettings.Normalize();
            _settings.Save(liveSettings);

            SetHotkeyHint($"已更新为 {FormatDisplayCapsule(formatted)} 并实时生效", isError: false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void StopRecordingHotkey(bool restoreText)
    {
        if (_recordingButton is null)
        {
            return;
        }

        _recordingButton.Tag = null;
        _recordingButton = null;
        if (restoreText)
        {
            RefreshHotkeyButtons();
        }
    }

    private void RefreshHotkeyButtons()
    {
        RegionHotkeyButton.Content = FormatDisplayCapsule(_regionHotkey);
        WindowHotkeyButton.Content = FormatDisplayCapsule(_windowHotkey);
        PinHotkeyButton.Content = FormatDisplayCapsule(_pinHotkey);
    }

    private void SetHotkeyHint(string message, bool isError)
    {
        HotkeyStatusHint.Text = message;
        HotkeyStatusHint.Foreground = (Brush)FindResource(isError ? "DangerBrush" : "InkSecondaryBrush");
    }

    private static bool IsModifierOnlyKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or
        Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or
        Key.LWin or Key.RWin or
        Key.None;

    private static string FormatHotkeyGesture(ModifierKeys modifiers, Key key)
    {
        var parts = new List<string>(4);
        if ((modifiers & ModifierKeys.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((modifiers & ModifierKeys.Windows) != 0)
        {
            parts.Add("Win");
        }

        parts.Add(key.ToString());
        return string.Join("+", parts);
    }

    private static string FormatDisplayCapsule(string gesture)
    {
        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" + ", parts);
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择截图保存目录",
            InitialDirectory = Directory.Exists(DirectoryBox.Text)
                ? DirectoryBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (dialog.ShowDialog(this) == true)
        {
            DirectoryBox.Text = dialog.FolderName;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        StopRecordingHotkey(restoreText: true);
        if (!int.TryParse(AutoHideSecondsBox.Text, out var seconds) || seconds is < 1 or > 3600)
        {
            System.Windows.MessageBox.Show(
                this,
                "自动隐藏秒数应在 1 到 3600 之间。",
                "设置",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var candidate = _settings.Clone();
        candidate.ScreenshotsDirectory = DirectoryBox.Text;
        candidate.RegionHotkey = _regionHotkey;
        candidate.WindowHotkey = _windowHotkey;
        candidate.PinHotkey = _pinHotkey;
        candidate.AutoHideSeconds = seconds;
        candidate.AutoHide = AutoHideCheck.IsChecked == true;
        candidate.AutoCollect = AutoCollectCheck.IsChecked == true;
        candidate.RopeAnimationEnabled = RopeAnimationCheck.IsChecked == true;
        candidate.StartWithWindows = StartupCheck.IsChecked == true;
        candidate.Theme = _selectedTheme;
        candidate.Normalize();

        var error = HotkeyService.Validate(candidate);
        if (error is not null)
        {
            SetHotkeyHint(error, isError: true);
            return;
        }

        try
        {
            Directory.CreateDirectory(candidate.ScreenshotsDirectory);
            _settings.Save(candidate);
            ThemeService.Apply(candidate.Theme);
            _committedSave = true;
            StartupRegistration.SetEnabled(candidate.StartWithWindows);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                ex.Message,
                "保存设置失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_committedSave)
        {
            _settings.Save(_initialSnapshot);
            ThemeService.Apply(_initialSnapshot.Theme);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current)
        where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }
}
