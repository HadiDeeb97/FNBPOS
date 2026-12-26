using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using UniPos.Core.Text;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.Views.Dialogs;

public partial class PromptView : UserControl
{
    public PromptView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            var box = ValueBox;
            if (DataContext is PromptViewModel { Kind: not PromptKind.Text } prompt)
            {
                box = NumberBox;
                ValueBox.Visibility = Visibility.Collapsed;
                NumberBox.Visibility = Visibility.Visible;
                Pad.WholeNumbers = prompt.Kind == PromptKind.Integer;
                Pad.TypeInto(NumberBox);
                // Only here: a name or a code typed in the other box is never a number to group.
                GroupDigits.SetIsEnabled(NumberBox, true);
                var format = CultureInfo.CurrentCulture.NumberFormat;
                NumberBox.Text = DigitGroups.Format(NumberBox.Text, format.NumberGroupSeparator, format.NumberDecimalSeparator) ?? NumberBox.Text;
                if (LocalPreferences.Current.TouchRegister) Pad.Visibility = Visibility.Visible;
            }
            box.Focus();
            box.SelectAll();
        };
    }
}
