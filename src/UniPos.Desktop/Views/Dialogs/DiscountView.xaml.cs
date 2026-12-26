using System.Windows;
using System.Windows.Controls;
using UniPos.Desktop.Infrastructure;

namespace UniPos.Desktop.Views.Dialogs;

public partial class DiscountView : UserControl
{
    public DiscountView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Pad.TypeInto(ValueBox);
            if (LocalPreferences.Current.TouchRegister) Pad.Visibility = Visibility.Visible;
            ValueBox.Focus();
            ValueBox.SelectAll();
        };
    }
}
