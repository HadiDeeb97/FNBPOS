using System.Windows.Controls;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.Views.Dialogs;

public partial class PaymentView : UserControl
{
    public PaymentView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // The currency the store works in first; the other box is one Tab away.
            var box = DataContext is PaymentViewModel { Shown.InLbp: true } ? LbpBox : UsdBox;
            box.Focus();
            box.SelectAll();
        };
    }
}
