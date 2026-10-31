using LiangTu.App.Services;

namespace LiangTu.App.Infrastructure;

public enum GlobalHotkey
{
    RegionScreenshot = 1,
    WindowScreenshot = 2,
    PinClipboard = 3,
}

public sealed class HotkeyService : IDisposable
{
    private readonly Dictionary<int, GlobalHotkey> _registered = [];
    private nint _window;

    public event EventHandler<GlobalHotkey>? Pressed;

    public void Attach(nint window)
    {
        Detach();
        _window = window;
    }

    public IReadOnlyList<GlobalHotkey> Register(AppSettings settings)
    {
        var failed = new List<GlobalHotkey>();
        if (_window == 0)
        {
            return failed;
        }

        UnregisterAll();
        var gestures = new Dictionary<GlobalHotkey, string>
        {
            [GlobalHotkey.RegionScreenshot] = settings.RegionHotkey,
            [GlobalHotkey.WindowScreenshot] = settings.WindowHotkey,
            [GlobalHotkey.PinClipboard] = settings.PinHotkey,
        };

        foreach (var (action, gesture) in gestures)
        {
            if (!HotkeyGesture.TryParse(gesture, out var parsed) || parsed is null)
            {
                failed.Add(action);
                continue;
            }

            var id = (int)action;
            if (NativeMethods.RegisterHotKey(
                    _window,
                    id,
                    parsed.Modifiers | NativeMethods.ModNoRepeat,
                    parsed.VirtualKey))
            {
                _registered[id] = action;
            }
            else
            {
                failed.Add(action);
            }
        }

        return failed;
    }

    public bool ProcessWindowMessage(int message, nint wParam)
    {
        if (message != NativeMethods.WmHotkey)
        {
            return false;
        }

        if (_registered.TryGetValue(wParam.ToInt32(), out var action))
        {
            Pressed?.Invoke(this, action);
        }

        return true;
    }

    public static string? Validate(AppSettings settings)
    {
        var gestures = new[]
        {
            settings.RegionHotkey,
            settings.WindowHotkey,
            settings.PinHotkey,
        };

        var normalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var gesture in gestures)
        {
            if (!HotkeyGesture.TryParse(gesture, out var parsed) || parsed is null)
            {
                return $"无法识别快捷键“{gesture}”。";
            }

            if (!normalized.Add(parsed.Normalized))
            {
                return "快捷键不能重复。";
            }
        }

        return null;
    }

    public void Dispose()
    {
        UnregisterAll();
        _window = 0;
    }

    private void UnregisterAll()
    {
        if (_window == 0)
        {
            return;
        }

        foreach (var id in _registered.Keys)
        {
            NativeMethods.UnregisterHotKey(_window, id);
        }

        _registered.Clear();
    }

    private void Detach()
    {
        UnregisterAll();
        _window = 0;
    }
}
