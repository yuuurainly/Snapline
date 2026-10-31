using System.Windows.Input;

namespace LiangTu.App.Infrastructure;

public sealed record HotkeyGesture(uint Modifiers, uint VirtualKey)
{
    public string Normalized => $"{Modifiers}:{VirtualKey}";

    public static bool TryParse(string? value, out HotkeyGesture? gesture)
    {
        gesture = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var parts = value.Split(
            '+',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        uint modifiers = 0;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            modifiers |= parts[index].ToUpperInvariant() switch
            {
                "ALT" => NativeMethods.ModAlt,
                "CTRL" or "CONTROL" => NativeMethods.ModControl,
                "SHIFT" => NativeMethods.ModShift,
                "WIN" => NativeMethods.ModWin,
                _ => uint.MaxValue,
            };
            if (modifiers == uint.MaxValue)
            {
                return false;
            }
        }

        if (!Enum.TryParse<Key>(parts[^1], ignoreCase: true, out var key)
            || key is Key.None or Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl)
        {
            return false;
        }

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0)
        {
            return false;
        }

        gesture = new HotkeyGesture(modifiers, virtualKey);
        return true;
    }
}
