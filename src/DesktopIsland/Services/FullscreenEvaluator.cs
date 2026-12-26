namespace DesktopIsland.Services;

public sealed record ForegroundWindowSnapshot(
    nint Handle,
    uint ProcessId,
    string ClassName,
    PixelRect RectPx,
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    bool IsShellOrDesktop,
    string? MonitorDeviceName = null,
    PixelRect? MonitorBoundsPx = null,
    bool IsD3DFullscreenFallback = false,
    nint MonitorHandle = 0,
    string? ProcessExecutableName = null,
    string? WindowTitle = null,
    bool IsMaximized = false);

public static class FullscreenEvaluator
{
    public static bool IsFullscreenOnMonitor(
        ForegroundWindowSnapshot? foreground,
        MonitorInfo monitor,
        uint currentProcessId,
        int tolerancePx = FullscreenDetector.DefaultTolerancePx)
    {
        return FullscreenDetector.IsFullscreenOnMonitor(foreground, monitor, currentProcessId, tolerancePx);
    }
}
