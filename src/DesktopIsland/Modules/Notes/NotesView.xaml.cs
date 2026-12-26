using System.Windows.Controls;
using System.Windows.Input;

namespace DesktopIsland.Modules.Notes;

public partial class NotesView : UserControl
{
    public NotesView()
    {
        InitializeComponent();
    }

    private void OnRenameTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is NotesViewModel vm && vm.ConfirmRenameCommand.CanExecute(null))
        {
            e.Handled = true;
            vm.ConfirmRenameCommand.Execute(null);
        }
    }
}
