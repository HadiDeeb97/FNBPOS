using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using UniPos.Desktop.ViewModels;

namespace UniPos.Desktop.Views;

public partial class TablesView : UserControl
{
    public TablesView() => InitializeComponent();

    /// <summary>Taking hold of a table also chooses it, so its name and seats can be changed.</summary>
    private void OnDragStarted(object sender, DragStartedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TableTile tile } && DataContext is TablesViewModel vm) vm.PressCommand.Execute(tile);
    }

    private void OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        // The handle moves with its table, so the change is always from where the table is now.
        if (sender is FrameworkElement { DataContext: TableTile tile }) tile.MoveTo(tile.X + e.HorizontalChange, tile.Y + e.VerticalChange);
    }
}
