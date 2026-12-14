using System.Windows.Controls;
using System.Windows.Input;
using UniPos.Desktop.ViewModels.Dialogs;

namespace UniPos.Desktop.Views.Dialogs;

public partial class SwitchUserView : UserControl
{
    public SwitchUserView()
    {
        InitializeComponent();
        Focusable = true;
        FocusVisualStyle = null;
        Loaded += (_, _) => Keyboard.Focus(this);
        PreviewKeyDown += OnKeyDown;
    }

    /// <summary>The PIN can be typed on a keyboard too.</summary>
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not SwitchUserViewModel vm) return;
        var digit = e.Key switch
        {
            >= Key.D0 and <= Key.D9 => e.Key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0,
            _ => -1,
        };
        if (digit >= 0) vm.DigitCommand.Execute(digit.ToString());
        else if (e.Key == Key.Back) vm.BackCommand.Execute(null);
        else if (e.Key == Key.Enter) vm.EnterCommand.Execute(null);
        else return;
        e.Handled = true;
    }
}
