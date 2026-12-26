using System.Runtime.InteropServices;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Services;

/// <summary>
/// Physical-pixel Win32 fullscreen detector using direct HMONITOR handle comparison
/// and DWMWA_EXTENDED_FRAME_BOUNDS (fallback: GetWindowRect) against GetMonitorInfo.rcMonitor.
/// Works consistently across mixed DPI scales, monitor layouts, borderless games, browsers, and UWP apps.
/// </summary>
public static class FullscreenDetector
{
    public const int DefaultTolerancePx = 8;

    private const string CoreWindowClass = "Windows.UI.Core.CoreWindow";

    private static readonly HashSet<string> ExcludedShellWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow"
    };

    private static readonly HashSet<string> ExcludedCoreWindowProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "StartMenuExperienceHost.exe",
        "SearchHost.exe",
        "SearchApp.exe",
        "ShellExperienceHost.exe",
        "TextInputHost.exe",
        "LockApp.exe"
    };

    private static readonly HashSet<string> ExcludedCoreWindowTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "Start",
        "Başlat",
        "Search",
        "Arama",
        "Windows Shell Experience Host",
        "New notification",
        "Notification Center",
        "Quick settings"
    };

    public static ForegroundWindowSnapshot? CaptureForegroundWindow()
    {
        var fgHwnd = NativeMethods.GetForegroundWindow();
        if (fgHwnd == 0)
        {
            return null;
        }

        var shellHwnd = NativeMethods.GetShellWindow();
        var desktopHwnd = NativeMethods.GetDesktopWindow();
        var isShellOrDesktop = fgHwnd == shellHwnd || fgHwnd == desktopHwnd;

        NativeMethods.GetWindowThreadProcessId(fgHwnd, out var processId);
        var isVisible = NativeMethods.IsWindowVisible(fgHwnd);
        var isMinimized = NativeMethods.IsIconic(fgHwnd);
        var isCloaked = NativeMethods.IsWindowCloaked(fgHwnd);
        var className = NativeMethods.GetWindowClassName(fgHwnd);

        // Prefer DWM extended frame bounds (strips invisible DWM shadows), falling back to GetWindowRect.
        PixelRect windowRect;
        if (NativeMethods.TryGetExtendedFrameBounds(fgHwnd, out var dwmRect))
        {
            windowRect = new PixelRect(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
        }
        else if (NativeMethods.GetWindowRect(fgHwnd, out var rawRect))
        {
            windowRect = new PixelRect(rawRect.Left, rawRect.Top, rawRect.Right, rawRect.Bottom);
        }
        else
        {
            windowRect = new PixelRect(0, 0, 0, 0);
        }

        var fgMonitor = NativeMethods.MonitorFromWindow(fgHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        string? monitorDeviceName = null;
        PixelRect? monitorBoundsPx = null;
        if (fgMonitor != 0)
        {
            var mi = new NativeMethods.MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
            };

            if (NativeMethods.GetMonitorInfoW(fgMonitor, ref mi))
            {
                monitorDeviceName = string.IsNullOrWhiteSpace(mi.szDevice) ? null : mi.szDevice;
                monitorBoundsPx = new PixelRect(
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    mi.rcMonitor.Right,
                    mi.rcMonitor.Bottom);
            }
        }

        // Only inspect process/title for CoreWindow so Start/Search overlays are ignored
        // without blocking fullscreen UWP apps or failing on elevated processes where OpenProcess is denied.
        string? processExeName = null;
        string? windowTitle = null;
        if (string.Equals(className, CoreWindowClass, StringComparison.OrdinalIgnoreCase))
        {
            processExeName = NativeMethods.TryGetProcessExecutableName(processId);
            windowTitle = NativeMethods.GetWindowTitle(fgHwnd);
        }

        var isD3DFullscreenFallback = NativeMethods.IsD3DFullscreenActive();

        return new ForegroundWindowSnapshot(
            Handle: fgHwnd,
            ProcessId: processId,
            ClassName: className,
            RectPx: windowRect,
            IsVisible: isVisible,
            IsMinimized: isMinimized,
            IsCloaked: isCloaked,
            IsShellOrDesktop: isShellOrDesktop,
            MonitorDeviceName: monitorDeviceName,
            MonitorBoundsPx: monitorBoundsPx,
            IsD3DFullscreenFallback: isD3DFullscreenFallback,
            MonitorHandle: fgMonitor,
            ProcessExecutableName: processExeName,
            WindowTitle: windowTitle,
            IsMaximized: NativeMethods.IsZoomed(fgHwnd));
    }

    public static nint GetMonitorHandleForWindow(nint hwnd)
    {
        return hwnd == 0 ? 0 : NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
    }

    /// <summary>
    /// Returns the HMONITOR currently covered by a fullscreen foreground window, or IntPtr.Zero if none.
    /// With <paramref name="includeMaximized"/> a maximized window beside a visible taskbar counts as well.
    /// </summary>
    public static nint GetFullscreenMonitorHandle(
        ForegroundWindowSnapshot? foreground,
        uint currentProcessId,
        int tolerancePx = DefaultTolerancePx,
        bool includeMaximized = false)
    {
        if (foreground is null || foreground.MonitorHandle == 0)
        {
            return 0;
        }

        return IsFullscreenOnMonitorHandle(foreground, foreground.MonitorHandle, currentProcessId, tolerancePx, includeMaximized)
            ? foreground.MonitorHandle
            : 0;
    }

    /// <summary>
    /// Direct HMONITOR comparison: compares fgMonitor == islandMonitor with zero WPF/DPI coordinate math.
    /// </summary>
    public static bool IsFullscreenOnIslandWindow(
        ForegroundWindowSnapshot? foreground,
        nint islandHwnd,
        uint currentProcessId,
        int tolerancePx = DefaultTolerancePx)
    {
        if (islandHwnd == 0)
        {
            return false;
        }

        var islandMonitor = GetMonitorHandleForWindow(islandHwnd);
        return IsFullscreenOnMonitorHandle(foreground, islandMonitor, currentProcessId, tolerancePx);
    }

    public static bool IsFullscreenOnMonitorHandle(
        ForegroundWindowSnapshot? foreground,
        nint targetMonitorHandle,
        uint currentProcessId,
        int tolerancePx = DefaultTolerancePx,
        bool includeMaximized = false)
    {
        if (!IsEligibleForegroundCandidate(foreground, currentProcessId))
        {
            return false;
        }

        var fg = foreground!;
        var sameMonitor = fg.MonitorHandle != 0
            && targetMonitorHandle != 0
            && fg.MonitorHandle == targetMonitorHandle;

        if (!sameMonitor)
        {
            return false;
        }

        if (fg.MonitorBoundsPx is { Width: > 0, Height: > 0 } monBounds
            && CoversMonitor(fg.RectPx, monBounds, tolerancePx))
        {
            return true;
        }

        return fg.IsD3DFullscreenFallback || (includeMaximized && fg.IsMaximized);
    }

    public static bool IsFullscreenOnMonitor(
        ForegroundWindowSnapshot? foreground,
        MonitorInfo monitor,
        uint currentProcessId,
        int tolerancePx = DefaultTolerancePx,
        bool includeMaximized = false)
    {
        if (!IsEligibleForegroundCandidate(foreground, currentProcessId))
        {
            return false;
        }

        var fg = foreground!;
        var hasResolvedMonitor = !string.IsNullOrWhiteSpace(fg.MonitorDeviceName);
        var matchesTargetMonitor = !hasResolvedMonitor
            || string.Equals(fg.MonitorDeviceName, monitor.DeviceName, StringComparison.OrdinalIgnoreCase);

        if (!matchesTargetMonitor)
        {
            return false;
        }

        var targetBounds = hasResolvedMonitor && fg.MonitorBoundsPx is { Width: > 0, Height: > 0 } liveBounds
            ? liveBounds
            : monitor.BoundsPx;

        if (CoversMonitor(fg.RectPx, targetBounds, tolerancePx))
        {
            return true;
        }

        return hasResolvedMonitor && (fg.IsD3DFullscreenFallback || (includeMaximized && fg.IsMaximized));
    }

    public static bool IsExcludedShellWindow(ForegroundWindowSnapshot foreground)
    {
        if (foreground.IsShellOrDesktop)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(foreground.ClassName))
        {
            return false;
        }

        if (ExcludedShellWindowClasses.Contains(foreground.ClassName))
        {
            return true;
        }

        if (string.Equals(foreground.ClassName, CoreWindowClass, StringComparison.OrdinalIgnoreCase))
        {
            if (!string.IsNullOrWhiteSpace(foreground.ProcessExecutableName)
                && ExcludedCoreWindowProcesses.Contains(foreground.ProcessExecutableName))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(foreground.WindowTitle)
                && ExcludedCoreWindowTitles.Contains(foreground.WindowTitle.Trim()))
            {
                return true;
            }
        }

        return false;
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

    private static bool IsEligibleForegroundCandidate(ForegroundWindowSnapshot? foreground, uint currentProcessId)
    {
        if (foreground is null || foreground.Handle == 0)
        {
            return false;
        }

        if (foreground.ProcessId == currentProcessId
            || !foreground.IsVisible
            || foreground.IsMinimized
            || foreground.IsCloaked)
        {
            return false;
        }

        return !IsExcludedShellWindow(foreground);
    }
}
