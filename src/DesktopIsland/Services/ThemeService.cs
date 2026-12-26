using System.Globalization;
using System.Windows;
using System.Windows.Media;
using DesktopIsland.Core;

namespace DesktopIsland.Services;

public sealed record CustomThemeColors(
    string Background = "#181825",
    string Surface = "#1E1E2E",
    string Border = "#585B70",
    string Accent = "#CBA6F7",
    string SecondaryAccent = "#89B4FA",
    string TextPrimary = "#CDD6F4")
{
    public CustomThemeColors Normalized() => new(
        Background: ThemeService.NormalizeHexOrFallback(Background, "#181825"),
        Surface: ThemeService.NormalizeHexOrFallback(Surface, "#1E1E2E"),
        Border: ThemeService.NormalizeHexOrFallback(Border, "#585B70"),
        Accent: ThemeService.NormalizeHexOrFallback(Accent, "#CBA6F7"),
        SecondaryAccent: ThemeService.NormalizeHexOrFallback(SecondaryAccent, "#89B4FA"),
        TextPrimary: ThemeService.NormalizeHexOrFallback(TextPrimary, "#CDD6F4"));
}

public sealed record ThemePalette(
    string Id,
    string Name,
    string Background,
    string Surface,
    string Border,
    string Accent,
    string SecondaryAccent,
    string TextPrimary,
    string TextMuted,
    string Danger = "#F38BA8",
    bool IsCustom = false)
{
    public SolidColorBrush BackgroundSwatch => ThemeService.CreateFrozenBrush(Background, Color.FromRgb(24, 24, 37));
    public SolidColorBrush AccentSwatch => ThemeService.CreateFrozenBrush(Accent, Color.FromRgb(203, 166, 247));
    public SolidColorBrush SecondaryAccentSwatch => ThemeService.CreateFrozenBrush(SecondaryAccent, Color.FromRgb(137, 180, 250));
}

public static class ThemeService
{
    public const string DefaultThemeId = "catppuccin-mocha";
    public const string CustomThemeId = "custom";
    public const double MinOpacity = 0.20;
    public const double MaxOpacity = 1.00;
    public const double DefaultOpacity = 0.88;

    private static readonly IReadOnlyList<ThemePalette> BuiltInPalettes = new ThemePalette[]
    {
        new("terminal-green", "Terminal Green", "#0A0F0A", "#111A11", "#264D26", "#33FF66", "#00CC44", "#D8FFD8", "#6AA36A", "#FF5555"),
        new("amber-crt", "Amber CRT", "#120D05", "#1C1408", "#523A12", "#FFB000", "#FFCC33", "#FFE6B3", "#A68246", "#FF5C33"),
        new("cyber-cyan", "Cyber Cyan", "#08111A", "#0E1C29", "#1E4966", "#00F0FF", "#FF2E97", "#E0F7FF", "#6C9BB8", "#FF4D6D"),
        new("dracula", "Dracula", "#282A36", "#303341", "#44475A", "#BD93F9", "#8BE9FD", "#F8F8F2", "#8E9CC9", "#FF5555"),
        new("catppuccin-mocha", "Catppuccin Mocha", "#181825", "#1E1E2E", "#585B70", "#CBA6F7", "#89B4FA", "#CDD6F4", "#9399B2", "#F38BA8"),
        new("monokai", "Monokai", "#1E1C1E", "#272428", "#524E55", "#AB9DF2", "#A9DC76", "#FCFCFA", "#9B989E", "#FF6188"),
        new("tokyo-night", "Tokyo Night", "#1A1B26", "#24283B", "#414868", "#7AA2F7", "#BB9AF7", "#C0CAF5", "#7A84B0", "#F7768E"),
        new("gruvbox-dark", "Gruvbox Dark", "#282828", "#32302F", "#504945", "#FABD2F", "#B8BB26", "#EBDBB2", "#A89984", "#FB4934"),
        new("nord", "Nord", "#2E3440", "#3B4252", "#4C566A", "#88C0D0", "#81A1C1", "#ECEFF4", "#9AA5B8", "#BF616A"),
        new("one-dark", "One Dark", "#21252B", "#282C34", "#3E4451", "#61AFEF", "#C678DD", "#ABB2BF", "#7F848E", "#E06C75"),
        new("solarized-dark", "Solarized Dark", "#002B36", "#073642", "#2A525E", "#2AA198", "#268BD2", "#EEE8D5", "#839496", "#DC322F"),
        new("rose-pine", "Rosé Pine", "#191724", "#1F1D2E", "#403D52", "#C4A7E7", "#EBBCBA", "#E0DEF4", "#908CAA", "#EB6F92"),
        new("kanagawa-wave", "Kanagawa Wave", "#1F1F28", "#2A2A37", "#54546D", "#957FB8", "#7E9CD8", "#DCD7BA", "#8C8B84", "#E46876")
    };

