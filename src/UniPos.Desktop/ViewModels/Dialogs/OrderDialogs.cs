using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using UniPos.Core.Text;
using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels.Dialogs;

/// <summary>An open order in the list.</summary>
public sealed record OpenOrderListRow(OpenOrderRow Row)
{
    public string Name => Row.Order.Label;
    public string Number => Row.Order.OrderNumber?.ToString() ?? "";
    public string Since => Row.Order.OpenedAt.Date == DateTime.Today ? DateText.Time(Row.Order.OpenedAt) : DateText.DateTime(Row.Order.OpenedAt);
    public string Server => (Row.Order.Server ?? Row.Order.OpenedBy)?.FullName ?? "";
    public string Items => string.Join(", ", Row.Order.Lines.Select(l => $"{l.Quantity} × {l.ProductName}"));
    public decimal Total => Row.Total;
    public string Status => Row.Order.BillPrintedAt is null ? "" : Loc.T("Orders.BillPrinted");
}

/// <summary>The orders waiting to be paid, at every till: choose one to add to it, print its bill or take its payment.</summary>
/// <param name="tableId">Only the bills of this table (one split between its guests).</param>
/// <param name="exceptId">Leaves out this order (the one that joins another).</param>
/// <param name="openText">What choosing one does; "Open" when not given.</param>
public sealed partial class OpenOrdersViewModel(IDialogService dialogs, OrderService orders, string tillId, int? tableId = null, string? title = null,
    int? exceptId = null, string? openText = null)
    : DialogViewModelBase(dialogs)
{
    public override System.Windows.Size? WindowSize => new(width: 860, height: 480);

    public override string Title => title ?? Loc.T("Orders.Title");

    public string OpenText { get; } = openText ?? Loc.T("Orders.Open");

    [ObservableProperty]
    public partial List<OpenOrderListRow> Items { get; set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenCommand))]
    public partial OpenOrderListRow? SelectedItem { get; set; }

    /// <summary>The order chosen to open on the register.</summary>
    public OpenOrderRow? Chosen { get; private set; }
    public int? ChosenId => Chosen?.Order.Id;

    public override Task OnOpenedAsync() => RefreshAsync();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var selected = SelectedItem?.Row.Order.Id;
        try
        {
            Items = (await orders.GetOpenAsync(tillId)).Where(r => (tableId is null || r.Order.TableId == tableId) && r.Order.Id != exceptId).Select(r => new OpenOrderListRow(r)).ToList();
            SelectedItem = Items.FirstOrDefault(i => i.Row.Order.Id == selected) ?? Items.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ReportLoadError(Loc.T("Orders.LoadFailed"), ex);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Open()
    {
        Chosen = SelectedItem!.Row;
        Close(true);
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>Which free table people sit down at.</summary>
public sealed partial class PickTableViewModel(IDialogService dialogs, IReadOnlyList<DiningTable> tables, string orderName) : DialogViewModelBase(dialogs)
{
    public override string Title => Loc.T("Orders.Seat");
    public string Message => Loc.T("Orders.SeatPick", orderName);
    public IReadOnlyList<DiningTable> Tables { get; } = tables;
    public DiningTable? Chosen { get; private set; }

    [RelayCommand]
    private void Pick(DiningTable table)
    {
        Chosen = table;
        Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}

/// <summary>An item of the order being split, and how many of it go on the new bill.</summary>
public sealed partial class SplitLineViewModel(OrderLine line, decimal total) : ObservableObject
{
    public int LineId { get; } = line.Id;
    public string Name { get; } = line.ProductName;
    public string Options { get; } = line.Options;
    public int OnOrder { get; } = line.Quantity;

    /// <summary>What these items come to on the order, with their discounts.</summary>
    private decimal Total { get; } = total;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MovedTotal))]
    public partial int Moved { get; set; }

    public decimal MovedTotal => CurrencyFormat.Typed.Unit.Round(Total * Moved / OnOrder);

    [RelayCommand]
    private void More() => Moved = Math.Min(OnOrder, Moved + 1);

    [RelayCommand]
    private void Fewer() => Moved = Math.Max(0, Moved - 1);
}

/// <summary>Split a bill by item: how many of each go on a new bill, paid on its own.</summary>
public sealed partial class SplitBillViewModel : DialogViewModelBase
{
    private readonly string _label;

    public SplitBillViewModel(IDialogService dialogs, Order order, CartTotals totals) : base(dialogs)
    {
        _label = order.Label;
        Lines = order.Lines.Select((l, i) => new SplitLineViewModel(l, totals.Lines[i].Total)).ToList();
        foreach (var line in Lines) line.PropertyChanged += (_, _) => OnPropertyChanged(nameof(NewTotalText));
    }

    public override System.Windows.Size? WindowSize => new(width: 620, height: 520);
    public override string Title => Loc.T("Orders.SplitTitle", _label);

    public IReadOnlyList<SplitLineViewModel> Lines { get; }

    public string NewTotalText => Loc.T("Orders.SplitNewTotal", CurrencyFormat.Shown.Format(Lines.Sum(l => l.MovedTotal)));

    public IReadOnlyList<SplitItem> Chosen => Lines.Where(l => l.Moved > 0).Select(l => new SplitItem(l.LineId, l.Moved)).ToList();

    [RelayCommand]
    private void Split()
    {
        if (Lines.All(l => l.Moved == 0)) Dialogs.Warning(Loc.T("Err.SplitNothing"));
        else if (Lines.All(l => l.Moved == l.OnOrder)) Dialogs.Warning(Loc.T("Err.SplitEverything"));
        else Close(true);
    }

    [RelayCommand]
    private void Cancel() => Close(false);
}
