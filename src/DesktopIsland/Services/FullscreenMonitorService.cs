using System.Windows.Threading;
using DesktopIsland.Core.Win32;

namespace DesktopIsland.Services;

public sealed class FullscreenMonitorService : IDisposable
{
    private static readonly TimeSpan FallbackPollInterval = TimeSpan.FromMilliseconds(500);

    private readonly MonitorService _monitorService;
    private readonly Dispatcher _dispatcher;
    private readonly uint _currentProcessId;
    private readonly Dictionary<string, bool> _fullscreenByMonitor = new(StringComparer.OrdinalIgnoreCase);

    // Keep delegate rooted for the lifetime of the WinEvent hooks.
    private readonly NativeMethods.WinEventDelegate _winEventCallback;
    private readonly DispatcherTimer _fallbackTimer;

    private nint _foregroundHook;
    private nint _moveSizeHook;
    private nint _activeFullscreenMonitorHandle;
    private bool _started;
    private bool _fallbackPollingEnabled = true;
    private bool _includeMaximized;
    private bool _disposed;

    public nint ActiveFullscreenMonitorHandle => _activeFullscreenMonitorHandle;

    public event Action<string, bool>? FullscreenStateChanged;
    public event Action<nint>? FullscreenMonitorChanged;

    public FullscreenMonitorService(MonitorService monitorService, Dispatcher dispatcher)
    {
        _monitorService = monitorService;
        _dispatcher = dispatcher;
        _currentProcessId = (uint)Environment.ProcessId;
        _winEventCallback = OnWinEvent;

        _fallbackTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = FallbackPollInterval
        };
        _fallbackTimer.Tick += OnFallbackTick;
    }

    public void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        var flags = NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS;
        _foregroundHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            0,
            _winEventCallback,
            0,
            0,
            flags);

        _moveSizeHook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
            NativeMethods.EVENT_SYSTEM_MOVESIZEEND,
            0,
            _winEventCallback,
            0,
            0,
            flags);

        if (_fallbackPollingEnabled)
        {
            _fallbackTimer.Start();
        }

        EvaluateNow();
    }

    public void SetFallbackPollingEnabled(bool enabled)
    {
        if (_disposed || _fallbackPollingEnabled == enabled)
        {
            return;
        }

        _fallbackPollingEnabled = enabled;
        if (!_started)
        {
            return;
        }

        if (enabled)
        {
            _fallbackTimer.Start();
            EvaluateNow();
        }
        else
        {
            _fallbackTimer.Stop();
        }
    }

    /// <summary>Also treats a maximized foreground window as fullscreen.</summary>
    public void SetIncludeMaximized(bool include)
    {
        if (_disposed || _includeMaximized == include)
        {
            return;
        }

        _includeMaximized = include;
        if (_started)
        {
            EvaluateNow();
        }
    }

    private void OnFallbackTick(object? sender, EventArgs e)
    {
        EvaluateNow();
    }

    public bool IsFullscreen(string monitorDeviceName)
    {
        return _fullscreenByMonitor.TryGetValue(monitorDeviceName, out var isFullscreen) && isFullscreen;
    }

    public bool IsFullscreenForWindow(nint islandHwnd)
    {
        if (_disposed || islandHwnd == 0)
        {
            return false;
        }

        var islandMonitor = FullscreenDetector.GetMonitorHandleForWindow(islandHwnd);
        if (islandMonitor == 0)
        {
            return false;
        }

        return _activeFullscreenMonitorHandle != 0 && islandMonitor == _activeFullscreenMonitorHandle;
    }

    public void EvaluateNow()
    {
        if (_disposed)
        {
            return;
        }

        var snapshot = FullscreenDetector.CaptureForegroundWindow();

        var fullscreenMonitor = FullscreenDetector.GetFullscreenMonitorHandle(
            snapshot,
            _currentProcessId,
            includeMaximized: _includeMaximized);
        if (fullscreenMonitor != _activeFullscreenMonitorHandle)
        {
            _activeFullscreenMonitorHandle = fullscreenMonitor;
            FullscreenMonitorChanged?.Invoke(fullscreenMonitor);
        }

        var monitors = _monitorService.Monitors;
        var activeDeviceNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var monitor in monitors)
        {
            activeDeviceNames.Add(monitor.DeviceName);
            var isFullscreen = FullscreenDetector.IsFullscreenOnMonitor(
                snapshot,
                monitor,
                _currentProcessId,
                includeMaximized: _includeMaximized);

            if (!_fullscreenByMonitor.TryGetValue(monitor.DeviceName, out var previous) || previous != isFullscreen)
            {
                _fullscreenByMonitor[monitor.DeviceName] = isFullscreen;
                FullscreenStateChanged?.Invoke(monitor.DeviceName, isFullscreen);
            }
        }

        var staleKeys = _fullscreenByMonitor.Keys.Where(k => !activeDeviceNames.Contains(k)).ToArray();
        foreach (var key in staleKeys)
        {
            _fullscreenByMonitor.Remove(key);
        }
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (_disposed)
        {
            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Background, EvaluateNow);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _fallbackTimer.Stop();
        _fallbackTimer.Tick -= OnFallbackTick;

        if (_foregroundHook != 0)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = 0;
        }

        if (_moveSizeHook != 0)
        {
            NativeMethods.UnhookWinEvent(_moveSizeHook);
            _moveSizeHook = 0;
        }
    }
}
