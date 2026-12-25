using DesktopIsland.Core.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DesktopIsland.Services;

public sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _toggleVisibilityItem;
    private readonly Drawing.Icon _icon;
    private readonly nint _hIcon;
    private bool _disposed;

    public event Action? ToggleVisibilityRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        (_icon, _hIcon) = CreateRetroTrayIcon();

        var menu = new Forms.ContextMenuStrip();

        _toggleVisibilityItem = new Forms.ToolStripMenuItem("Hide Island");
        _toggleVisibilityItem.Click += (_, _) => ToggleVisibilityRequested?.Invoke();

        var settingsItem = new Forms.ToolStripMenuItem("Settings...");
        settingsItem.Click += (_, _) => SettingsRequested?.Invoke();

        var exitItem = new Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(_toggleVisibilityItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "DesktopIsland",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
    }

    public void SetVisibleState(bool isVisible)
    {
        if (_disposed)
        {
            return;
        }

        _toggleVisibilityItem.Text = isVisible ? "Hide Island" : "Show Island";
    }

    private static (Drawing.Icon Icon, nint Handle) CreateRetroTrayIcon()
    {
        using var bitmap = new Drawing.Bitmap(16, 16);
        using var g = Drawing.Graphics.FromImage(bitmap);
        g.Clear(Drawing.Color.Transparent);

        using var bgBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 22, 24, 34));
        using var borderPen = new Drawing.Pen(Drawing.Color.FromArgb(255, 137, 180, 250), 1f);
        using var accentBrush = new Drawing.SolidBrush(Drawing.Color.FromArgb(255, 166, 227, 161));

        // Retro-modern pill silhouette
        g.FillRectangle(bgBrush, 1, 4, 14, 8);
        g.DrawRectangle(borderPen, 1, 4, 13, 7);
        g.FillRectangle(accentBrush, 4, 7, 3, 2);
        g.FillRectangle(accentBrush, 9, 7, 3, 2);

        var hIcon = bitmap.GetHicon();
        var icon = Drawing.Icon.FromHandle(hIcon);
        return (icon, hIcon);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _icon.Dispose();

        if (_hIcon != 0)
        {
            NativeMethods.DestroyIcon(_hIcon);
        }
    }
}
