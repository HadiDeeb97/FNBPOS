using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Security;
using UniPos.Data.Services;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>The register's table service: the table and guests of an order, who serves it, its courses, and what a waiter may do.</summary>
public sealed partial class SalesViewModel
{
    // ---- Waiters ----------------------------------------------------------------------------------

    /// <summary>Waiters take orders: no payments, drawer or online orders.</summary>
    public bool CanTakePayments => Session.Can(Permission.TakePayments);

    public bool ShowNoShift => CanTakePayments && !Session.HasOpenShift;

    // ---- The table ----------------------------------------------------------------------------------

    /// <summary>The table of a new order, before it is first sent; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTable), nameof(ShowOrderBanner), nameof(OrderTitle), nameof(OrderInfo), nameof(ShowGuests), nameof(ClearText), nameof(KeepOpenText), nameof(KeepOpenTip),
        nameof(ShowTakeaway), nameof(ShowCallName), nameof(ShowOrderDetails), nameof(ShowCustomerRow), nameof(ShowOrderSource), nameof(CanKeepOpen))]
    private partial DiningTable? NewTable { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GuestsText))]
    private partial int? NewGuests { get; set; }

    /// <summary>The order on the register sits at a table (or will, once sent).</summary>
    public bool HasTable => NewTable is not null || ActiveOrder?.TableId is not null;

    /// <summary>The bar above the cart: an open order, a table just seated, or a tab just started.</summary>
    public bool ShowOrderBanner => HasOrder || NewTable is not null || IsNewTab;

    public string OrderTitle => ActiveOrder?.Label ?? NewTable?.Name ?? (IsNewTab ? CallName : null) ?? "";

    private int? Guests => HasOrder ? ActiveOrder!.Guests : NewGuests;
    public bool ShowGuests => HasTable;
    public string GuestsText => Guests is { } n ? Loc.T("Orders.Guests", n) : Loc.T("Orders.GuestsUnknown");

    public string ServerText => Loc.T("Orders.Server", ActiveOrder?.Server?.FullName ?? "–");

    /// <summary>True when the register can be given something else: empty, an order without changes, or the cashier agrees to drop it.</summary>
    public bool CanReplaceCart() => !HasUnsavedCart || Dialogs.Confirm(Loc.T("Orders.ReplaceCart"));

    /// <summary>Something on the register would be lost by leaving it.</summary>
    public bool HasUnsavedCart => HasOrder ? OrderChanged : HasItems;

    /// <summary>Guests sat down at a free table: the next items are theirs.</summary>
    public void StartTable(DiningTable table, int? guests)
    {
        ResetSale();
        NewTable = table;
        NewGuests = guests;
    }

    /// <summary>Puts an open order on the register, as it is now.</summary>
    public Task<bool> OpenOrderAsync(int orderId) => RunAsync(async () =>
    {
        var order = await _orders.GetAsync(orderId);
        if (order is not { Status: OrderStatus.Open }) throw new BusinessRuleException(Loc.T("Err.OrderChanged"));
        ShowOrder(order);
    });

    /// <summary>Done with a table's order: back to the floor plan for the next one.</summary>
    private Task BackToTablesAsync(bool wasAtTable) =>
        wasAtTable && Session.Features.Tables ? _navigation.NavigateToAsync<TablesViewModel>() : Task.CompletedTask;

    [RelayCommand]
    private async Task EditGuestsAsync()
    {
        if (IsBusy || !HasTable) return;
        if (Dialogs.PromptInt(Loc.T("Orders.GuestsTitle"), Loc.T("Orders.GuestsPrompt"), Guests) is not { } guests) return;
        if (guests is < 1 or > 500)
        {
            Dialogs.Warning(Loc.T("Err.Guests"));
            return;
        }
        if (ActiveOrder is not { } order)
        {
            NewGuests = guests;
            return;
        }
        await RunOnOrderAsync(async () =>
            ShowOrder(await _orders.SetServiceAsync(order.Id, order.Version, guests, serverId: null), keepUnsent: true, keepEdits: true));
    }

    /// <summary>Somebody else looks after the order from now on (its card tips are theirs).</summary>
    [RelayCommand(CanExecute = nameof(HasOrder))]
    private async Task ChangeServerAsync()
    {
        if (IsBusy || ActiveOrder is not { } order) return;
        List<User> servers = [];
        if (!await RunAsync(async () => servers = await _users.GetServersAsync())) return;
        var picker = new PickUserViewModel(Dialogs, servers, order.ServerId);
        if (!Dialogs.ShowDialog(picker) || picker.Chosen is not { } server || server.Id == order.ServerId) return;
        await RunOnOrderAsync(async () =>
            ShowOrder(await _orders.SetServiceAsync(order.Id, order.Version, order.Guests, server.Id), keepUnsent: true, keepEdits: true));
    }

    // ---- Courses ------------------------------------------------------------------------------------

    public bool ShowCourses => Session.Features.Courses;

    /// <summary>The next course on hold: its button sends it to the kitchen.</summary>
    public bool HasHeld => ActiveOrder?.NextHeldCourse is not null;
    public string FireText => ActiveOrder?.NextHeldCourse is { } course ? Loc.T("Orders.Fire", Loc.EnumText(course)) : "";

    [RelayCommand]
    private async Task FireAsync()
    {
        if (IsBusy || ActiveOrder is not { NextHeldCourse: { } course } order) return;
        OrderResult? result = null;
        if (!await RunOnOrderAsync(async () =>
            {
                result = await _orders.FireAsync(order.Id, order.Version, course, Session.User.Id, Session.TillId);
                ShowOrder(result.Order, keepUnsent: true, keepEdits: true);
            }) || result is null) return;
        Dialogs.Toast(Loc.T("Orders.Fired", Loc.EnumText(course)));
        await PrintTicketsAsync(result.TicketIds);
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The item's course: none, starter, main, dessert, and round again.</summary>
    [RelayCommand]
    private void NextCourse(CartItemViewModel? item)
    {
        if (item is null || item.IsSent || IsBusy) return;
        item.Course = item.Course == Course.Dessert ? Course.None : item.Course + 1;
        item.HoldChoice = null; // what makes sense for the new course
    }

    /// <summary>Send it now, or keep it for later, whatever its course would suggest.</summary>
    [RelayCommand]
    private void ToggleHold(CartItemViewModel? item)
    {
        if (item is null || item.IsSent || item.Course == Course.None || IsBusy) return;
        item.HoldChoice = !item.WillHold;
    }

    /// <summary>Which of the new items wait for their course, now that something changed.</summary>
    private void UpdateHolds()
    {
        if (!ShowCourses) return;
        var waiting = Items.Where(i => !i.IsSent || i.IsHeld).Select(i => i.Course).ToList();
        foreach (var item in Items.Where(i => !i.IsSent))
            item.WillHold = item.Course != Course.None && (item.HoldChoice ?? CourseRules.HoldByDefault(item.Course, waiting));
    }
}
