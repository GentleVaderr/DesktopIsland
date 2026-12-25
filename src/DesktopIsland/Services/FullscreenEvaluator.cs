namespace DesktopIsland.Services;

public sealed record ForegroundWindowSnapshot(
    nint Handle,
    uint ProcessId,
    string ClassName,
    PixelRect RectPx,
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    bool IsShellOrDesktop);

public static class FullscreenEvaluator
{
    private static readonly HashSet<string> ExcludedWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow"
    };

    public static bool IsFullscreenOnMonitor(
        ForegroundWindowSnapshot? foreground,
        MonitorInfo monitor,
        uint currentProcessId,
        int tolerancePx = 2)
    {
        if (foreground is null || foreground.Handle == 0)
        {
            return false;
        }

        if (foreground.ProcessId == currentProcessId
            || !foreground.IsVisible
            || foreground.IsMinimized
            || foreground.IsCloaked
            || foreground.IsShellOrDesktop)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(foreground.ClassName)
            && ExcludedWindowClasses.Contains(foreground.ClassName))
        {
            return false;
        }

        var rect = foreground.RectPx;
        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        var bounds = monitor.BoundsPx;
        return rect.Left <= bounds.Left + tolerancePx
            && rect.Top <= bounds.Top + tolerancePx
            && rect.Right >= bounds.Right - tolerancePx
            && rect.Bottom >= bounds.Bottom - tolerancePx;
    }
}
