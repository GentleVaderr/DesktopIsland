using System.Windows.Threading;
using DesktopIsland.Services;
using DesktopIsland.UI;

namespace DesktopIsland.Core;

public sealed class WindowManager : IDisposable
{
    private readonly MonitorService _monitorService;
    private readonly FullscreenMonitorService _fullscreenService;
    private readonly Dispatcher _dispatcher;
    private readonly Dictionary<string, IslandWindow> _windows = new(StringComparer.OrdinalIgnoreCase);

    private AppSettings _settings = new();
    private bool _disposed;

    public WindowManager(
        MonitorService monitorService,
        FullscreenMonitorService fullscreenService,
        Dispatcher dispatcher)
    {
        _monitorService = monitorService;
        _fullscreenService = fullscreenService;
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

            var island = new IslandWindow(monitor);
            _windows[monitor.DeviceName] = island;
            island.Show();
            island.SetFullscreenTucked(_fullscreenService.IsFullscreen(monitor.DeviceName));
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
            window.Close();
        }

        _windows.Clear();
    }
}
