using System.Windows;
using System.Windows.Controls;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.Views.Dialogs;

public partial class PaymentView : UserControl
{
    public PaymentView()
    {
        InitializeComponent();
        if (LocalPreferences.Current.TouchRegister)
        {
            // Before the window measures it: the number keys need a column of their own.
            Pad.Visibility = Visibility.Visible;
            Width += 250;
        }
        Loaded += (_, _) =>
        {
            // The currency the store works in first; the other box is one Tab away.
            var box = DataContext is PaymentViewModel { Shown.InLbp: true } ? LbpBox : UsdBox;
            Pad.TypeInto(box);
            box.Focus();
            box.SelectAll();
        };
    }
}
