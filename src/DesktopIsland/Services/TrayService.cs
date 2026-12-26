using System.Windows;
using DesktopIsland.Core.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace DesktopIsland.Services;

public sealed class TrayService : IDisposable
{
    private static readonly Uri EmbeddedIconUri = new("pack://application:,,,/Assets/DesktopIsland.ico", UriKind.Absolute);

    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ToolStripMenuItem _toggleVisibilityItem;
    private readonly Forms.ToolStripMenuItem _settingsItem;
    private readonly Forms.ToolStripMenuItem _exitItem;
    private readonly Drawing.Icon _icon;
    private readonly nint _hIcon;
    private bool _disposed;

    public event Action? ToggleVisibilityRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        (_icon, _hIcon) = LoadTrayIcon();

        var menu = new Forms.ContextMenuStrip();

        _toggleVisibilityItem = new Forms.ToolStripMenuItem("Adayı Gizle");
        _toggleVisibilityItem.Click += OnToggleVisibilityClicked;

        _settingsItem = new Forms.ToolStripMenuItem("Ayarlar");
        _settingsItem.Click += OnSettingsClicked;

        _exitItem = new Forms.ToolStripMenuItem("Çıkış");
        _exitItem.Click += OnExitClicked;

        menu.Items.Add(_toggleVisibilityItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "DesktopIsland",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += OnNotifyIconDoubleClick;
    }

    public void SetVisibleState(bool isVisible)
    {
        if (_disposed)
        {
            return;
        }

        _toggleVisibilityItem.Text = isVisible ? "Adayı Gizle" : "Adayı Göster";
    }

    private void OnToggleVisibilityClicked(object? sender, EventArgs e) => ToggleVisibilityRequested?.Invoke();
    private void OnSettingsClicked(object? sender, EventArgs e) => SettingsRequested?.Invoke();
    private void OnExitClicked(object? sender, EventArgs e) => ExitRequested?.Invoke();
    private void OnNotifyIconDoubleClick(object? sender, EventArgs e) => SettingsRequested?.Invoke();

    private static (Drawing.Icon Icon, nint Handle) LoadTrayIcon()
    {
        try
        {
            var resourceInfo = Application.GetResourceStream(EmbeddedIconUri);
            if (resourceInfo?.Stream is not null)
            {
                using var stream = resourceInfo.Stream;
                using var multiRes = new Drawing.Icon(stream);
                var traySize = Forms.SystemInformation.SmallIconSize;
                return (new Drawing.Icon(multiRes, traySize), 0);
            }
        }
        catch
        {
            // Fall back to procedural retro icon if pack resources are unavailable.
        }

        return CreateRetroTrayIcon();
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
        _toggleVisibilityItem.Click -= OnToggleVisibilityClicked;
        _settingsItem.Click -= OnSettingsClicked;
        _exitItem.Click -= OnExitClicked;
        _notifyIcon.DoubleClick -= OnNotifyIconDoubleClick;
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
