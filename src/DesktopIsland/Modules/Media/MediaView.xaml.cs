using System.Windows;
using System.Windows.Controls;

namespace DesktopIsland.Modules.Media;

public partial class MediaView : UserControl
{
    public static readonly DependencyProperty IsExpandedActiveProperty = DependencyProperty.Register(
        nameof(IsExpandedActive),
        typeof(bool),
        typeof(MediaView),
        new PropertyMetadata(false));

    public MediaView()
    {
        InitializeComponent();
    }

    public bool IsExpandedActive
    {
        get => (bool)GetValue(IsExpandedActiveProperty);
        set => SetValue(IsExpandedActiveProperty, value);
    }
}
