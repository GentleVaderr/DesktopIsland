using System.Windows;
using DesktopIsland.Core;
using DesktopIsland.Services;

namespace DesktopIsland.UI.Themes;

/// <summary>
/// Compatibility facade over ThemeService so existing callers and VirtualPetViewModel
/// stay synchronized with all 13 built-in palettes, custom hex colors, and live opacity.
/// </summary>
public static class ThemeManager
{
    public const string DefaultTheme = ThemeService.DefaultThemeId;

    static ThemeManager()
    {
        ThemeService.ThemeChanged += id => ThemeChanged?.Invoke(id);
    }

    public static string CurrentTheme => ThemeService.CurrentThemeId;

    public static event Action<string>? ThemeChanged;

    public static string NormalizeThemeName(string? themeName) => ThemeService.NormalizeThemeId(themeName);

    public static void ApplyTheme(Application app, string? themeName)
    {
        ThemeService.ApplyTheme(app, new AppSettings(Theme: ThemeService.NormalizeThemeId(themeName)));
    }

    public static void ApplyTheme(Application app, AppSettings settings)
    {
        ThemeService.ApplyTheme(app, settings);
    }
}
