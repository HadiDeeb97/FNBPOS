using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using UniPos.Core.Security;
using UniPos.Core.Text;
using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.Services;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace UniPos.Desktop.ViewModels;

/// <summary>
/// The register's open orders: keep one open, add rounds to it, print and split its bill, take items off it; plus the
/// service charge, and a payment split evenly between people.
/// </summary>
public sealed partial class SalesViewModel
{
    // ---- The open order on the register ---------------------------------------------------------

    /// <summary>The open order being worked on, as last saved; null for a normal sale.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOrder), nameof(OrderInfo), nameof(KeepOpenText), nameof(KeepOpenTip), nameof(ShowOpenOrders),
        nameof(ShowOrderSource), nameof(IsBillPrinted), nameof(ClearText), nameof(HasTable), nameof(ShowOrderBanner), nameof(OrderTitle),
        nameof(ShowGuests), nameof(GuestsText), nameof(ServerText), nameof(HasHeld), nameof(FireText), nameof(ShowTakeaway), nameof(ShowCallName),
        nameof(ShowOrderDetails), nameof(ShowCustomerRow), nameof(ShowSeat), nameof(ShowUnseat), nameof(CanKeepOpen))]
    [NotifyCanExecuteChangedFor(nameof(JoinOrderCommand), nameof(PrintBillCommand), nameof(SplitBillCommand), nameof(CancelOrderCommand), nameof(ChangeServerCommand))]
    public partial Order? ActiveOrder { get; private set; }

    public bool HasOrder => ActiveOrder is not null;

    /// <summary>"12 · Since 13:05 · Casey".</summary>
    public string OrderInfo => ActiveOrder is not { } o ? (NewTable is not null ? Loc.T("Orders.TableInfo") : IsNewTab ? Loc.T("Orders.TabInfo") : "") :
        (o.OrderNumber is { } n ? Loc.T("Ticket.Order", n) + " · " : "")
        + Loc.T("Orders.OpenedInfo", o.OpenedAt.Date == DateTime.Today ? DateText.Time(o.OpenedAt) : DateText.DateTime(o.OpenedAt), o.OpenedBy?.FullName ?? "");

    public bool IsBillPrinted => ActiveOrder?.BillPrintedAt is not null;

    /// <summary>The keep open, open orders and bill buttons: where the feature is on, or while one is on the register.</summary>
    public bool ShowOpenOrders => Session.Features.OpenOrders || HasOrder;

    public string KeepOpenText => ShowOrderBanner ? Loc.T("Orders.ButtonSend") : StartsTab ? Loc.T("Orders.NewTab") : Loc.T("Orders.ButtonKeepOpen");
    public string KeepOpenTip => ShowOrderBanner ? Loc.T("Orders.SendTip") : StartsTab ? Loc.T("Orders.NewTabTip") : Loc.T("Orders.KeepOpenTip");
    public string ClearText => Loc.T(ShowOrderBanner ? "Orders.Leave" : "Register.ClearSale");

    /// <summary>How many orders are open at every till (the number on the button).</summary>
    [ObservableProperty]
    public partial int OpenOrderCount { get; private set; }

    /// <summary>Items added here that the kitchen doesn't have yet.</summary>
    private bool HasUnsent => Items.Any(i => !i.IsSent);

    /// <summary>The order on the register isn't as it was last saved.</summary>
    private bool OrderChanged => ActiveOrder is { } o
        && (HasUnsent || Items.Any(i => i.IsEdited)
            || o.CartDiscountType != CartDiscountType || o.CartDiscountValue != CartDiscountValue
            || o.CustomerId != Customer?.Id || (o.Notes ?? "") != (OrderNotes ?? "").Trim()
            || (o.TableId is null && CallName?.Trim() is { Length: > 0 } name && name != o.Label)
            || o.OrderType != RegisterOrderType || o.ServiceChargeRemoved != IsServiceChargeRemoved);

    /// <summary>A takeaway order opened at a till that doesn't offer takeaway stays takeaway.</summary>
    private OrderType RegisterOrderType =>
        IsTakeaway && (Session.Features.Takeaway || ActiveOrder?.OrderType == OrderType.Takeaway) ? OrderType.Takeaway : OrderType.EatIn;

    /// <summary>Also called every minute, so the number follows what other tills do.</summary>
    public async Task RefreshOpenOrdersAsync()
    {
        if (!Session.Features.OpenOrders) return;
        try
        {
            OpenOrderCount = await _orders.CountOpenAsync();
        }
        catch
        {
            // Offline for a moment: the next refresh tries again.
        }
    }

    /// <summary>Puts an open order on the register.</summary>
    /// <param name="keepUnsent">Keeps the items added here that weren't sent yet.</param>
    /// <param name="keepEdits">Keeps the discounts, prices and details changed here too (the order only changed by what was just done).</param>
    private void ShowOrder(Order order, bool keepUnsent = false, bool keepEdits = false)
    {
        var edits = keepEdits ? Items.Where(i => i.IsEdited).ToDictionary(i => i.OrderLineId!.Value) : [];
        var unsent = keepUnsent ? Items.Where(i => !i.IsSent).ToList() : [];
        var ageChecked = keepUnsent && _ageChecked;
        if (!keepEdits) ResetSale();
        else Items.Clear();

        ActiveOrder = order;
        _ageChecked = ageChecked;
        foreach (var line in order.Lines)
        {
            var item = new CartItemViewModel(line) { ShowCost = Session.Can(Permission.OverrideDiscountLimit) };
            if (edits.TryGetValue(line.Id, out var edited))
            {
                item.DiscountType = edited.DiscountType;
                item.DiscountValue = edited.DiscountValue;
                item.SetPrice(edited.UnitPrice);
            }
            Items.Add(item);
        }
        foreach (var item in unsent) Items.Add(item);
        if (!keepEdits)
        {
            CartDiscountType = order.CartDiscountType;
            CartDiscountValue = order.CartDiscountValue;
            Customer = order.Customer;
            OrderNotes = order.Notes;
            CallName = order.Label;
            IsTakeaway = order.OrderType == OrderType.Takeaway;
            _serviceChargeRemovedBy = order.ServiceChargeRemovedByUserId;
            _approvedByUserId = order.ApprovedByUserId;
            _approvedDiscountPercent = order.ApprovedReductionPercent;
        }
        OnPropertyChanged(nameof(IsServiceChargeRemoved));
        SelectedItem = Items.LastOrDefault();
        Recalculate();
    }

    /// <summary>
    /// Another till changed the order: shows it as it is now, keeping what was added here. One paid or cancelled meanwhile
    /// leaves the register; the items not sent yet stay, as a new sale.
    /// </summary>
    private async Task ReloadOrderAsync()
    {
        if (ActiveOrder is not { } shown) return;
        var order = await _orders.GetAsync(shown.Id);
        if (order is { Status: OrderStatus.Open })
        {
            ShowOrder(order, keepUnsent: true);
        }
        else
        {
            var unsent = Items.Where(i => !i.IsSent).ToList();
            var ageChecked = _ageChecked;
            ResetSale();
            _ageChecked = ageChecked;
            foreach (var item in unsent) Items.Add(item);
        }
        await RefreshOpenOrdersAsync();
    }

    /// <summary>Runs a change to the order; when another till changed it first, loads it again and says so.</summary>
    private Task<bool> RunOnOrderAsync(Func<Task> change) => RunAsync(async () =>
    {
        try
        {
            await change();
        }
        catch (OrderChangedException)
        {
            await ReloadOrderAsync();
            throw; // the message: check it and try again
        }
    });

    // ---- Keep open / send -----------------------------------------------------------------------

    /// <summary>
    /// Opens an order with what is on the register, or sends what was added to the one open here; with nothing on the
    /// register, starts a tab. Ctrl+S.
    /// </summary>
    [RelayCommand]
    private async Task KeepOpenAsync()
    {
        if (IsBusy || !ShowOpenOrders) return;
        if (StartsTab)
        {
            if (Session.Features.OpenOrders) await StartTabAsync();
            return;
        }
        if (!HasItems) return;
        if (IsOnline)
        {
            Dialogs.Warning(Loc.T("Err.OnlineNotKeptOpen"));
            return;
        }
        if (HasOrder && !OrderChanged)
        {
            Dialogs.Toast(Loc.T("Orders.NothingNew"), ToastKind.Info);
            return;
        }
        var isNew = !HasOrder;
        var atTable = HasTable;
        if (await SaveOrderAsync() is not { } order) return;
        ResetSale();
        Dialogs.Toast(Loc.T(isNew && !atTable ? "Orders.Kept" : "Orders.Sent", order.Label));
        await RefreshOpenOrdersAsync();
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
        await BackToTablesAsync(atTable);
    }

    /// <summary>
    /// Saves the register's order (opening it when it is new) and prints the tickets of the items just added. Null when it
    /// wasn't saved; the cashier was told why, and nothing on the register is lost.
    /// </summary>
    private async Task<Order?> SaveOrderAsync()
    {
        if (!EnsurePricesApproved()) return null;

        var label = NewTable?.Name ?? (CallName?.Trim() is { Length: > 0 } typed ? typed : ActiveOrder?.Label);
        label ??= Dialogs.Prompt(Loc.T("Orders.ButtonKeepOpen"), Loc.T("Orders.NamePrompt"), Customer?.FullName)?.Trim();
        if (string.IsNullOrEmpty(label)) return null;

        if (!EnsureAgeForCart()) return null;

        OrderResult? saved = null;
        var mustAskAge = false;
        if (!await RunOnOrderAsync(async () =>
            {
                try { saved = await _orders.SaveAsync(Round()); }
                catch (AgeCheckNeededException) { mustAskAge = true; } // marked for adults since this till read the menu
            })) return null;
        if (mustAskAge && (!AskAge() || !await RunOnOrderAsync(async () => saved = await _orders.SaveAsync(Round())))) return null;
        if (saved is null) return null;

        await PrintTicketsAsync(saved.TicketIds);
        return saved.Order;

        OrderRound Round() => new()
        {
            UserId = Session.User.Id,
            TillId = Session.TillId,
            OrderId = ActiveOrder?.Id,
            Version = ActiveOrder?.Version ?? 0,
            Label = label,
            TableId = NewTable?.Id,
            Guests = NewGuests,
            OrderType = RegisterOrderType,
            CustomerId = Customer?.Id,
            Notes = OrderNotes,
            CartDiscountType = CartDiscountType,
            CartDiscountValue = CartDiscountValue,
            NewLines = Items.Where(i => !i.IsSent).Select(ToCheckoutLine).ToList(),
            Edits = Items.Where(i => i.IsEdited)
                .Select(i => new OrderLineEdit(i.OrderLineId!.Value, i.DiscountType, i.DiscountValue, i.PriceChanged ? i.UnitPrice : null)).ToList(),
            ApprovedByUserId = _approvedByUserId,
            RemoveServiceCharge = IsServiceChargeRemoved,
            ServiceChargeApprovedByUserId = _serviceChargeRemovedBy,
            PricedAt = _pricedAt,
            AgeChecked = _ageChecked,
        };
    }

    private static CheckoutLine ToCheckoutLine(CartItemViewModel i) =>
        new(i.ProductId, i.Quantity, i.DiscountType, i.DiscountValue, i.PriceChanged ? i.UnitPrice : null, i.OptionIds, i.Note, i.Course, i.WillHold,
            i.IsCombo ? i.ComboPicks : null);

    /// <summary>Prints the tickets of an open order (also for the floor plan); ones that don't print wait on the Kitchen page.</summary>
    internal Task PrintTicketsAsync(IReadOnlyList<int> ticketIds) =>
        ticketIds.Count == 0 ? Task.CompletedTask : PrintTicketsAsync(() => _kitchenPrinter.PrintAsync(ticketIds));

    // ---- Open, put away, cancel -------------------------------------------------------------------

    /// <summary>The open orders of every till, to choose one. Ctrl+O.</summary>
    [RelayCommand]
    private async Task OpenOrdersAsync()
    {
        if (IsBusy || !ShowOpenOrders) return;
        var picker = new OpenOrdersViewModel(Dialogs, _orders, Session.TillId);
        var chosen = Dialogs.ShowDialog(picker) ? picker.ChosenId : null;
        if (chosen is { } id && CanReplaceCart()) await OpenOrderAsync(id);
        await RefreshOpenOrdersAsync();
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Clears the register; the order stays open as it was last saved.</summary>
    private async Task LeaveOrderAsync()
    {
        if (HasUnsavedCart && !Dialogs.Confirm(Loc.T(HasOrder ? "Orders.LeaveConfirm" : "Register.ClearConfirm"))) return;
        var atTable = HasTable;
        ResetSale();
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
        await BackToTablesAsync(atTable);
    }

    [RelayCommand(CanExecute = nameof(HasOrder))]
    private async Task CancelOrderAsync()
    {
        if (IsBusy || ActiveOrder is not { } order) return;
        if (!Dialogs.Confirm(Loc.T("Orders.CancelConfirm", order.Label, CurrencyFormat.Shown.Total(GrandTotal)), Loc.T("Orders.Cancel"))) return;
        if (Dialogs.Prompt(Loc.T("Orders.Cancel"), Loc.T("Orders.CancelReason")) is not { } reason) return;
        int? manager = null;
        if (order.Lines.Any(l => !l.IsHeld) && !Approve(Permission.VoidSentItems, Loc.T("Err.VoidItemNeedsApproval"), out manager)) return;

        var atTable = HasTable;
        OrderResult? result = null;
        if (!await RunOnOrderAsync(async () =>
                result = await _orders.CancelAsync(order.Id, order.Version, reason, Session.User.Id, manager, Session.TillId)) || result is null) return;
        ResetSale();
        Dialogs.Toast(Loc.T("Orders.Cancelled", order.Label));
        await PrintTicketsAsync(result.TicketIds);
        await RefreshOpenOrdersAsync();
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
        await BackToTablesAsync(atTable);
    }

    /// <summary>
    /// Takes an item that was already sent off the order: how many, why, and a manager; its station gets a VOID ticket. One
    /// still on hold just comes off.
    /// </summary>
    private async Task RemoveSentItemAsync(CartItemViewModel item)
    {
        if (IsBusy || ActiveOrder is not { } order || item.OrderLineId is not { } lineId) return;
        var quantity = 1;
        if (item.Quantity > 1)
        {
            if (Dialogs.PromptInt(Loc.T("Orders.VoidTitle"), Loc.T("Orders.VoidQuantity", item.ProductName), item.Quantity) is not { } count || count == 0) return;
            if (count < 0 || count > item.Quantity)
            {
                Dialogs.Warning(Loc.T("Err.OnlyOnOrder", item.Quantity, item.ProductName));
                return;
            }
            quantity = count;
        }
        if (quantity == order.ItemCount)
        {
            Dialogs.Warning(Loc.T("Err.VoidLastItem"));
            return;
        }
        var reason = "";
        int? manager = null;
        if (!item.IsHeld)
        {
            if (Dialogs.Prompt(Loc.T("Orders.VoidTitle"), Loc.T("Orders.VoidReason", item.ProductName)) is not { } typed) return;
            reason = typed;
            if (!Approve(Permission.VoidSentItems, Loc.T("Orders.VoidApproval", quantity, item.ProductName), out manager)) return;
        }

        OrderResult? result = null;
        if (!await RunOnOrderAsync(async () =>
            {
                result = await _orders.VoidItemAsync(order.Id, order.Version, lineId, quantity, reason, Session.User.Id, manager, Session.TillId);
                ShowOrder(result.Order, keepUnsent: true, keepEdits: true);
            }) || result is null) return;
        await PrintTicketsAsync(result.TicketIds);
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>True when this user may do it, or a manager signs for it (then <paramref name="manager"/>).</summary>
    private bool Approve(Permission permission, string reason, out int? manager)
    {
        manager = null;
        if (Session.Can(permission)) return true;
        var approval = new ManagerApprovalViewModel(Dialogs, _users, reason, permission);
        if (!Dialogs.ShowDialog(approval) || approval.ApprovedBy is not { } approvedBy) return false;
        manager = approvedBy.Id;
        return true;
    }

    // ---- The bill ---------------------------------------------------------------------------------

    /// <summary>Sends what was added or changed first, so a bill or a payment is always for what is on the order. Null when that failed.</summary>
    private async Task<Order?> SavedOrderAsync()
    {
        if (!ShowOrderBanner) return null;
        if (ActiveOrder is null || OrderChanged)
        {
            if (await SaveOrderAsync() is not { } saved) return null;
            ShowOrder(saved);
            return saved;
        }

        // As it is now: another till may have added to it or been paid for it since it was opened here.
        Order? current = null;
        var ok = await RunOnOrderAsync(async () =>
        {
            await _settings.GetAsync(); // tax, service charge and rate as they are now, like the server will use
            current = await _orders.GetAsync(ActiveOrder.Id);
            if (current is not { Status: OrderStatus.Open } || current.Version != ActiveOrder.Version)
                throw new OrderChangedException(current is { Status: OrderStatus.Paid } ? Loc.T("Err.OrderPaid", current.Label) : Loc.T("Err.OrderChanged"));
            ShowOrder(current);
        });
        return ok ? current : null;
    }

    [RelayCommand(CanExecute = nameof(HasOrder))]
    private async Task PrintBillAsync()
    {
        if (IsBusy || await SavedOrderAsync() is not { } order) return;
        var doc = ReceiptBuilder.FromOrder(order, Totals, ServiceChargePercent, _settings.Current, Session.User.FullName);
        await RunAsync(async () =>
        {
            await _orders.MarkBillPrintedAsync(order.Id);
            order.BillPrintedAt = DateTime.Now;
            OnPropertyChanged(nameof(IsBillPrinted));
        });
        Dialogs.ShowDialog(new TextPreviewViewModel(Dialogs, _print, $"{Loc.T("Orders.Bill")}: {order.Label}",
            Core.Receipts.ReceiptFormatter.Format(doc, _settings.Current.ReceiptWidth), logo: ReceiptLogo.For(_settings.Current)));
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves some of the items to a bill of their own.</summary>
    [RelayCommand(CanExecute = nameof(HasOrder))]
    private async Task SplitBillAsync()
    {
        if (IsBusy || await SavedOrderAsync() is not { } order) return;
        if (order.ItemCount < 2)
        {
            Dialogs.Warning(Loc.T("Err.SplitEverything"));
            return;
        }
        var dialog = new SplitBillViewModel(Dialogs, order, Totals);
        if (!Dialogs.ShowDialog(dialog)) return;

        Order? bill = null;
        if (!await RunOnOrderAsync(async () =>
            {
                bill = await _orders.SplitAsync(order.Id, order.Version, dialog.Chosen, Session.User.Id, Session.TillId);
                if (await _orders.GetAsync(order.Id) is { } rest) ShowOrder(rest);
            }) || bill is null) return;
        var total = OrderPricing.Totals(bill, _settings.Current, Session.Features).Total;
        Dialogs.Toast(Loc.T("Orders.SplitDone", bill.Label, CurrencyFormat.Shown.Total(total)));
        await RefreshOpenOrdersAsync();
        FocusSearchRequested?.Invoke(this, EventArgs.Empty);
    }

    // ---- Service charge ---------------------------------------------------------------------------

    /// <summary>The manager who took it off this order; null while it applies.</summary>
    private int? _serviceChargeRemovedBy;

    public bool IsServiceChargeRemoved => _serviceChargeRemovedBy is not null;

    /// <summary>The service charge on this order now, in percent; 0 when none applies.</summary>
    public decimal ServiceChargePercent => PercentWith(IsServiceChargeRemoved);

    private decimal PercentWith(bool removed) =>
        OrderPricing.ServiceChargePercent(_settings.Current, Session.Features, Channel, RegisterOrderType, removed);

    /// <summary>The service charge row: while the charge applies, or would if it hadn't been taken off.</summary>
    public bool ShowServiceCharge => HasItems && PercentWith(removed: false) > 0;

    public string ServiceChargeLabel => IsServiceChargeRemoved ? Loc.T("Orders.ServiceRemoved") : Loc.T("Orders.ServicePercent", ServiceChargePercent);

    /// <summary>Takes the service charge off this order (a manager), or puts it back.</summary>
    [RelayCommand]
    private void ToggleServiceCharge()
    {
        if (IsBusy) return;
        if (IsServiceChargeRemoved)
        {
            _serviceChargeRemovedBy = null;
        }
        else
        {
            if (!Approve(Permission.RemoveServiceCharge, Loc.T("Err.ServiceChargeNeedsApproval"), out var manager)) return;
            _serviceChargeRemovedBy = manager ?? Session.User.Id;
        }
        OnPropertyChanged(nameof(IsServiceChargeRemoved));
        Recalculate();
    }

    // ---- Payment, whole or split evenly -------------------------------------------------------------

    /// <summary>Asks for the payment: all of it, or one part after the other for a bill split evenly. Null when it was cancelled.</summary>
    private IReadOnlyList<PaymentPart>? TakePayment(decimal total, StoreSettings settings)
    {
        var canSplit = Session.Features.OpenOrders && !IsOnline;
        var payment = new PaymentViewModel(Dialogs, total, Customer, settings, allowDelivery: IsOnline, allowTips: Session.Features.Tips, canSplit: canSplit);
        if (ShowPayment(payment)) return [payment.ToPart()];
        return payment.SplitInto is { } people ? TakeParts(total, people, settings) : null;
    }

    private List<PaymentPart>? TakeParts(decimal total, int people, StoreSettings settings)
    {
        var amounts = OrderPricing.SplitEvenly(total, people, settings.PriceUnit, settings.LbpRounding);
        var parts = new List<PaymentPart>();
        decimal credit = 0, points = 0;
        while (parts.Count < people)
        {
            var i = parts.Count;
            var left = amounts.Skip(i + 1).Sum();
            var payment = new PaymentViewModel(Dialogs, amounts[i], Customer, settings, allowTips: Session.Features.Tips,
                partText: Loc.T("Payment.PartCaption", i + 1, people, SaleMoney.For(settings).Total(left)), usedCredit: credit, usedPoints: points);
            if (ShowPayment(payment))
            {
                var part = payment.ToPart();
                parts.Add(part);
                credit += payment.CreditUsed;
                points += payment.PointsUsed;
                // Each person's cash goes in, and their change comes out, as they pay.
                if (part.Payments.Any(p => p.Method is PaymentMethod.Cash or PaymentMethod.CashLbp)) CashDrawer.OpenFor(DrawerReason.CashSale);
                continue;
            }
            if (i == 0) return null;
            // Money was already taken: never drop it because a window was closed by mistake.
            if (Dialogs.Choose(Loc.T("Payment.PartsCancelled", i + 1, people, SaleMoney.For(settings).Total(amounts.Take(i).Sum())), Loc.T("Payment.PartsTitle"),
                    Loc.T("Payment.PartsStop"), Loc.T("Payment.PartsContinue")))
                return null;
        }
        return parts;
    }

    /// <summary>The payment window, mirrored on the customer's screen while it is open; true when it was paid.</summary>
    private bool ShowPayment(PaymentViewModel payment)
    {
        PaymentStarted?.Invoke(this, payment);
        var paid = false;
        try
        {
            paid = Dialogs.ShowDialog(payment);
            return paid;
        }
        finally
        {
            if (!paid) PaymentEnded?.Invoke(this, EventArgs.Empty); // the customer's screen doesn't stay on "paying"
        }
    }
}
