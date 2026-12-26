using System.Windows;
using System.Windows.Controls;
using DesktopIsland.Services;

namespace DesktopIsland.Modules.Notifications;

/// <summary>Framed pixel icon of the notifying app, or its first letter when it has none.</summary>
public partial class NotificationIconView : UserControl
{
    public static readonly DependencyProperty PixelScaleProperty = DependencyProperty.Register(
        nameof(PixelScale), typeof(int), typeof(NotificationIconView), new PropertyMetadata(1, (d, _) => ((NotificationIconView)d).ApplyScale()));

    public NotificationIconView()
    {
        InitializeComponent();
        ApplyScale();
    }

    /// <summary>Whole-number magnification of the 16x16 icon.</summary>
    public int PixelScale
    {
        get => (int)GetValue(PixelScaleProperty);
        set => SetValue(PixelScaleProperty, value);
    }

    private void ApplyScale()
    {
        IconArea.Width = IconArea.Height = PixelIconFactory.GridSize * PixelScale;
        Letter.FontSize = PixelScale == 1 ? 12 : 18;
    }
}
