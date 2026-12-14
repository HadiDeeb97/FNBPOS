using System.Windows;
using System.Windows.Controls;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.Views.Dialogs;

public partial class OwnPinView : UserControl
{
    public OwnPinView()
    {
        InitializeComponent();
        Loaded += (_, _) => PasswordBox.Focus();
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is OwnPinViewModel vm) vm.Password = PasswordBox.Password;
    }

    private void OnPinChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is OwnPinViewModel vm) vm.Pin = PinBox.Password;
    }
}
