using System.Windows;
using System.Windows.Controls;

namespace UniPos.Desktop.Views.Controls;

/// <summary>The open order shown on the register, for both layouts.</summary>
public partial class OpenOrderBanner : UserControl
{
    public static readonly DependencyProperty TouchProperty = DependencyProperty.Register(
        nameof(Touch), typeof(bool), typeof(OpenOrderBanner), new PropertyMetadata(false, (d, _) => ((OpenOrderBanner)d).Arrange()));

    public OpenOrderBanner() => InitializeComponent();

    /// <summary>For the touch layout, where it has the whole width of the page: everything on one line, in buttons for fingers.</summary>
    public bool Touch
    {
        get => (bool)GetValue(TouchProperty);
        set => SetValue(TouchProperty, value);
    }

    private void Arrange()
    {
        TitleColumn.Width = Touch ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        TitleColumn.MaxWidth = Touch ? 340 : double.PositiveInfinity;
        ActionsColumn.Width = Touch ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(Actions, Touch ? 0 : 1);
        Grid.SetColumn(Actions, Touch ? 2 : 0);
        Grid.SetColumnSpan(Actions, Touch ? 1 : 4);
        Actions.Margin = Touch ? new Thickness(0, 0, 0, -8) : new Thickness(0, 8, 0, -8);
        Actions.HorizontalAlignment = Touch ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        if (!Touch) return;
        var big = new Style(typeof(Button), (Style)FindResource(typeof(Button)));
        big.Setters.Add(new Setter(MinHeightProperty, 44.0));
        big.Setters.Add(new Setter(FocusableProperty, false));
        Resources[typeof(Button)] = big;
        Fire.MinHeight = 44;
        Fire.Focusable = false;
    }
}
