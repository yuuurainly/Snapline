using System.Text.Json;
using LiangTu.App.Services;

namespace LiangTu.App.Infrastructure;

public sealed class SettingsService : AppSettingsAccessor
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _settingsPath;

    public SettingsService(AppPaths paths)
    {
        _settingsPath = paths.SettingsPath;
        Current = Load();
    }

    public AppSettings Current { get; }

    public event EventHandler? SettingsChanged;

    public AppSettings Clone()
    {
        return JsonSerializer.Deserialize<AppSettings>(
                   JsonSerializer.Serialize(Current, SerializerOptions),
                   SerializerOptions)
               ?? new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        settings.Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);

        var temporaryPath = _settingsPath + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, SerializerOptions));

        if (File.Exists(_settingsPath))
        {
            File.Replace(temporaryPath, _settingsPath, null);
        }
        else
        {
            File.Move(temporaryPath, _settingsPath);
        }

        CopySettings(settings, Current);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
        {
            return new AppSettings();
        }

        try
        {
            // 用户可能用记事本等编辑器保存，文件可能带 UTF-8 BOM；System.Text.Json 会把它当成非法字符。
            var json = File.ReadAllText(_settingsPath).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            var settings = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions) ?? new AppSettings();
            settings.Normalize();
            return settings;
        }
        catch (JsonException)
        {
            PreserveUnreadableSettings();
            return new AppSettings();
        }
        catch (IOException)
        {
            PreserveUnreadableSettings();
            return new AppSettings();
        }
        catch (UnauthorizedAccessException)
        {
            PreserveUnreadableSettings();
            return new AppSettings();
        }
    }

    private void PreserveUnreadableSettings()
    {
        try
        {
            var directory = Path.GetDirectoryName(_settingsPath)!;
            var name = Path.GetFileNameWithoutExtension(_settingsPath);
            var backupPath = Path.Combine(
                directory,
                $"{name}.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json");
            File.Move(_settingsPath, backupPath);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void CopySettings(AppSettings source, AppSettings target)
    {
        target.ScreenshotsDirectory = source.ScreenshotsDirectory;
        target.AutoCollect = source.AutoCollect;
        target.AutoHide = source.AutoHide;
        target.AutoHideSeconds = source.AutoHideSeconds;
        target.RopeAnimationEnabled = source.RopeAnimationEnabled;
        target.RegionHotkey = source.RegionHotkey;
        target.WindowHotkey = source.WindowHotkey;
        target.PinHotkey = source.PinHotkey;
        target.StartWithWindows = source.StartWithWindows;
    }
}
