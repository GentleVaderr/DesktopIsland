using System.IO;
using System.Text.Json;
using DesktopIsland.Services;

namespace DesktopIsland.Core;

public sealed record AppSettings(
    string? TargetMonitorDeviceName = null,
    bool ShowOnAllMonitors = false,
    string Theme = ThemeService.DefaultThemeId,
    bool IsVisible = true,
    int PomodoroWorkMinutes = 25,
    int PomodoroShortBreakMinutes = 5,
    int PomodoroLongBreakMinutes = 15,
    bool PomodoroChimeEnabled = true,
    bool ShowPetInCompactIsland = true,
    double BackgroundOpacity = ThemeService.DefaultOpacity,
    CustomThemeColors? CustomColors = null,
    bool NotificationsEnabled = false,
    bool NotificationSoundEnabled = true,
    bool TuckOnMaximized = true,
    bool? UseGoogleCalendar = null)
{
    public AppSettings Normalized() => this with
    {
        Theme = ThemeService.NormalizeThemeId(Theme),
        PomodoroWorkMinutes = Math.Clamp(PomodoroWorkMinutes, 1, 180),
        PomodoroShortBreakMinutes = Math.Clamp(PomodoroShortBreakMinutes, 1, 60),
        PomodoroLongBreakMinutes = Math.Clamp(PomodoroLongBreakMinutes, 1, 90),
        BackgroundOpacity = ThemeService.NormalizeOpacity(BackgroundOpacity),
        CustomColors = (CustomColors ?? new CustomThemeColors()).Normalized()
    };
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public SettingsStore(string? filePath = null)
    {
        _filePath = filePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopIsland",
            "settings.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return loaded is null ? new AppSettings() : loaded.Normalized();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var normalized = settings.Normalized();
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
    }
}
