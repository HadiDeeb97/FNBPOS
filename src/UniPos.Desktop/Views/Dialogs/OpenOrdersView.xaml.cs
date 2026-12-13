using System.Windows.Controls;
using System.Windows.Input;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.Views.Dialogs;

public partial class OpenOrdersView : UserControl
{
    public OpenOrdersView()
    {
        InitializeComponent();
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowClick.IsOnRow(sender, e) && DataContext is OpenOrdersViewModel vm && vm.OpenCommand.CanExecute(null)) vm.OpenCommand.Execute(null);
    }
}
