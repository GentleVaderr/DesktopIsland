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
        _fullscreenService.FullscreenStateChanged += OnFullscreenStateChanged;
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
                existing.SetFullscreenTucked(_fullscreenService.IsFullscreen(monitor.DeviceName));
                continue;
            }

            var island = new IslandWindow(monitor, _shellViewModel);
            island.HandleInitialized += OnIslandHandleInitialized;
            island.HandleClosing += OnIslandHandleClosing;
            _windows[monitor.DeviceName] = island;
            island.Show();
            island.SetFullscreenTucked(_fullscreenService.IsFullscreen(monitor.DeviceName));
        }

        EnsureClipboardListenerAttached();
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
        if (window.Handle != 0 && window.Handle == _clipboardHookedHwnd)
        {
            _clipboardService.DetachWindow(window.Handle);
            _clipboardHookedHwnd = 0;
        }
    }

    private void OnMonitorsChanged()
    {
        SynchronizeWindows();
        _dispatcher.BeginInvoke(DispatcherPriority.Background, _fullscreenService.EvaluateNow);
    }

    private void OnFullscreenStateChanged(string monitorDeviceName, bool isFullscreen)
    {
        if (_disposed)
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => OnFullscreenStateChanged(monitorDeviceName, isFullscreen));
            return;
        }

        if (_windows.TryGetValue(monitorDeviceName, out var window))
        {
            window.SetFullscreenTucked(isFullscreen);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _monitorService.MonitorsChanged -= OnMonitorsChanged;
        _fullscreenService.FullscreenStateChanged -= OnFullscreenStateChanged;

        foreach (var window in _windows.Values.ToArray())
        {
            DetachWindowEvents(window);
            window.Close();
        }

        _windows.Clear();
    }
}
