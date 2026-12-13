using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using UniPos.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>Another till changed, paid or cancelled the open order meanwhile: it must be loaded again first.</summary>
public sealed class OrderChangedException(string message) : BusinessRuleException(message);

/// <summary>A discount or price changed on an item already on the order (its quantity only changes by taking items off).</summary>
/// <param name="UnitPrice">A typed price, or null for the menu price it was ordered at.</param>
public sealed record OrderLineEdit(int LineId, DiscountType DiscountType, decimal DiscountValue, decimal? UnitPrice);

/// <summary>An order to keep open, or another round for one already open.</summary>
public sealed record OrderRound
{
    public required int UserId { get; init; }

    /// <summary>The till (PC ID), for the features switched on there.</summary>
    public string? TillId { get; init; }

    /// <summary>The open order this adds to; null opens a new one.</summary>
    public int? OrderId { get; init; }

    /// <summary>The version of it the till showed.</summary>
    public int Version { get; init; }

    public required string Label { get; init; }
    public OrderType OrderType { get; init; }
    public int? CustomerId { get; init; }
    public string? Notes { get; init; }
    public DiscountType CartDiscountType { get; init; }
    public decimal CartDiscountValue { get; init; }

    /// <summary>Items to send to the kitchen now.</summary>
    public IReadOnlyList<CheckoutLine> NewLines { get; init; } = [];

    /// <summary>Discounts and prices changed on the items sent before; lines left out stay as they are.</summary>
    public IReadOnlyList<OrderLineEdit> Edits { get; init; } = [];

    /// <summary>Manager who approved a discount or price above the cashier's limit (if any).</summary>
    public int? ApprovedByUserId { get; init; }

    public bool RemoveServiceCharge { get; init; }
    public int? ServiceChargeApprovedByUserId { get; init; }
}

/// <summary>The order as saved, and the kitchen tickets to print for what just changed.</summary>
public sealed record OrderResult(Order Order, IReadOnlyList<int> TicketIds);

/// <summary>An open order in the list, with what it comes to now.</summary>
public sealed record OpenOrderRow(Order Order, decimal Total);

public sealed record SplitItem(int LineId, int Quantity);

/// <summary>
/// Orders kept open and paid later, shared by every till. Everything on one was sent to the kitchen: a round is saved
/// with its tickets, and taking an item off again needs a manager and tells the station. Each change checks that no other
/// till changed the order since it was shown. <see cref="SalesService"/> turns a paid order into a sale.
/// </summary>
public class OrderService(IDbContextFactory<PosDbContext> factory)
{
    public const int MaxLabelLength = 60;

    /// <summary>The open orders, oldest first.</summary>
    public async Task<List<OpenOrderRow>> GetOpenAsync(string? tillId = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new StoreSettings();
        var features = await FeatureService.ReadAsync(db, tillId, ct);
        var orders = await Full(db.Orders.AsNoTracking()).Where(o => o.Status == OrderStatus.Open)
            .OrderBy(o => o.OpenedAt).ThenBy(o => o.Id).ToListAsync(ct);
        return orders.Select(o => new OpenOrderRow(o, OrderPricing.Totals(o, settings, features).Total)).ToList();
    }

