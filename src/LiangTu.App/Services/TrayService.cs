using LiangTu.App.Infrastructure;
using LiangTu.App.Windows;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace LiangTu.App.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon _applicationIcon;
    private TrayMenuWindow? _activeMenu;
    private bool _ropeVisible;
    private bool _autoCollect;
    private bool _startWithWindows;
    private string _regionHotkey = "Alt+S";
    private string _windowHotkey = "F1";
    private string _pinHotkey = "F3";

    public TrayService(
        bool ropeVisible,
        bool autoCollect,
        bool startWithWindows,
        string regionHotkey,
        string windowHotkey,
        string pinHotkey)
    {
        _ropeVisible = ropeVisible;
        _autoCollect = autoCollect;
        _startWithWindows = startWithWindows;
        SetHotkeys(regionHotkey, windowHotkey, pinHotkey);

        _applicationIcon = LoadApplicationIcon();
        _notifyIcon = new Forms.NotifyIcon
        {
            Text = "晾图",
            Icon = _applicationIcon,
            Visible = true,
        };
        _notifyIcon.MouseUp += NotifyIcon_MouseUp;
        _notifyIcon.DoubleClick += (_, _) => ToggleRopeRequested?.Invoke(this, EventArgs.Empty);
    }

    public event EventHandler? ToggleRopeRequested;

    public event EventHandler? SettingsRequested;

    public event EventHandler? AutoCollectToggleRequested;

    public event EventHandler? ImportRequested;

    public event EventHandler? OpenFolderRequested;

    public event EventHandler? LibraryRequested;

    public event EventHandler? TrashRequested;

    public event EventHandler? RegionScreenshotRequested;

    public event EventHandler? WindowScreenshotRequested;

    public event EventHandler? PinClipboardRequested;

    public event EventHandler? StartupToggleRequested;

    public event EventHandler? HelpRequested;

    public event EventHandler? ExitRequested;

    public void SetRopeState(bool visible)
    {
        _ropeVisible = visible;
        SyncActiveMenuState();
    }

    public void SetAutoCollect(bool enabled)
    {
        _autoCollect = enabled;
        SyncActiveMenuState();
    }

    public void SetStartup(bool enabled)
    {
        _startWithWindows = enabled;
        SyncActiveMenuState();
    }

    public void SetHotkeys(string regionHotkey, string windowHotkey, string pinHotkey)
    {
        _regionHotkey = regionHotkey;
        _windowHotkey = windowHotkey;
        _pinHotkey = pinHotkey;
        SyncActiveMenuState();
    }

    public void ShowMessage(string title, string message)
    {
        _notifyIcon.BalloonTipTitle = title;
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.ShowBalloonTip(1800);
    }

    public void Dispose()
    {
        CloseActiveMenu();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _applicationIcon.Dispose();
    }

    private void NotifyIcon_MouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button != Forms.MouseButtons.Right)
        {
            return;
        }

        var (cursorX, cursorY) = ScreenGeometry.GetCursorPosition();
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => ShowTrayPopup(cursorX, cursorY));
    }

    private void ShowTrayPopup(int cursorX, int cursorY)
    {
        CloseActiveMenu();

        var menu = new TrayMenuWindow();
        menu.ConfigureState(
            _ropeVisible,
            _autoCollect,
            _startWithWindows,
            _regionHotkey,
            _windowHotkey,
            _pinHotkey);
        menu.ActionInvoked += TrayMenu_ActionInvoked;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_activeMenu, menu))
            {
                _activeMenu = null;
            }
        };

        _activeMenu = menu;
        menu.ShowAtCursor(cursorX, cursorY);
    }

    private void SyncActiveMenuState()
    {
        _activeMenu?.ConfigureState(
            _ropeVisible,
            _autoCollect,
            _startWithWindows,
            _regionHotkey,
            _windowHotkey,
            _pinHotkey);
    }

    private void CloseActiveMenu()
    {
        if (_activeMenu is { } existing)
        {
            _activeMenu = null;
            try
            {
                existing.Close();
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    private void TrayMenu_ActionInvoked(object? sender, string action)
    {
        switch (action)
        {
            case "toggle-rope":
                ToggleRopeRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "region-shot":
                RegionScreenshotRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "window-shot":
                WindowScreenshotRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "pin-clipboard":
                PinClipboardRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "library":
                LibraryRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "import":
                ImportRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "open-folder":
                OpenFolderRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "trash":
                TrashRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "auto-collect":
                AutoCollectToggleRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "startup":
                StartupToggleRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "settings":
                SettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "help":
                HelpRequested?.Invoke(this, EventArgs.Empty);
                break;
            case "exit":
                ExitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private static Drawing.Icon LoadApplicationIcon()
    {
        try
        {
            var resource = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/LiangTu;component/Assets/liangtu.ico"));
            if (resource?.Stream is not null)
            {
                using var stream = resource.Stream;
                return new Drawing.Icon(stream, 32, 32);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
        }

        try
        {
            var executablePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                var icon = Drawing.Icon.ExtractAssociatedIcon(executablePath);
                if (icon is not null)
                {
                    return icon;
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
        }

        return (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
    }
}
