using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopIsland.UI;

namespace DesktopIsland.Modules.Clipboard;

public partial class ShelfView : UserControl
{
    private Point? _dragOrigin;

    public ShelfView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true)
            {
                (DataContext as ShelfViewModel)?.RefreshStatus();
            }
        };
    }

    private void OnRowPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragOrigin = e.GetPosition(this);
    }

    private void OnRowPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _dragOrigin = null;
            return;
        }

        if (_dragOrigin is not { } origin
            || sender is not Button { DataContext: ShelfItemViewModel item } row
            || DataContext is not ShelfViewModel shelf)
        {
            return;
        }

        var delta = e.GetPosition(this) - origin;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragOrigin = null;
        e.Handled = true;

        // Releasing capture cancels the pending click, so a drag never also opens the file.
        row.ReleaseMouseCapture();
        if (!item.IsMissing)
        {
            DragOut(row, item, shelf);
        }
    }

    private void DragOut(Button row, ShelfItemViewModel item, ShelfViewModel shelf)
    {
        var data = new DataObject();
        data.SetFileDropList(new StringCollection { item.Path });

        // The row may be unloaded while the drag loop runs, so resolve the window first.
        var island = Window.GetWindow(this) as IslandWindow;
        shelf.IsDraggingOut = true;
        try
        {
            // Copy only: the drop target must never move the original away.
            DragDrop.DoDragDrop(row, data, DragDropEffects.Copy);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ShelfView] Drag-out failed: {ex.Message}");
        }
        finally
        {
            shelf.IsDraggingOut = false;
            island?.TrackPointerAfterDrag();
        }
    }
}