    public async Task<int> CountOpenAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Orders.CountAsync(o => o.Status == OrderStatus.Open, ct);
    }

    public async Task<Order?> GetAsync(int orderId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await Full(db.Orders.AsNoTracking()).FirstOrDefaultAsync(o => o.Id == orderId, ct);
    }

    /// <summary>Opens an order, or adds a round to one (and saves its changed details), with the kitchen tickets of the new items.</summary>
    public Task<OrderResult> SaveAsync(OrderRound round, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(() => SaveOnceAsync(round, ct), ct);

    private async Task<OrderResult> SaveOnceAsync(OrderRound round, CancellationToken ct)
    {
        var label = round.Label.Trim();
        if (label.Length == 0) throw new BusinessRuleException(Loc.T("Err.OpenOrderNeedsName"));
        if (label.Length > MaxLabelLength) throw new BusinessRuleException(Loc.T("Err.CallNameLength"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var (user, settings, features) = await StartAsync(db, round.UserId, round.TillId, ct);

        var now = DateTime.Now;
        Order order;
        if (round.OrderId is { } id)
        {
            order = await LoadOpenAsync(db, id, round.Version, ct);
        }
        else
        {
            if (!features.OpenOrders) throw new BusinessRuleException(Loc.T("Err.OpenOrdersOff"));
            if (round.NewLines.Count == 0) throw new BusinessRuleException(Loc.T("Err.CartEmpty"));
            order = new Order { OpenedAt = now, OpenedByUserId = user.Id };
            if (features.OrderNumbers)
            {
                order.OrderDay = now.Date;
                order.OrderNumber = await Checkout.TakeOrderNumberAsync(db, now.Date, ct);
            }
            db.Orders.Add(order);
        }

        if (round.CustomerId is { } customerId && !await db.Customers.AnyAsync(c => c.Id == customerId, ct))
            throw new BusinessRuleException(Loc.T("Err.CustomerNotFound"));
        order.Label = label;
        // One taken as takeaway elsewhere stays so at a till that doesn't offer it.
        order.OrderType = round.OrderType == OrderType.Takeaway && (features.Takeaway || order.OrderType == OrderType.Takeaway)
            ? OrderType.Takeaway : OrderType.EatIn;
        order.CustomerId = round.CustomerId;
        order.Notes = QueryHelpers.Clean(round.Notes);
        order.CartDiscountType = round.CartDiscountType;
        order.CartDiscountValue = round.CartDiscountType == DiscountType.None ? 0 : round.CartDiscountValue;
        Touch(order, now);

        // The service charge comes off with a manager; anyone may put it back.
        if (!round.RemoveServiceCharge)
            order.ServiceChargeRemovedByUserId = null;
        else if (!order.ServiceChargeRemoved)
            order.ServiceChargeRemovedByUserId =
                await Checkout.ApproverAsync(db, user, round.ServiceChargeApprovedByUserId, Permission.RemoveServiceCharge, ct)
                ?? throw new BusinessRuleException(Loc.T("Err.ServiceChargeNeedsApproval"));

        foreach (var edit in round.Edits)
        {
            var line = order.Lines.FirstOrDefault(l => l.Id == edit.LineId) ?? throw Changed();
            line.DiscountType = edit.DiscountType;
            line.DiscountValue = edit.DiscountType == DiscountType.None ? 0 : edit.DiscountValue;
            line.UnitPrice = edit.UnitPrice is { } price ? Checkout.CheckPrice(price) : line.MenuPrice;
        }

        var added = round.NewLines.Count == 0 ? [] : await Checkout.PriceAsync(db, round.NewLines, ct);
        if (!settings.AllowNegativeStock) await CheckStockAsync(db, added, ct);
        if (added.Count > 0) order.Rounds++;
        foreach (var l in added)
        {
            order.Lines.Add(new OrderLine
            {
                Product = l.Product, ProductId = l.Product.Id, ProductName = l.Name, Options = l.OptionsText, Note = l.Note,
                MenuPrice = l.MenuPrice, UnitPrice = l.Charged, UnitCost = l.Cost, Quantity = l.Quantity,
                DiscountType = l.DiscountType, DiscountValue = l.DiscountValue, AddedAt = now, Round = order.Rounds,
                Modifiers = l.Options.Select(o => new OrderLineModifier
                {
                    ModifierId = o.ModifierId, GroupName = o.GroupName, Name = o.Name, Price = o.Price, Cost = o.Cost,
                }).ToList(),
            });
        }

        // Approved once, it stays approved: adding a round later, or paying at another till, doesn't ask again.
        var totals = OrderPricing.Totals(order, settings, features);
        var approval = await Checkout.EnforcePriceRulesAsync(db, user, round.ApprovedByUserId, totals,
            order.Lines.Select(PricedLine.FromOrder).ToList(), settings, order.ApprovedReductionPercent, ct);
        if (approval.ManagerApproved)
        {
            order.ApprovedByUserId = approval.ApprovedBy;
            order.ApprovedReductionPercent = Math.Max(order.ApprovedReductionPercent, approval.ReductionPercent);
            for (var i = 0; i < order.Lines.Count; i++)
                if (PriceRules.IsBelowCost(totals.Lines[i], order.Lines[i].Quantity, order.Lines[i].UnitCost))
                    order.Lines[i].BelowCostApprovedAt = Money.Round(PriceRules.NetEach(totals.Lines[i], order.Lines[i].Quantity));
        }

        var tickets = features.KitchenTickets
            ? Checkout.AddTickets(db, added.Select(Checkout.TicketLine), () => NewTicket(order, now, order.Rounds))
            : [];
        await SaveAsync(db, ct);
        return await ResultAsync(order, tickets, ct);
    }

    /// <summary>
    /// Takes some of an item off an order after it was sent. Needs a manager (the user or <paramref name="approvedByUserId"/>),
    /// is recorded with the reason, and the station that makes it gets a VOID ticket.
    /// </summary>
    public async Task<OrderResult> VoidItemAsync(int orderId, int version, int lineId, int quantity, string reason, int userId,
        int? approvedByUserId = null, string? tillId = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var (user, _, features) = await StartAsync(db, userId, tillId, ct);
        var manager = await VoidApproverAsync(db, user, approvedByUserId, ct);
        reason = CleanReason(reason);

        var order = await LoadOpenAsync(db, orderId, version, ct);
        var line = order.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw Changed();
        if (quantity < 1 || quantity > line.Quantity) throw new BusinessRuleException(Loc.T("Err.OnlyOnOrder", line.Quantity, line.ProductName));
        if (quantity == order.ItemCount) throw new BusinessRuleException(Loc.T("Err.VoidLastItem"));

        var now = DateTime.Now;
        var tickets = VoidLines(db, order, [(line, quantity)], reason, user.Id, manager, features, now);
        TakeOff(db, order, line, quantity);
        Touch(order, now);
        await SaveAsync(db, ct);
        return await ResultAsync(order, tickets, ct);
    }

    /// <summary>Cancels an order nobody will pay: a manager, with a reason; every item on it is recorded and its station told.</summary>
    public async Task<OrderResult> CancelAsync(int orderId, int version, string reason, int userId, int? approvedByUserId = null,
        string? tillId = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var (user, _, features) = await StartAsync(db, userId, tillId, ct);
        var manager = await VoidApproverAsync(db, user, approvedByUserId, ct);
        reason = CleanReason(reason);

        // Its lines stay on it, so it can still be seen what was ordered.
        var order = await LoadOpenAsync(db, orderId, version, ct);
        var now = DateTime.Now;
        var tickets = VoidLines(db, order, order.Lines.Select(l => (l, l.Quantity)).ToList(), reason, user.Id, manager, features, now);
        order.Status = OrderStatus.Cancelled;
        order.ClosedAt = now;
        order.ClosedByUserId = user.Id;
        order.CancelReason = reason;
        Touch(order, now);
        await SaveAsync(db, ct);
        return await ResultAsync(order, tickets, ct);
    }

    /// <summary>
    /// Moves items to a bill of their own, open like the first and paid separately. Discounts stay with their items, and a
    /// discount in money on the whole order is shared between the two bills. Returns the new bill.
    /// </summary>
    public async Task<Order> SplitAsync(int orderId, int version, IReadOnlyList<SplitItem> items, int userId, string? tillId = null,
        CancellationToken ct = default)
    {
        var wanted = items.Where(i => i.Quantity > 0).GroupBy(i => i.LineId).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
        if (wanted.Count == 0) throw new BusinessRuleException(Loc.T("Err.SplitNothing"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var (user, settings, features) = await StartAsync(db, userId, tillId, ct);
        var order = await LoadOpenAsync(db, orderId, version, ct);
        foreach (var (lineId, quantity) in wanted)
        {
            var line = order.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw Changed();
            if (quantity > line.Quantity) throw new BusinessRuleException(Loc.T("Err.OnlyOnOrder", line.Quantity, line.ProductName));
        }
        if (wanted.Values.Sum() == order.ItemCount) throw new BusinessRuleException(Loc.T("Err.SplitEverything"));

        var now = DateTime.Now;
        var rootId = order.SplitFromOrderId ?? order.Id;
        var number = await db.Orders.CountAsync(o => o.SplitFromOrderId == rootId, ct) + 2;
        var rootLabel = order.SplitFromOrderId is null
            ? order.Label
            : await db.Orders.Where(o => o.Id == rootId).Select(o => o.Label).FirstAsync(ct);
        var suffix = $" ({number})";
        var bill = new Order
        {
            Label = (rootLabel.Length + suffix.Length > MaxLabelLength ? rootLabel[..(MaxLabelLength - suffix.Length)] : rootLabel) + suffix,
            OrderType = order.OrderType, OpenedAt = order.OpenedAt, OpenedByUserId = user.Id, Rounds = order.Rounds,
            CartDiscountType = order.CartDiscountType, CartDiscountValue = order.CartDiscountValue,
            ApprovedByUserId = order.ApprovedByUserId, ApprovedReductionPercent = order.ApprovedReductionPercent,
            ServiceChargeRemovedByUserId = order.ServiceChargeRemovedByUserId, SplitFromOrderId = rootId,
        };

        var before = OrderPricing.Totals(order, settings, features);
        var reductionBefore = Reduction(order, before);
        foreach (var line in order.Lines.Where(l => wanted.ContainsKey(l.Id)).ToList())
        {
            var quantity = wanted[line.Id];
            bill.Lines.Add(new OrderLine
            {
                ProductId = line.ProductId, ProductName = line.ProductName, Options = line.Options, Note = line.Note,
                MenuPrice = line.MenuPrice, UnitPrice = line.UnitPrice, UnitCost = line.UnitCost, Quantity = quantity,
                DiscountType = line.DiscountType, DiscountValue = DiscountFor(line, quantity), BelowCostApprovedAt = line.BelowCostApprovedAt,
                AddedAt = line.AddedAt, Round = line.Round,
                Modifiers = line.Modifiers.Select(m => new OrderLineModifier
                {
                    ModifierId = m.ModifierId, GroupName = m.GroupName, Name = m.Name, Price = m.Price, Cost = m.Cost,
                }).ToList(),
            });
            TakeOff(db, order, line, quantity);
        }

        if (order.CartDiscountType == DiscountType.Amount)
        {
            // What the whole order's discount really took off, shared by what is on each bill.
            var shares = CartCalculator.Allocate(before.CartDiscount, [BeforeCartDiscount(order), BeforeCartDiscount(bill)]);
            (order.CartDiscountValue, bill.CartDiscountValue) = (shares[0], shares[1]);
        }
        // Sharing out the cents can tip either bill a hair over a limit the whole order was within: no new approval for that.
        if (reductionBefore <= Math.Max(settings.MaxCashierDiscountPercent, order.ApprovedReductionPercent))
        {
            foreach (var part in new[] { order, bill })
            {
                var reduction = Reduction(part, OrderPricing.Totals(part, settings, features));
                if (reduction <= reductionBefore + 1m) part.ApprovedReductionPercent = Math.Max(part.ApprovedReductionPercent, reduction);
            }
        }

        Touch(order, now);
        Touch(bill, now);
        db.Orders.Add(bill);
        await SaveAsync(db, ct);
        return (await GetAsync(bill.Id, ct))!;
    }

    /// <summary>Remembers that the bill was printed (shown in the list). Not a change to the order: other tills can go on with it.</summary>
    public async Task MarkBillPrintedAsync(int orderId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = DateTime.Now;
        await db.Orders.Where(o => o.Id == orderId && o.Status == OrderStatus.Open)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.BillPrintedAt, now), ct);
    }

    // ---- Shared ------------------------------------------------------------------------------

    /// <summary>The order to change or pay (tracked, with its items), refused when it isn't as the till showed it.</summary>
    internal static async Task<Order> LoadOpenAsync(PosDbContext db, int orderId, int version, CancellationToken ct)
    {
        var order = await db.Orders
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Modifiers)
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Product).ThenInclude(p => p!.Station)
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Product).ThenInclude(p => p!.Category)
            .AsSplitQuery()
            .FirstOrDefaultAsync(o => o.Id == orderId, ct);
        return order switch
        {
            null => throw Changed(),
            { Status: OrderStatus.Paid } => throw new OrderChangedException(Loc.T("Err.OrderPaid", order.Label)),
            { Status: OrderStatus.Cancelled } => throw new OrderChangedException(Loc.T("Err.OrderCancelled", order.Label)),
            _ when order.Version != version => throw Changed(),
            _ => order,
        };
    }

    private static OrderChangedException Changed() => new(Loc.T("Err.OrderChanged"));

    private async Task<OrderResult> ResultAsync(Order order, List<KitchenTicket> tickets, CancellationToken ct) =>
        new((await GetAsync(order.Id, ct))!, tickets.Select(t => t.Id).ToList());

    private static async Task<(User User, StoreSettings Settings, FeatureSet Features)> StartAsync(
        PosDbContext db, int userId, string? tillId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct)
                   ?? throw new BusinessRuleException(Loc.T("Err.CashierInactive"));
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new StoreSettings();
        return (user, settings, await FeatureService.ReadAsync(db, tillId, ct));
    }

    private static void Touch(Order order, DateTime now)
    {
        order.ChangedAt = now;
        order.BillPrintedAt = null; // a bill printed before no longer matches
    }

    private static string CleanReason(string reason)
    {
        var text = QueryHelpers.Clean(reason) ?? throw new BusinessRuleException(Loc.T("Err.EnterReason"));
        return text.Length > 200 ? text[..200] : text;
    }

    private static async Task<int> VoidApproverAsync(PosDbContext db, User user, int? approverId, CancellationToken ct) =>
        await Checkout.ApproverAsync(db, user, approverId, Permission.VoidSentItems, ct)
        ?? throw new BusinessRuleException(Loc.T("Err.VoidItemNeedsApproval"));

    private static decimal Reduction(Order order, CartTotals totals) =>
        PriceRules.ReductionPercent(order.Lines.Select(l => (l.MenuPrice, l.Quantity)).ToList(), totals);

    private static decimal BeforeCartDiscount(Order order) =>
        CartCalculator.Calculate(
            order.Lines.Select(l => new CartLineInput(l.UnitPrice, l.Quantity, l.DiscountType, l.DiscountValue)).ToList(),
            DiscountType.None, 0, taxRatePercent: 0, pricesIncludeTax: true).Total;

    /// <summary>The line's discount for part of it: money goes with the items it is for, a percentage stays the same.</summary>
    private static decimal DiscountFor(OrderLine line, int quantity) =>
        line.DiscountType == DiscountType.Amount ? Money.Round(line.DiscountValue * quantity / line.Quantity) : line.DiscountValue;

    private static void TakeOff(PosDbContext db, Order order, OrderLine line, int quantity)
    {
        if (quantity >= line.Quantity)
        {
            order.Lines.Remove(line);
            db.OrderLines.Remove(line);
            return;
        }
        if (line.DiscountType == DiscountType.Amount) line.DiscountValue -= DiscountFor(line, quantity);
        line.Quantity -= quantity;
    }

    private static List<KitchenTicket> VoidLines(PosDbContext db, Order order, IReadOnlyList<(OrderLine Line, int Quantity)> items,
        string reason, int userId, int manager, FeatureSet features, DateTime now)
    {
        foreach (var (line, quantity) in items)
        {
            order.Voids.Add(new OrderVoid
            {
                At = now, ProductName = line.ProductName, Options = line.Options, Quantity = quantity, UnitPrice = line.UnitPrice,
                Reason = reason, UserId = userId, ApprovedByUserId = manager,
            });
        }
        if (!features.KitchenTickets) return [];
        return Checkout.AddTickets(db,
            items.Select(i => (i.Line.Product!, new KitchenTicketLine
            {
                ProductName = i.Line.ProductName, Options = i.Line.Options, Note = i.Line.Note, Quantity = i.Quantity,
            })),
            () =>
            {
                var ticket = NewTicket(order, now, round: 1);
                ticket.Kind = TicketKind.Void;
                ticket.VoidReason = reason;
                return ticket;
            });
    }

    private static KitchenTicket NewTicket(Order order, DateTime now, int round) => new()
    {
        Order = order, CreatedAt = now, OrderNumber = order.OrderNumber, OrderType = order.OrderType, CallName = order.Label, Round = round,
    };

    /// <summary>Counted items are only taken from the stock when the order is paid, so what open orders hold is left for them.</summary>
    private static async Task CheckStockAsync(PosDbContext db, IReadOnlyList<PricedLine> added, CancellationToken ct)
    {
        var counted = added.Where(l => l.Product.TrackStock).GroupBy(l => l.Product).ToList();
        if (counted.Count == 0) return;
        var ids = counted.Select(g => g.Key.Id).ToList();
        var held = await db.OrderLines.Where(l => ids.Contains(l.ProductId) && l.Order!.Status == OrderStatus.Open)
            .GroupBy(l => l.ProductId).Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);
        foreach (var item in counted)
        {
            var left = item.Key.StockQuantity - held.GetValueOrDefault(item.Key.Id);
            var wanted = item.Sum(l => l.Quantity);
            if (wanted > left) throw new BusinessRuleException(Loc.T("Err.NotEnoughStock", item.Key.Name, Math.Max(0, left), wanted));
        }
    }

    private static IQueryable<Order> Full(IQueryable<Order> orders) =>
        orders
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Modifiers)
            .Include(o => o.Customer)
            .Include(o => o.OpenedBy)
            .AsSplitQuery();

    private static async Task SaveAsync(PosDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw Changed(); // another till saved it between our reading it and now
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            throw new TillConflictException(Loc.T("Err.ConcurrentSale")); // the same order number: tried again with the next
        }
    }
}
