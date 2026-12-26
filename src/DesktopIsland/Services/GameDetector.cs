using System.IO;
using DesktopIsland.Core.Win32;
using Microsoft.Win32;

namespace DesktopIsland.Services;

/// <summary>Tells a fullscreen game apart from a fullscreen video, browser or presentation.</summary>
public static class GameDetector
{
    private const string GameConfigStoreKey = @"System\GameConfigStore\Children";

    private static readonly HashSet<string> NeverGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe",
        "vlc.exe", "mpv.exe", "mpc-hc64.exe", "mpc-be64.exe", "PotPlayerMini64.exe",
        "Microsoft.Media.Player.exe", "Video.UI.exe", "Netflix.exe", "ApplicationFrameHost.exe",
        "POWERPNT.EXE", "explorer.exe"
    };

    private static readonly string[] GameFolders =
    {
        @"\steamapps\common\", @"\Epic Games\", @"\Riot Games\", @"\XboxGames\", @"\GOG Galaxy\Games\",
        @"\GOG Games\", @"\EA Games\", @"\Origin Games\", @"\Ubisoft Game Launcher\games\", @"\Battle.net\Games\"
    };

    public static bool IsFullscreenGameRunning()
    {
        var foreground = FullscreenDetector.CaptureForegroundWindow();
        if (FullscreenDetector.GetFullscreenMonitorHandle(foreground, (uint)Environment.ProcessId) == 0)
        {
            return false;
        }

        var path = NativeMethods.TryGetProcessPath(foreground!.ProcessId);
        return IsGame(path, foreground.IsD3DFullscreenFallback, IsKnownToWindowsAsGame);
    }

    public static bool IsGame(string? processPath, bool isExclusiveFullscreen, Func<string, bool> isKnownGame)
    {
        if (string.IsNullOrEmpty(processPath))
        {
            // Anti-cheat protected games hide their path; showing less is the safe choice.
            return true;
        }

        if (NeverGames.Contains(Path.GetFileName(processPath)))
        {
            return false;
        }

        return isExclusiveFullscreen
            || GameFolders.Any(x => processPath.Contains(x, StringComparison.OrdinalIgnoreCase))
            || isKnownGame(processPath);
    }

    /// <summary>Looks the program up in the list Windows Game Bar keeps of games it has recognized.</summary>
    private static bool IsKnownToWindowsAsGame(string processPath)
    {
        try
        {
            using var children = Registry.CurrentUser.OpenSubKey(GameConfigStoreKey);
            foreach (var name in children?.GetSubKeyNames() ?? Array.Empty<string>())
            {
                using var game = children!.OpenSubKey(name);
                if (string.Equals(game?.GetValue("MatchedExeFullPath") as string, processPath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (Exception)
        {
            // Unreadable registry data only means the program is not recognized as a game.
        }

        return false;
    }
}
