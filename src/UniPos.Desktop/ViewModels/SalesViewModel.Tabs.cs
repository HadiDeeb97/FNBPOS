using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>Tabs: an order opened by name before anything is on it, given a table or taken off one, and joined with another.</summary>
public sealed partial class SalesViewModel
{
    /// <summary>A tab was started by name; it is saved with its first items.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowOrderBanner), nameof(OrderTitle), nameof(OrderInfo), nameof(ClearText), nameof(KeepOpenText), nameof(KeepOpenTip),
        nameof(CanKeepOpen), nameof(ShowOrderSource))]
    private partial bool IsNewTab { get; set; }

    partial void OnCallNameChanged(string? value) => OnPropertyChanged(nameof(OrderTitle));

    /// <summary>With nothing on the register, the keep open button starts a tab.</summary>
    private bool StartsTab => !HasItems && !ShowOrderBanner;

    public bool CanKeepOpen => HasItems || StartsTab;

    /// <summary>Types a name, then the drinks. A name that already has an open order can go on with that one.</summary>
    private async Task StartTabAsync()
    {
        var name = Dialogs.Prompt(Loc.T("Orders.NewTab"), Loc.T("Orders.NewTabPrompt"), CallName ?? Customer?.FullName)?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (name.Length > OrderService.MaxLabelLength)
        {
            Dialogs.Warning(Loc.T("Err.CallNameLength"));
            return;
        }

        OpenOrderRow? same = null;
        if (!await RunAsync(async () => same = (await _orders.GetOpenAsync(Session.TillId))
                .FirstOrDefault(o => string.Equals(o.Order.Label, name, StringComparison.CurrentCultureIgnoreCase)))) return;
        if (same is not null && Dialogs.Choose(Loc.T("Orders.SameName", same.Order.Label, CurrencyFormat.Shown.Total(same.Total)), Loc.T("Orders.NewTab"),
                Loc.T("Orders.SameNameOpen"), Loc.T("Orders.SameNameNew")))
        {
            await OpenOrderAsync(same.Order.Id);
        }
        else
        {
            CallName = name;
            IsNewTab = true;
        }
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    // ---- To a table and back --------------------------------------------------------------------------

    public bool ShowSeat => HasOrder && !HasTable && Session.Features.Tables;
    public bool ShowUnseat => HasOrder && HasTable;

    /// <summary>They sit down: their order goes to a free table.</summary>
    [RelayCommand]
    private async Task SeatAsync()
    {
        if (IsBusy || !ShowSeat || await SavedOrderAsync() is not { } order) return;
        List<DiningTable> free = [];
        if (!await RunAsync(async () =>
            {
                var busy = (await _orders.GetOpenAsync(Session.TillId)).Select(o => o.Order.TableId).OfType<int>().ToHashSet();
                free = (await _floor.GetAreasAsync()).SelectMany(a => a.Tables).Where(t => !busy.Contains(t.Id)).ToList();
            })) return;
        if (free.Count == 0)
        {
            Dialogs.Warning(Loc.T("Orders.NoFreeTable"));
            return;
        }
        var picker = new PickTableViewModel(Dialogs, free, order.Label);
        if (!Dialogs.ShowDialog(picker) || picker.Chosen is not { } table) return;
        if (Dialogs.PromptInt(table.Name, Loc.T("Orders.GuestsPrompt"), order.Guests ?? table.Seats) is not { } guests) return;

        await ChangeOrderAsync(() => _orders.SeatAsync(order.Id, order.Version, table.Id, guests, Session.User.Id, Session.TillId),
            o => Loc.T("Orders.Seated", order.Label, o.Label));
    }

    /// <summary>They leave the table but go on ordering: the order keeps going under a name, and the table is free.</summary>
    [RelayCommand]
    private async Task UnseatAsync()
    {
        if (IsBusy || !ShowUnseat || await SavedOrderAsync() is not { } order) return;
        var name = Dialogs.Prompt(Loc.T("Orders.Unseat"), Loc.T("Orders.UnseatPrompt", order.Table?.Name ?? order.Label), order.Customer?.FullName)?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        await ChangeOrderAsync(() => _orders.UnseatAsync(order.Id, order.Version, name, Session.User.Id, Session.TillId),
            o => Loc.T("Orders.Seated", order.Label, o.Label));
    }

    // ---- Two become one -------------------------------------------------------------------------------

    /// <summary>One pays for both: puts this order on another one.</summary>
    [RelayCommand(CanExecute = nameof(HasOrder))]
    private async Task JoinOrderAsync()
    {
        if (IsBusy || await SavedOrderAsync() is not { } order) return;
        var picker = new OpenOrdersViewModel(Dialogs, _orders, Session.TillId, title: Loc.T("Orders.JoinTitle", order.Label), exceptId: order.Id,
            openText: Loc.T("Orders.Join"));
        if (!Dialogs.ShowDialog(picker) || picker.Chosen is not { } into) return;
        if (!Dialogs.Confirm(Loc.T("Orders.JoinConfirm", order.Label, into.Order.Label), Loc.T("Orders.Join"))) return;
        await ChangeOrderAsync(() => _orders.JoinOrdersAsync(order.Id, order.Version, into.Order.Id, Session.User.Id, Session.TillId),
            o => Loc.T("Orders.Joined", order.Label, o.Label));
    }

    /// <summary>Makes the change, shows the order as it became, and prints the tickets that tell the stations.</summary>
    private async Task ChangeOrderAsync(Func<Task<OrderResult>> change, Func<Order, string> message)
    {
        OrderResult? result = null;
        if (!await RunOnOrderAsync(async () =>
            {
                result = await change();
                ShowOrder(result.Order);
            }) || result is null) return;
        Dialogs.Toast(message(result.Order));
        await PrintTicketsAsync(result.TicketIds);
        await RefreshOpenOrdersAsync();
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }
}
