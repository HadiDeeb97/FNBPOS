using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using UniPos.Desktop.ViewModels;

namespace UniPos.Desktop.Views;

/// <summary>
/// The register for a touch screen. The keyboard stays with the page itself, not with a box: on a touch screen Windows opens
/// its own keyboard over the register whenever a box has it. What a scanner (or a real keyboard) types is collected here.
/// </summary>
public partial class SalesTouchView : UserControl
{
    private SalesViewModel? _viewModel;

    /// <summary>The cashier opened the search box; it is also shown while there are results.</summary>
    private bool _searchWanted;

    /// <summary>The text in the search box was searched for: the next character starts a new one (the next scan).</summary>
    private bool _searched;

    public SalesTouchView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Listen(DataContext as SalesViewModel);
        // The screen is kept between visits and listens only while it is shown.
        Loaded += (_, _) =>
        {
            Listen(DataContext as SalesViewModel);
            FocusPage();
        };
        Unloaded += (_, _) => Listen(null);
        PreviewMouseDown += (_, e) =>
        {
            if (!IsInBox(e.OriginalSource)) Focus();
        };
        PreviewKeyDown += OnKey;
        PreviewTextInput += OnText;
    }

    private void Listen(SalesViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel)) return;
        if (_viewModel is not null)
        {
            _viewModel.FocusSearchRequested -= OnReadyForNext;
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }
        _viewModel = viewModel;
        if (viewModel is not null)
        {
            viewModel.FocusSearchRequested += OnReadyForNext;
            viewModel.PropertyChanged += OnViewModelChanged;
        }
        ShowSearch();
    }

    private void OnReadyForNext(object? sender, EventArgs e)
    {
        _searchWanted = false;
        ShowSearch();
        FocusPage();
    }

    private void FocusPage() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Focus());

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SalesViewModel.IsSearchOpen)) ShowSearch();
        else if (e.PropertyName == nameof(SalesViewModel.SelectedItem)) ShowLine(_viewModel?.SelectedItem);
    }

    // ---- Search and scanner -----------------------------------------------------------------------------

    private void ShowSearch() => SearchRow.Visibility = _searchWanted || _viewModel?.IsSearchOpen == true ? Visibility.Visible : Visibility.Collapsed;

    private void OnSearchTapped(object sender, RoutedEventArgs e) => OpenSearch();

    private void OpenSearch()
    {
        _searchWanted = true;
        ShowSearch();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => SearchBox.Focus());
    }

    private void OnSearchClosed(object sender, RoutedEventArgs e) => CloseSearch();

    private void CloseSearch()
    {
        if (_viewModel is not { } vm) return;
        vm.SearchText = "";
        vm.CloseSearchCommand.Execute(null); // and asks for the page again, which closes the box
    }

    private static bool IsInBox(object source) => source is DependencyObject d && FindBox(d) is not null;

    private static TextBox? FindBox(DependencyObject d)
    {
        for (DependencyObject? at = d; at is not null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is TextBox box) return box;
        return null;
    }

    private void OnText(object sender, TextCompositionEventArgs e)
    {
        if (_viewModel is not { } vm || IsInBox(e.OriginalSource)) return;
        var text = new string(e.Text.Where(c => !char.IsControl(c)).ToArray());
        if (text.Length == 0) return;
        vm.SearchText = _searched ? text : vm.SearchText + text;
        _searched = false;
        e.Handled = true;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_viewModel is not { } vm) return;
        if (e.Key == Key.F2)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }
        var box = e.OriginalSource is DependencyObject source ? FindBox(source) : null;
        if (box is not null && box != SearchBox) return; // the name to call, or the note

        switch (e.Key)
        {
            case Key.Enter when vm.SearchText.Length > 0:
                _searched = box is null;
                vm.SearchCommand.Execute(null);
                break;
            case Key.Escape when _searchWanted || vm.IsSearchOpen || vm.SearchText.Length > 0:
                CloseSearch();
                break;
            case Key.Escape when vm.IsMoreOpen:
                vm.ToggleMoreCommand.Execute(null);
                break;
            case Key.Back when box is null && vm.SearchText.Length > 0:
                vm.SearchText = vm.SearchText[..^1];
                break;
            case Key.Add or Key.OemPlus when vm.SearchText.Length == 0:
                vm.IncreaseCommand.Execute(null);
                break;
            case Key.Subtract or Key.OemMinus when vm.SearchText.Length == 0:
                vm.DecreaseCommand.Execute(null);
                break;
            case Key.Delete when vm.SearchText.Length == 0:
                if (vm.RemoveItemCommand.CanExecute(null)) vm.RemoveItemCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // ---- The order's lines --------------------------------------------------------------------------------

    private void OnLineTapped(object sender, RoutedEventArgs e) => ShowLine((sender as FrameworkElement)?.DataContext as CartItemViewModel);

    /// <summary>Scrolls to a line that was added or opened, once it has its new size.</summary>
    private void ShowLine(CartItemViewModel? item)
    {
        if (item is null) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => (Lines.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement)?.BringIntoView());
    }

    /// <summary>Pulling a list past its end would otherwise drag the whole window along with the finger.</summary>
    private void OnScrollEnd(object? sender, ManipulationBoundaryFeedbackEventArgs e) => e.Handled = true;
}
