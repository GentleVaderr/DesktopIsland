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
        DataContextChanged += OnDataContextChanged;
    }

    public bool IsExpandedActive
    {
        get => (bool)GetValue(IsExpandedActiveProperty);
        set => SetValue(IsExpandedActiveProperty, value);
    }

    private void OnVisualizerHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        SyncVisualizerHeight(e.NewSize.Height);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        SyncVisualizerHeight(VisualizerHost.ActualHeight);
    }

    private void SyncVisualizerHeight(double height)
    {
        if (DataContext is MediaViewModel vm && height > 0)
        {
            vm.SetExpandedVisualizerMaxHeight(height);
        }
    }
}
