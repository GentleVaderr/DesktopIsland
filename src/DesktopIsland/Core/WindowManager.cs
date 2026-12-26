using System.Windows.Threading;
using DesktopIsland.Services;
using DesktopIsland.UI;

namespace DesktopIsland.Core;

public sealed class WindowManager : IDisposable
{
    private readonly MonitorService _monitorService;
    private readonly FullscreenMonitorService _fullscreenService;
    private readonly IslandShellViewModel _shellViewModel;
    private readonly ClipboardService _clipboardService;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, IslandWindow> _windows = new(StringComparer.OrdinalIgnoreCase);

    private AppSettings _settings = new();
    private nint _clipboardHookedHwnd;
    private bool _disposed;

    public WindowManager(
        MonitorService monitorService,
        FullscreenMonitorService fullscreenService,
        IslandShellViewModel shellViewModel,
        ClipboardService clipboardService,
        Dispatcher dispatcher)
    {
        _monitorService = monitorService;
        _fullscreenService = fullscreenService;
        _shellViewModel = shellViewModel;
        _clipboardService = clipboardService;
        _dispatcher = dispatcher;

        _monitorService.MonitorsChanged += OnMonitorsChanged;
        _fullscreenService.FullscreenMonitorChanged += OnFullscreenMonitorChanged;
    }

    public static IReadOnlyList<MonitorInfo> ResolveTargetMonitors(
        IReadOnlyList<MonitorInfo> availableMonitors,
        AppSettings settings)
    {
        if (!settings.IsVisible || availableMonitors.Count == 0)
        {
            return Array.Empty<MonitorInfo>();
        }

        if (settings.ShowOnAllMonitors)
        {
            return availableMonitors;
        }

        MonitorInfo? chosen = null;
        if (!string.IsNullOrWhiteSpace(settings.TargetMonitorDeviceName))
        {
            chosen = availableMonitors.FirstOrDefault(
                m => string.Equals(m.DeviceName, settings.TargetMonitorDeviceName, StringComparison.OrdinalIgnoreCase));
        }

        chosen ??= availableMonitors.FirstOrDefault(m => m.IsPrimary) ?? availableMonitors[0];
        return new[] { chosen };
    }

    public void ApplySettings(AppSettings settings)
    {
        if (_disposed)
        {
            return;
        }

        _settings = settings;
        SynchronizeWindows();
    }

