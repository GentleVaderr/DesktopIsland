using System.Windows;

namespace DesktopIsland.UI.Themes;

public static class ThemeManager
{
    public const string DefaultTheme = "Dark";

    public static readonly IReadOnlyList<string> AvailableThemes = new[]
    {
        "Dark",
        "Monokai",
        "Catppuccin"
    };

    private static readonly Dictionary<string, Uri> ThemeUris = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dark"] = new Uri("UI/Themes/Dark.xaml", UriKind.Relative),
        ["Monokai"] = new Uri("UI/Themes/Monokai.xaml", UriKind.Relative),
        ["Catppuccin"] = new Uri("UI/Themes/Catppuccin.xaml", UriKind.Relative)
    };

    public static string NormalizeThemeName(string? themeName)
    {
        if (string.IsNullOrWhiteSpace(themeName))
        {
            return DefaultTheme;
        }

        return AvailableThemes.FirstOrDefault(
            t => string.Equals(t, themeName, StringComparison.OrdinalIgnoreCase))
            ?? DefaultTheme;
    }

    public static string CurrentTheme { get; private set; } = DefaultTheme;

    public static event Action<string>? ThemeChanged;

    public static void ApplyTheme(Application app, string? themeName)
    {
        var normalized = NormalizeThemeName(themeName);
        var uri = ThemeUris[normalized];
        var nextDictionary = new ResourceDictionary { Source = uri };

        var merged = app.Resources.MergedDictionaries;
        merged.Clear();
        merged.Add(nextDictionary);

        CurrentTheme = normalized;
        ThemeChanged?.Invoke(normalized);
    }
}
