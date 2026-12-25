using System.Runtime.InteropServices;
using DesktopIsland.Core.Win32;
using Microsoft.Win32;

namespace DesktopIsland.Services;

public sealed class MonitorService : IDisposable
{
    private readonly object _gate = new();
    private IReadOnlyList<MonitorInfo> _monitors = Array.Empty<MonitorInfo>();
    private bool _disposed;

    public event Action? MonitorsChanged;

    public MonitorService()
    {
        Refresh();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public IReadOnlyList<MonitorInfo> Monitors
    {
        get
        {
            lock (_gate)
            {
                return _monitors;
            }
        }
    }

    public void Refresh()
    {
        var raw = new List<(string DeviceName, PixelRect Bounds, PixelRect WorkArea, uint DpiX, uint DpiY, bool IsPrimary)>();

        NativeMethods.EnumDisplayMonitors(
            0,
            0,
            (nint hMonitor, nint _, ref NativeMethods.RECT _, nint _) =>
            {
                var info = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };

                if (NativeMethods.GetMonitorInfoW(hMonitor, ref info))
                {
                    var (dpiX, dpiY) = NativeMethods.TryGetDpiForMonitor(hMonitor);
                    var bounds = new PixelRect(
                        info.rcMonitor.Left,
                        info.rcMonitor.Top,
                        info.rcMonitor.Right,
                        info.rcMonitor.Bottom);
                    var workArea = new PixelRect(
                        info.rcWork.Left,
                        info.rcWork.Top,
                        info.rcWork.Right,
                        info.rcWork.Bottom);
                    var isPrimary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                    var deviceName = string.IsNullOrWhiteSpace(info.szDevice)
                        ? $"MONITOR_{raw.Count + 1}"
                        : info.szDevice;

                    raw.Add((deviceName, bounds, workArea, dpiX, dpiY, isPrimary));
                }

                return true;
            },
            0);

        var ordered = raw
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Bounds.Left)
            .ThenBy(m => m.Bounds.Top)
            .Select((m, idx) =>
            {
                var tag = m.IsPrimary ? " (Primary)" : string.Empty;
                var label = $"Display {idx + 1}{tag} — {m.Bounds.Width}×{m.Bounds.Height}";
                return new MonitorInfo(
                    m.DeviceName,
                    label,
                    m.Bounds,
                    m.WorkArea,
                    m.DpiX,
                    m.DpiY,
                    m.IsPrimary);
            })
            .ToArray();

        lock (_gate)
        {
            _monitors = ordered;
        }
    }

    public MonitorInfo? GetPrimaryOrFirst()
    {
        var list = Monitors;
        return list.FirstOrDefault(m => m.IsPrimary) ?? list.FirstOrDefault();
    }

    public MonitorInfo? FindByDeviceName(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return null;
        }

        return Monitors.FirstOrDefault(
            m => string.Equals(m.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        Refresh();
        MonitorsChanged?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