    private void SynchronizeWindows()
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(SynchronizeWindows);
            return;
        }

        var targets = ResolveTargetMonitors(_monitorService.Monitors, _settings);
        var targetByDevice = targets.ToDictionary(m => m.DeviceName, StringComparer.OrdinalIgnoreCase);

        // Close windows no longer targeted.
        var toRemove = _windows.Keys.Where(k => !targetByDevice.ContainsKey(k)).ToArray();
        foreach (var device in toRemove)
        {
            if (_windows.Remove(device, out var window))
            {
                DetachWindowEvents(window);
                window.Close();
            }
        }

        // Update existing or spawn new windows.
        foreach (var monitor in targets)
        {
            if (_windows.TryGetValue(monitor.DeviceName, out var existing))
            {
                existing.AnchorTo(monitor);
                ApplyFullscreenStateToWindow(existing, monitor.DeviceName, _fullscreenService.ActiveFullscreenMonitorHandle);
                continue;
            }

            var island = new IslandWindow(monitor, _shellViewModel);
            island.HandleInitialized += OnIslandHandleInitialized;
            island.HandleClosing += OnIslandHandleClosing;
            island.VisualStateChanged += OnIslandVisualStateChanged;
            _windows[monitor.DeviceName] = island;
            island.Show();
            ApplyFullscreenStateToWindow(island, monitor.DeviceName, _fullscreenService.ActiveFullscreenMonitorHandle);
        }

        EnsureClipboardListenerAttached();
        _fullscreenService.SetFallbackPollingEnabled(_windows.Count > 0);
        SyncShellWindowActivity();
    }

    private void OnIslandHandleInitialized(nint hwnd)
    {
        if (_disposed || hwnd == 0)
        {
            return;
        }

        if (_clipboardHookedHwnd == 0)
        {
            _clipboardHookedHwnd = hwnd;
            _clipboardService.AttachWindow(hwnd);
        }

        ApplyFullscreenStateToAllWindows(_fullscreenService.ActiveFullscreenMonitorHandle);
    }

    private void OnIslandHandleClosing(nint hwnd)
    {
        if (hwnd == 0 || hwnd != _clipboardHookedHwnd)
        {
            return;
        }

        _clipboardService.DetachWindow(hwnd);
        _clipboardHookedHwnd = 0;

        if (!_disposed)
        {
            EnsureClipboardListenerAttached();
        }
    }

    private void EnsureClipboardListenerAttached()
    {
        if (_disposed || _clipboardHookedHwnd != 0)
        {
            return;
        }

        foreach (var window in _windows.Values)
        {
            if (window.Handle != 0)
            {
                _clipboardHookedHwnd = window.Handle;
                _clipboardService.AttachWindow(window.Handle);
                return;
            }
        }
    }

    private void DetachWindowEvents(IslandWindow window)
    {
        window.HandleInitialized -= OnIslandHandleInitialized;
        window.HandleClosing -= OnIslandHandleClosing;
        window.VisualStateChanged -= OnIslandVisualStateChanged;
        if (window.Handle != 0 && window.Handle == _clipboardHookedHwnd)
        {
            _clipboardService.DetachWindow(window.Handle);
            _clipboardHookedHwnd = 0;
        }
    }

    private void OnIslandVisualStateChanged(IslandVisualState _)
    {
        SyncShellWindowActivity();
    }

    private void SyncShellWindowActivity()
    {
        var anyExpanded = false;
        var anyCompact = false;
        var anyUntuckedVisible = false;

        foreach (var window in _windows.Values)
        {
            switch (window.VisualState)
            {
                case IslandVisualState.Expanded:
                    anyExpanded = true;
                    anyUntuckedVisible = true;
                    break;
                case IslandVisualState.Compact:
                    anyCompact = true;
                    anyUntuckedVisible = true;
                    break;
                case IslandVisualState.PassivePeek:
                case IslandVisualState.Notification:
                    anyUntuckedVisible = true;
                    break;
            }
        }

        _shellViewModel.UpdateWindowActivity(anyExpanded, anyCompact, anyUntuckedVisible);
    }

    private void OnMonitorsChanged()
    {
        SynchronizeWindows();
        _dispatcher.BeginInvoke(DispatcherPriority.Background, _fullscreenService.EvaluateNow);
    }

    private void OnFullscreenMonitorChanged(nint fullscreenMonitorHandle)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => OnFullscreenMonitorChanged(fullscreenMonitorHandle));
            return;
        }

        ApplyFullscreenStateToAllWindows(fullscreenMonitorHandle);
    }

    private void ApplyFullscreenStateToAllWindows(nint fullscreenMonitorHandle)
    {
        foreach (var (deviceName, window) in _windows)
        {
            ApplyFullscreenStateToWindow(window, deviceName, fullscreenMonitorHandle);
        }
    }

    private void ApplyFullscreenStateToWindow(IslandWindow window, string monitorDeviceName, nint fullscreenMonitorHandle)
    {
        // Prefer direct HMONITOR handle equality (zero coordinate/DPI math) once HWND exists.
        if (window.Handle != 0)
        {
            var islandMonitor = FullscreenDetector.GetMonitorHandleForWindow(window.Handle);
            if (islandMonitor != 0)
            {
                window.SetFullscreenTucked(fullscreenMonitorHandle != 0 && islandMonitor == fullscreenMonitorHandle);
                return;
            }
        }

        window.SetFullscreenTucked(_fullscreenService.IsFullscreen(monitorDeviceName));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        _fullscreenService.FullscreenMonitorChanged -= OnFullscreenMonitorChanged;

        foreach (var window in _windows.Values.ToArray())
        {
            DetachWindowEvents(window);
            window.Close();
        }

        _windows.Clear();
        _shellViewModel.UpdateWindowActivity(anyExpanded: false, anyCompact: false, anyUntuckedVisible: false);
    }
}
