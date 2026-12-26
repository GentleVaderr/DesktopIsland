using System.Runtime.InteropServices;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Services;

/// <summary>
/// Physical-pixel Win32 fullscreen detector resilient across mixed monitors and DPI scales.
/// Relies primarily on GetForegroundWindow + GetWindowRect + MonitorFromWindow/GetMonitorInfo,
/// using SHQueryUserNotificationState (QUNS_RUNNING_D3D_FULL_SCREEN) only as an optional fallback signal.
/// </summary>
public static class FullscreenDetector
{
    public const int DefaultTolerancePx = 8;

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

    public static ForegroundWindowSnapshot? CaptureForegroundWindow()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == 0)
        {
            return null;
        }

        var shellHwnd = NativeMethods.GetShellWindow();
        var desktopHwnd = NativeMethods.GetDesktopWindow();
        var isShellOrDesktop = hwnd == shellHwnd || hwnd == desktopHwnd;

        NativeMethods.GetWindowThreadProcessId(hwnd, out var processId);
        var isVisible = NativeMethods.IsWindowVisible(hwnd);
        var isMinimized = NativeMethods.IsIconic(hwnd);
        var isCloaked = NativeMethods.IsWindowCloaked(hwnd);
        var className = NativeMethods.GetWindowClassName(hwnd);

        var hasRect = NativeMethods.GetWindowRect(hwnd, out var rect);
        var windowRect = hasRect
            ? new PixelRect(rect.Left, rect.Top, rect.Right, rect.Bottom)
            : new PixelRect(0, 0, 0, 0);

        string? monitorDeviceName = null;
        PixelRect? monitorBoundsPx = null;
        var hMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (hMonitor != 0)
        {
            var mi = new NativeMethods.MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
            };

            if (NativeMethods.GetMonitorInfoW(hMonitor, ref mi))
            {
                monitorDeviceName = string.IsNullOrWhiteSpace(mi.szDevice) ? null : mi.szDevice;
                monitorBoundsPx = new PixelRect(
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    mi.rcMonitor.Right,
                    mi.rcMonitor.Bottom);
            }
        }

        var isD3DFullscreenFallback = NativeMethods.IsD3DFullscreenActive();

        return new ForegroundWindowSnapshot(
            Handle: hwnd,
            ProcessId: processId,
            ClassName: className,
            RectPx: windowRect,
            IsVisible: isVisible,
            IsMinimized: isMinimized,
            IsCloaked: isCloaked,
            IsShellOrDesktop: isShellOrDesktop,
            MonitorDeviceName: monitorDeviceName,
            MonitorBoundsPx: monitorBoundsPx,
            IsD3DFullscreenFallback: isD3DFullscreenFallback);
    }

    public static bool IsFullscreenOnMonitor(
        ForegroundWindowSnapshot? foreground,
        MonitorInfo monitor,
        uint currentProcessId,
        int tolerancePx = DefaultTolerancePx)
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

        var hasResolvedMonitor = !string.IsNullOrWhiteSpace(foreground.MonitorDeviceName);
        var matchesTargetMonitor = !hasResolvedMonitor
            || string.Equals(foreground.MonitorDeviceName, monitor.DeviceName, StringComparison.OrdinalIgnoreCase);

        if (!matchesTargetMonitor)
        {
            return false;
        }

        // Prefer live GetMonitorInfo physical bounds for the foreground window's monitor when available
        // so dynamic resolution/DPI changes still compare against accurate physical pixels.
        var targetBounds = hasResolvedMonitor && foreground.MonitorBoundsPx is { Width: > 0, Height: > 0 } liveBounds
            ? liveBounds
            : monitor.BoundsPx;

        var rect = foreground.RectPx;
        if (rect.Width > 0 && rect.Height > 0 && CoversMonitor(rect, targetBounds, tolerancePx))
        {
            return true;
        }

        // Additional fallback signal for exclusive D3D fullscreen apps whose reported rect may lag or differ.
        return foreground.IsD3DFullscreenFallback && hasResolvedMonitor && matchesTargetMonitor;
    }

    public static bool CoversMonitor(PixelRect windowRect, PixelRect monitorBounds, int tolerancePx = DefaultTolerancePx)
    {
        if (windowRect.Width <= 0 || windowRect.Height <= 0 || monitorBounds.Width <= 0 || monitorBounds.Height <= 0)
        {
            return false;
        }

        var tol = Math.Max(0, tolerancePx);
        return windowRect.Left <= monitorBounds.Left + tol
            && windowRect.Top <= monitorBounds.Top + tol
            && windowRect.Right >= monitorBounds.Right - tol
            && windowRect.Bottom >= monitorBounds.Bottom - tol;
    }
}
