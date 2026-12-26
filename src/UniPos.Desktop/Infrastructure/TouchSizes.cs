using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace UniPos.Desktop.Infrastructure;

/// <summary>
/// On a till with the touch register, the buttons and rows of a window opened from it are made tall enough for a finger. Set on
/// the window's view; on other tills it does nothing.
/// </summary>
public static class TouchSizes
{
    public const double Finger = 44;

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TouchSizes), new PropertyMetadata(false, OnChanged));

    public static bool GetIsEnabled(DependencyObject d) => (bool)d.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject d, bool value) => d.SetValue(IsEnabledProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement view || e.NewValue is not true) return;
        view.Loaded += (_, _) =>
        {
            if (!LocalPreferences.Current.TouchRegister) return;
            Raise(view);
            // Again once lists that are filled as the window opens have their buttons.
            view.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => Raise(view));
        };
    }

    private static void Raise(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is DataGrid grid)
            {
                if (grid.RowHeight < Finger) grid.RowHeight = Finger; // not when it is NaN: those rows fit their content
                continue;
            }
            // Not the parts of another control (a drop-down's arrow, a scroll bar's ends).
            if (child is Button or RadioButton or CheckBox && child is ButtonBase { TemplatedParent: null or ContentPresenter } button)
            {
                if (button.MinHeight < Finger && double.IsNaN(button.Height)) button.MinHeight = Finger;
                if (button.VerticalContentAlignment == VerticalAlignment.Top) button.VerticalContentAlignment = VerticalAlignment.Center;
                continue;
            }
            Raise(child);
        }
    }
}