    private static readonly Dictionary<string, string> LegacyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dark"] = DefaultThemeId,
        ["Koyu"] = DefaultThemeId,
        ["Catppuccin"] = DefaultThemeId,
        ["Monokai"] = "monokai",
        ["Custom"] = CustomThemeId,
        ["Özel"] = CustomThemeId,
        ["Özel (Custom)"] = CustomThemeId
    };

    public static string CurrentThemeId { get; private set; } = DefaultThemeId;
    public static double CurrentOpacity { get; private set; } = DefaultOpacity;

    public static event Action<string>? ThemeChanged;

    public static IReadOnlyList<ThemePalette> GetAllPalettes(CustomThemeColors? customColors = null)
    {
        var list = new List<ThemePalette>(BuiltInPalettes.Count + 1);
        list.AddRange(BuiltInPalettes);
        list.Add(CreateCustomPalette(customColors));
        return list;
    }

    public static ThemePalette CreateCustomPalette(CustomThemeColors? customColors)
    {
        var c = (customColors ?? new CustomThemeColors()).Normalized();
        var textColor = ParseColorOrFallback(c.TextPrimary, Color.FromRgb(205, 214, 244));
        var surfaceColor = ParseColorOrFallback(c.Surface, Color.FromRgb(30, 30, 46));
        var mutedHex = ToHex(Blend(textColor, surfaceColor, 0.36));

        return new ThemePalette(
            Id: CustomThemeId,
            Name: "Özel (Custom)",
            Background: c.Background,
            Surface: c.Surface,
            Border: c.Border,
            Accent: c.Accent,
            SecondaryAccent: c.SecondaryAccent,
            TextPrimary: c.TextPrimary,
            TextMuted: mutedHex,
            Danger: "#F38BA8",
            IsCustom: true);
    }

    public static string NormalizeThemeId(string? themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId))
        {
            return DefaultThemeId;
        }

        var trimmed = themeId.Trim();
        if (string.Equals(trimmed, CustomThemeId, StringComparison.OrdinalIgnoreCase))
        {
            return CustomThemeId;
        }

        if (LegacyAliases.TryGetValue(trimmed, out var aliasTarget))
        {
            return aliasTarget;
        }

        var match = BuiltInPalettes.FirstOrDefault(p =>
            string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        return match?.Id ?? DefaultThemeId;
    }

    public static double NormalizeOpacity(double opacity)
    {
        if (double.IsNaN(opacity) || double.IsInfinity(opacity))
        {
            return DefaultOpacity;
        }

        return Math.Round(Math.Clamp(opacity, MinOpacity, MaxOpacity), 2);
    }

    public static ThemePalette ResolvePalette(string? themeId, CustomThemeColors? customColors = null)
    {
        var normalized = NormalizeThemeId(themeId);
        if (string.Equals(normalized, CustomThemeId, StringComparison.OrdinalIgnoreCase))
        {
            return CreateCustomPalette(customColors);
        }

        return BuiltInPalettes.First(p => string.Equals(p.Id, normalized, StringComparison.OrdinalIgnoreCase));
    }

    public static bool TryNormalizeHex(string? raw, out string normalizedHex)
    {
        normalizedHex = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var span = raw.Trim();
        if (span.StartsWith('#'))
        {
            span = span[1..];
        }

        if (span.Length != 6)
        {
            return false;
        }

        if (!uint.TryParse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        normalizedHex = "#" + span.ToUpperInvariant();
        return true;
    }

    public static string NormalizeHexOrFallback(string? raw, string fallback)
    {
        return TryNormalizeHex(raw, out var normalized) ? normalized : fallback;
    }

    public static ResourceDictionary BuildResourceDictionary(ThemePalette palette, double backgroundOpacity)
    {
        var opacity = NormalizeOpacity(backgroundOpacity);
        var bgAlpha = (byte)Math.Round(opacity * 255.0);
        var surfaceAlpha = (byte)Math.Round(Math.Clamp(opacity * 0.94, 0.16, 1.0) * 255.0);

        var bg = ParseColorOrFallback(palette.Background, Color.FromRgb(24, 24, 37));
        var surface = ParseColorOrFallback(palette.Surface, Color.FromRgb(30, 30, 46));
        var border = ParseColorOrFallback(palette.Border, Color.FromRgb(88, 91, 112));
        var accent = ParseColorOrFallback(palette.Accent, Color.FromRgb(203, 166, 247));
        var secondary = ParseColorOrFallback(palette.SecondaryAccent, Color.FromRgb(137, 180, 250));
        var text = ParseColorOrFallback(palette.TextPrimary, Color.FromRgb(205, 214, 244));
        var muted = ParseColorOrFallback(palette.TextMuted, Color.FromRgb(147, 153, 178));
        var danger = ParseColorOrFallback(palette.Danger, Color.FromRgb(243, 139, 168));

        var settingsBg = Darken(bg, 0.14);
        var settingsCard = bg;
        var control = Blend(surface, border, 0.34);
        var controlHover = Blend(surface, border, 0.62);

        var lcdBg = Blend(bg, surface, 0.40);
        var lcdPixel = Blend(accent, text, 0.28);
        var lcdMuted = Blend(border, muted, 0.45);

        var dict = new ResourceDictionary
        {
            ["IslandBackgroundBrush"] = CreateFrozenBrush(WithAlpha(bg, bgAlpha)),
            ["IslandSurfaceBrush"] = CreateFrozenBrush(WithAlpha(surface, surfaceAlpha)),
            ["IslandBorderBrush"] = CreateFrozenBrush(border),
            ["IslandAccentBrush"] = CreateFrozenBrush(accent),
            ["IslandSecondaryAccentBrush"] = CreateFrozenBrush(secondary),
            ["IslandDangerBrush"] = CreateFrozenBrush(danger),
            ["IslandTextBrush"] = CreateFrozenBrush(text),
            ["IslandMutedTextBrush"] = CreateFrozenBrush(muted),
            ["TuckStripBrush"] = CreateFrozenBrush(accent),

            ["SettingsBackgroundBrush"] = CreateFrozenBrush(settingsBg),
            ["SettingsCardBrush"] = CreateFrozenBrush(settingsCard),
            ["SettingsControlBrush"] = CreateFrozenBrush(control),
            ["SettingsControlHoverBrush"] = CreateFrozenBrush(controlHover),
            ["SettingsBorderBrush"] = CreateFrozenBrush(border),

            ["LcdBackgroundBrush"] = CreateFrozenBrush(WithAlpha(lcdBg, Math.Max(bgAlpha, (byte)150))),
            ["LcdGridBrush"] = CreateFrozenBrush(WithAlpha(accent, 32)),
            ["LcdPixelBrush"] = CreateFrozenBrush(lcdPixel),
            ["LcdPixelMutedBrush"] = CreateFrozenBrush(lcdMuted),
            ["LcdBorderBrush"] = CreateFrozenBrush(border)
        };

        return dict;
    }

    public static void ApplyTheme(Application app, AppSettings settings)
    {
        var palette = ResolvePalette(settings.Theme, settings.CustomColors);
        var opacity = NormalizeOpacity(settings.BackgroundOpacity);
        var nextDictionary = BuildResourceDictionary(palette, opacity);

        var merged = app.Resources.MergedDictionaries;
        merged.Clear();
        merged.Add(nextDictionary);

        CurrentThemeId = palette.Id;
        CurrentOpacity = opacity;
        ThemeChanged?.Invoke(palette.Id);
    }

    public static Color ParseColorOrFallback(string? hex, Color fallback)
    {
        if (!TryNormalizeHex(hex, out var normalized))
        {
            return fallback;
        }

        var r = byte.Parse(normalized.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var g = byte.Parse(normalized.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var b = byte.Parse(normalized.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromRgb(r, g, b);
    }

    public static SolidColorBrush CreateFrozenBrush(string? hex, Color fallback)
    {
        return CreateFrozenBrush(ParseColorOrFallback(hex, fallback));
    }

    public static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static Color WithAlpha(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color Blend(Color a, Color b, double weightB)
    {
        var t = Math.Clamp(weightB, 0.0, 1.0);
        var r = (byte)Math.Round((a.R * (1.0 - t)) + (b.R * t));
        var g = (byte)Math.Round((a.G * (1.0 - t)) + (b.G * t));
        var bl = (byte)Math.Round((a.B * (1.0 - t)) + (b.B * t));
        return Color.FromRgb(r, g, bl);
    }

    private static Color Darken(Color c, double factor)
    {
        var scale = 1.0 - Math.Clamp(factor, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(c.R * scale),
            (byte)Math.Round(c.G * scale),
            (byte)Math.Round(c.B * scale));
    }
}
