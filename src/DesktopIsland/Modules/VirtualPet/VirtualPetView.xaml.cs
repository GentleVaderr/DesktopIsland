using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using DesktopIsland.UI;

namespace DesktopIsland.Modules.VirtualPet;

public partial class VirtualPetView : UserControl
{
    public VirtualPetView()
    {
        InitializeComponent();
    }

    private void OnBeginEditNameClicked(object sender, RoutedEventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (NameEditTextBox.IsVisible && Window.GetWindow(this) is IslandWindow island)
            {
                island.FocusController.BeginTextInput(NameEditTextBox);
                NameEditTextBox.SelectAll();
            }
        });
    }

    private void OnNameEditKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not VirtualPetViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            vm.CommitRenameCommand.Execute(null);
            if (Window.GetWindow(this) is IslandWindow island)
            {
                island.FocusController.EndTextInput(requestCollapse: false);
            }
        }
        else if (e.Key == Key.Escape)
        {
            vm.CancelEditNameCommand.Execute(null);
        }
    }
}
