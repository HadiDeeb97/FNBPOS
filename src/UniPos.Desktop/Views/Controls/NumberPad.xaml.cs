using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using UniPos.Core.Text;

namespace UniPos.Desktop.Views.Controls;

/// <summary>
/// Number keys on the screen. They type into the box of their window that was used last and never take the keyboard from
/// it, so a real keyboard goes on working beside them.
/// </summary>
public partial class NumberPad : UserControl
{
    private Window? _window;
    private TextBox? _box;

    public NumberPad()
    {
        InitializeComponent();
        PointKey.Content = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            _window?.AddHandler(GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocus), handledEventsToo: true);
            if (Keyboard.FocusedElement is TextBox box && Window.GetWindow(box) == _window) _box = box;
        };
        Unloaded += (_, _) =>
        {
            _window?.RemoveHandler(GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnFocus));
            _window = null;
        };
    }

    /// <summary>Whole numbers only (a quantity): no decimal point, and no 000.</summary>
    public bool WholeNumbers
    {
        get => PointKey.Visibility != Visibility.Visible;
        set => PointKey.Visibility = ThousandKey.Visibility = value ? Visibility.Hidden : Visibility.Visible;
    }

    /// <summary>The box the keys type into before another one is used.</summary>
    public void TypeInto(TextBox box) => _box = box;

    private void OnFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is TextBox { IsReadOnly: false } box) _box = box;
    }

    private void OnKey(object sender, RoutedEventArgs e)
    {
        if (_box is not { IsVisible: true, IsEnabled: true } box || sender is not Button { Tag: string key }) return;
        var format = CultureInfo.CurrentCulture.NumberFormat;
        var (text, fromEnd) = NumberKeys.Press(box.Text, box.SelectionStart, box.SelectionLength, key, format.NumberGroupSeparator, format.NumberDecimalSeparator);
        if (box.MaxLength > 0 && text.Length > box.MaxLength) return;
        box.Text = text;
        box.CaretIndex = Math.Max(0, box.Text.Length - fromEnd); // the box may have grouped the thousands meanwhile
        if (!box.IsKeyboardFocusWithin) box.Focus();
        box.CaretIndex = Math.Max(0, box.Text.Length - fromEnd); // getting the keyboard back selects everything
    }
}
