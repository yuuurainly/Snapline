using System.Windows;

namespace LiangTu.App.Infrastructure;

public static class ThemeService
{
    public const string Glass = "glass";
    public const string Paper = "paper";
    public const string Dusk = "dusk";

    private static readonly string[] KnownThemes = [Glass, Paper, Dusk];

    public static string Normalize(string? theme)
    {
        var normalized = (theme ?? string.Empty).Trim().ToLowerInvariant();
        return KnownThemes.Contains(normalized) ? normalized : Glass;
    }

    public static string DisplayName(string theme) => Normalize(theme) switch
    {
        Paper => "暖纸",
        Dusk => "夜间",
        _ => "玻璃",
    };

    public static void Apply(string? theme)
    {
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        var name = Normalize(theme);
        var fileName = name switch
        {
            Paper => "Colors.Paper.xaml",
            Dusk => "Colors.Dusk.xaml",
            _ => "Colors.Glass.xaml",
        };

        var source = new Uri($"pack://application:,,,/LiangTu;component/Themes/{fileName}", UriKind.Absolute);
        var replacement = new ResourceDictionary { Source = source };
        var dictionaries = application.Resources.MergedDictionaries;
        for (var index = 0; index < dictionaries.Count; index++)
        {
            var current = dictionaries[index].Source?.OriginalString;
            if (current is not null
                && current.Contains("Themes/Colors.", StringComparison.OrdinalIgnoreCase))
            {
                dictionaries[index] = replacement;
                return;
            }
        }

        dictionaries.Insert(0, replacement);
    }
}
