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

    /// <summary>What to call it; an order at a table has the table's name.</summary>
    public required string Label { get; init; }

    /// <summary>The table a new order sits at, and how many people; null for an order kept under a name.</summary>
    public int? TableId { get; init; }
    public int? Guests { get; init; }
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

    /// <summary>When the till worked out the prices it shows; see <see cref="CheckoutRequest.PricedAt"/>.</summary>
    public DateTime? PricedAt { get; init; }

    /// <summary>The waiter confirmed the customers are old enough. Asked once per order, when it first has items that need it.</summary>
    public bool AgeChecked { get; init; }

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
        if (label.Length == 0 && round.TableId is null) throw new BusinessRuleException(Loc.T("Err.OpenOrderNeedsName"));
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
            order = new Order { OpenedAt = now, OpenedByUserId = user.Id, ServerId = user.Id, Guests = CheckGuests(round.Guests) };
            if (round.TableId is { } tableId)
            {
                if (!features.Tables) throw new BusinessRuleException(Loc.T("Err.TablesOff"));
                order.Table = await FreeTableAsync(db, tableId, ct);
                label = order.Table.Name;
            }
            if (features.OrderNumbers)
            {
                order.OrderDay = now.Date;
                order.OrderNumber = await Checkout.TakeOrderNumberAsync(db, now.Date, ct);
            }
            db.Orders.Add(order);
        }

        if (round.CustomerId is { } customerId && !await db.Customers.AnyAsync(c => c.Id == customerId, ct))
            throw new BusinessRuleException(Loc.T("Err.CustomerNotFound"));
        // An order at a table is called after it (a bill split from one, "Table 4 (2)").
        if (order.Id == 0 || order.TableId is null) order.Label = label;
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
            line.UnitPrice = edit.UnitPrice is { } price ? Checkout.CheckPrice(price, settings.PriceUnit) : line.MenuPrice;
        }

        var added = round.NewLines.Count == 0 ? []
            : await Checkout.PriceAsync(db, round.NewLines, features, settings, order.OrderType, Checkout.PricingTime(round.PricedAt, now), ct);
        if (Checkout.CheckAge(features, settings, added, round.AgeChecked || order.AgeCheckedAt is not null) && order.AgeCheckedAt is null)
            (order.AgeCheckedByUserId, order.AgeCheckedAt) = (user.Id, now);
        if (!settings.AllowNegativeStock) await CheckStockAsync(db, added, ct);
        if (added.Count > 0) order.Rounds++;
        foreach (var l in added)
        {
            order.Lines.Add(new OrderLine
            {
                Product = l.Product, ProductId = l.Product.Id, ProductName = l.Name, Options = l.OptionsText, Note = l.Note,
                MenuPrice = l.MenuPrice, UnitPrice = l.Charged, UnitCost = l.Cost, Quantity = l.Quantity,
                DiscountType = l.DiscountType, DiscountValue = l.DiscountValue, AddedAt = now, Round = order.Rounds,
                Course = features.Courses ? l.Course : Course.None, IsHeld = features.Courses && l.Hold && l.Course != Course.None,
                RegularPrice = l.RegularPrice, PriceRuleName = l.RuleName,
                Modifiers = l.Options.Select(o => new OrderLineModifier
                {
                    ModifierId = o.ModifierId, GroupName = o.GroupName, Name = o.Name, Price = o.Price, Cost = o.Cost, PartNumber = o.Part,
                }).ToList(),
                Parts = l.Parts.Select(p => p.CopyTo(new OrderLinePart())).ToList(),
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
                    order.Lines[i].BelowCostApprovedAt = settings.PriceUnit.Round(PriceRules.NetEach(totals.Lines[i], order.Lines[i].Quantity));
        }

        // Items on hold print when their course is fired.
        if (order.Id == 0) order.Server = await db.Users.FirstAsync(u => u.Id == user.Id, ct);
        var tickets = features.KitchenTickets
            ? Checkout.AddTickets(db,
                added.Where(l => !features.Courses || !l.Hold || l.Course == Course.None)
                    .SelectMany(l => Checkout.TicketLines(features.Courses ? l : l with { Course = Course.None })),
                () => NewTicket(order, now, order.Rounds))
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
        var (user, settings, features) = await StartAsync(db, userId, tillId, ct);
        var order = await LoadOpenAsync(db, orderId, version, ct);
        var line = order.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw Changed();
        // An item on hold was never made: nobody needs to approve or hear about taking it off.
        var manager = line.IsHeld ? 0 : await VoidApproverAsync(db, user, approvedByUserId, ct);
        reason = line.IsHeld ? "" : CleanReason(reason);
        if (quantity < 1 || quantity > line.Quantity) throw new BusinessRuleException(Loc.T("Err.OnlyOnOrder", line.Quantity, line.ProductName));
        if (quantity == order.ItemCount) throw new BusinessRuleException(Loc.T("Err.VoidLastItem"));

        var now = DateTime.Now;
        var tickets = line.IsHeld ? [] : VoidLines(db, order, [(line, quantity)], reason, user.Id, manager, features, now);
        TakeOff(db, order, line, quantity, settings.PriceUnit);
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
        // Its lines stay on it, so it can still be seen what was ordered. What was only on hold needs no manager.
        var order = await LoadOpenAsync(db, orderId, version, ct);
        var sent = order.Lines.Where(l => !l.IsHeld).Select(l => (l, l.Quantity)).ToList();
        var manager = sent.Count == 0 ? 0 : await VoidApproverAsync(db, user, approvedByUserId, ct);
        reason = CleanReason(reason);
        var now = DateTime.Now;
        var tickets = VoidLines(db, order, sent, reason, user.Id, manager, features, now);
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
        var rootLabel = order.Table?.Name ?? (order.SplitFromOrderId is null
            ? order.Label
            : await db.Orders.Where(o => o.Id == rootId).Select(o => o.Label).FirstAsync(ct));
        var suffix = $" ({number})";
        var bill = new Order
        {
            Label = (rootLabel.Length + suffix.Length > MaxLabelLength ? rootLabel[..(MaxLabelLength - suffix.Length)] : rootLabel) + suffix,
            OrderType = order.OrderType, OpenedAt = order.OpenedAt, OpenedByUserId = user.Id, Rounds = order.Rounds,
            CartDiscountType = order.CartDiscountType, CartDiscountValue = order.CartDiscountValue,
            ApprovedByUserId = order.ApprovedByUserId, ApprovedReductionPercent = order.ApprovedReductionPercent,
            ServiceChargeRemovedByUserId = order.ServiceChargeRemovedByUserId, SplitFromOrderId = rootId,
            TableId = order.TableId, ServerId = order.ServerId, AgeCheckedByUserId = order.AgeCheckedByUserId, AgeCheckedAt = order.AgeCheckedAt,
        };

        var before = OrderPricing.Totals(order, settings, features);
        var reductionBefore = Reduction(order, before, settings);
        foreach (var line in order.Lines.Where(l => wanted.ContainsKey(l.Id)).ToList())
        {
            var quantity = wanted[line.Id];
            bill.Lines.Add(new OrderLine
            {
                ProductId = line.ProductId, ProductName = line.ProductName, Options = line.Options, Note = line.Note,
                MenuPrice = line.MenuPrice, UnitPrice = line.UnitPrice, UnitCost = line.UnitCost, Quantity = quantity,
                DiscountType = line.DiscountType, DiscountValue = DiscountFor(line, quantity, settings.PriceUnit), BelowCostApprovedAt = line.BelowCostApprovedAt,
                AddedAt = line.AddedAt, Round = line.Round, Course = line.Course, IsHeld = line.IsHeld,
                RegularPrice = line.RegularPrice, PriceRuleName = line.PriceRuleName,
                Modifiers = line.Modifiers.Select(m => new OrderLineModifier
                {
                    ModifierId = m.ModifierId, GroupName = m.GroupName, Name = m.Name, Price = m.Price, Cost = m.Cost, PartNumber = m.PartNumber,
                }).ToList(),
                Parts = PricedLine.FromOrder(line).Parts.Select(p => p.CopyTo(new OrderLinePart())).ToList(),
            });
            TakeOff(db, order, line, quantity, settings.PriceUnit);
        }

        if (order.CartDiscountType == DiscountType.Amount)
        {
            // What the whole order's discount really took off, shared by what is on each bill.
            var shares = CartCalculator.Allocate(before.CartDiscount, [BeforeCartDiscount(order, settings), BeforeCartDiscount(bill, settings)], settings.PriceUnit);
            (order.CartDiscountValue, bill.CartDiscountValue) = (shares[0], shares[1]);
        }
        // Sharing out the cents can tip either bill a hair over a limit the whole order was within: no new approval for that.
        if (reductionBefore <= Math.Max(settings.MaxCashierDiscountPercent, order.ApprovedReductionPercent))
        {
            foreach (var part in new[] { order, bill })
            {
                var reduction = Reduction(part, OrderPricing.Totals(part, settings, features), settings);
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

    // ---- Courses -----------------------------------------------------------------------------

    /// <summary>The guests are ready: sends the items on hold for <paramref name="course"/> to the kitchen.</summary>
    public async Task<OrderResult> FireAsync(int orderId, int version, Course course, int userId, string? tillId = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, _, features) = await StartAsync(db, userId, tillId, ct);
        var order = await LoadOpenAsync(db, orderId, version, ct);
        var lines = order.Lines.Where(l => l.IsHeld && l.Course == course).ToList();
        if (lines.Count == 0) throw Changed();

        var now = DateTime.Now;
        order.Rounds++;
        order.ChangedAt = now; // the bill printed before still matches: nothing was added
        foreach (var line in lines)
        {
            line.IsHeld = false;
            line.Round = order.Rounds;
        }
        var tickets = features.KitchenTickets
            ? Checkout.AddTickets(db, lines.SelectMany(l => Checkout.TicketLines(PricedLine.FromOrder(l))), () =>
            {
                var ticket = NewTicket(order, now, order.Rounds);
                ticket.Kind = TicketKind.Fire;
                return ticket;
            })
            : [];
        await SaveAsync(db, ct);
        return await ResultAsync(order, tickets, ct);
    }

    // ---- Tables ------------------------------------------------------------------------------

    /// <summary>How many people there are, and who looks after them.</summary>
    public async Task<Order> SetServiceAsync(int orderId, int version, int? guests, int? serverId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var order = await LoadOpenAsync(db, orderId, version, ct);
        if (serverId is not null && !await db.Users.AnyAsync(u => u.Id == serverId && u.IsActive, ct))
            throw new BusinessRuleException(Loc.T("Err.UserNotFound"));
        order.Guests = CheckGuests(guests);
        order.ServerId = serverId ?? order.ServerId;
        order.ChangedAt = DateTime.Now;
        await SaveAsync(db, ct);
        return (await GetAsync(order.Id, ct))!;
    }

    /// <summary>
    /// The party moves: everything open at one table, split bills included, goes to a free one. The stations that made
    /// something for them are told, so it is brought to the right place. Returns the tickets to print.
    /// </summary>
    public async Task<IReadOnlyList<int>> MoveTableAsync(int fromTableId, int toTableId, int userId, string? tillId = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, _, features) = await StartAsync(db, userId, tillId, ct);
        var orders = await AtTableAsync(db, fromTableId, ct);
        var to = await FreeTableAsync(db, toTableId, ct);

        var now = DateTime.Now;
        var tickets = new List<KitchenTicket>();
        foreach (var order in orders)
        {
            var from = order.Table!.Name;
            order.Label = order.Label.StartsWith(from, StringComparison.Ordinal) ? to.Name + order.Label[from.Length..] : to.Name;
            order.Table = to;
            order.ChangedAt = now;
            if (features.KitchenTickets) tickets.AddRange(await MovedTicketsAsync(db, order, $"{from} → {to.Name}", now, ct));
        }
        await SaveTablesAsync(db, ct);
        return tickets.Select(t => t.Id).ToList();
    }

    /// <summary>
    /// Two tables become one party with one bill, at <paramref name="intoTableId"/>: items, guests and tickets join its order,
    /// and bills split before are one again. Their discounts add up. Returns the order, and the tickets that tell the stations.
    /// </summary>
    public async Task<OrderResult> MergeTablesAsync(int fromTableId, int intoTableId, int userId, string? tillId = null, CancellationToken ct = default)
    {
        if (fromTableId == intoTableId) throw new BusinessRuleException(Loc.T("Err.MergeSameTable"));
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, settings, features) = await StartAsync(db, userId, tillId, ct);
        var moved = await AtTableAsync(db, fromTableId, ct);
        var there = await AtTableAsync(db, intoTableId, ct);

        var target = there.FirstOrDefault(o => o.SplitFromOrderId is null) ?? there[0];
        var sources = there.Where(o => o != target).Concat(moved).ToList();
        target.SplitFromOrderId = null; // the one bill of the table now
        return await JoinAsync(db, target, sources, target.Table!.Name, userId, settings, features, ct);
    }

    /// <summary>
    /// Two bills become one: everything on <paramref name="fromOrderId"/> goes to <paramref name="intoOrderId"/>, which keeps
    /// its name or table. For two tabs paid together, a tab that joins a table, or a split bill put back.
    /// </summary>
    public async Task<OrderResult> JoinOrdersAsync(int fromOrderId, int version, int intoOrderId, int userId, string? tillId = null, CancellationToken ct = default)
    {
        if (fromOrderId == intoOrderId) throw new BusinessRuleException(Loc.T("Err.JoinSameOrder"));
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, settings, features) = await StartAsync(db, userId, tillId, ct);
        var from = await LoadOpenAsync(db, fromOrderId, version, ct);
        // The other one as it is now: nobody at this till is looking at it.
        var intoVersion = await db.Orders.Where(o => o.Id == intoOrderId).Select(o => o.Version).FirstOrDefaultAsync(ct);
        var into = await LoadOpenAsync(db, intoOrderId, intoVersion, ct);
        return await JoinAsync(db, into, [from], into.Label, userId, settings, features, ct);
    }

    /// <summary>Puts everything on <paramref name="sources"/> on <paramref name="target"/>, called <paramref name="label"/> from now on.</summary>
    private async Task<OrderResult> JoinAsync(PosDbContext db, Order target, List<Order> sources, string label, int userId,
        StoreSettings settings, FeatureSet features, CancellationToken ct)
    {
        var all = sources.Prepend(target).ToList();
        var now = DateTime.Now;

        // What each order's own discount takes off now; together they are one discount in money on the joined bill, unless
        // it is the same percentage everywhere.
        var before = all.Select(o => (Order: o, Totals: OrderPricing.Totals(o, settings, features))).ToList();
        var samePercent = all.All(o => o.CartDiscountType == target.CartDiscountType && o.CartDiscountValue == target.CartDiscountValue
                                       && o.CartDiscountType != DiscountType.Amount);
        var discount = before.Sum(b => b.Totals.CartDiscount);
        var withinLimits = before.All(b => Reduction(b.Order, b.Totals, settings) <= Math.Max(settings.MaxCashierDiscountPercent, b.Order.ApprovedReductionPercent));

        var tickets = new List<KitchenTicket>();
        foreach (var source in sources)
        {
            // Not for bills of one table: what was made for them goes to the same place.
            if (features.KitchenTickets && (source.TableId != target.TableId || source.TableId is null))
                tickets.AddRange(await MovedTicketsAsync(db, source, $"{source.Table?.Name ?? source.Label} → {label}", now, ct, newLabel: label));

            foreach (var line in source.Lines.ToList())
            {
                source.Lines.Remove(line);
                target.Lines.Add(line);
            }
            foreach (var ticket in await db.KitchenTickets.Where(t => t.OrderId == source.Id).ToListAsync(ct)) ticket.Order = target;
            foreach (var taken in await db.OrderVoids.Where(v => v.OrderId == source.Id).ToListAsync(ct)) taken.Order = target;
            target.CustomerId ??= source.CustomerId;
            target.ApprovedByUserId ??= source.ApprovedByUserId;
            if (target.AgeCheckedAt is null) (target.AgeCheckedByUserId, target.AgeCheckedAt) = (source.AgeCheckedByUserId, source.AgeCheckedAt);
            if (source.Notes is { } note && !(target.Notes ?? "").Contains(note, StringComparison.Ordinal))
                target.Notes = QueryHelpers.Clean($"{target.Notes}\n{note}") is { Length: > 1000 } full ? full[..1000] : QueryHelpers.Clean($"{target.Notes}\n{note}");
            source.Status = OrderStatus.Merged;
            source.ClosedAt = now;
            source.ClosedByUserId = userId;
            Touch(source, now);
        }
        foreach (var ticket in tickets) ticket.Order = target;

        target.Label = label;
        // Split from a bill that is now on this one: it is the first bill itself.
        if (sources.Any(s => s.Id == target.SplitFromOrderId)) target.SplitFromOrderId = null;
        target.Rounds = all.Max(o => o.Rounds);
        target.Guests = all.Any(o => o.Guests is not null) ? all.Sum(o => o.Guests ?? 0) : null;
        // The charge comes back unless a manager took it off every one of them.
        if (all.Any(o => !o.ServiceChargeRemoved)) target.ServiceChargeRemovedByUserId = null;
        if (!samePercent)
            (target.CartDiscountType, target.CartDiscountValue) = discount > 0 ? (DiscountType.Amount, discount) : (DiscountType.None, 0);
        target.ApprovedReductionPercent = all.Max(o => o.ApprovedReductionPercent);
        if (withinLimits)
            target.ApprovedReductionPercent = Math.Max(target.ApprovedReductionPercent, Reduction(target, OrderPricing.Totals(target, settings, features), settings));
        Touch(target, now);

        await SaveTablesAsync(db, ct);
        return await ResultAsync(target, tickets, ct);
    }

    /// <summary>
    /// People who ordered under a name sit down: their order, with the bills split from it, goes to a free table and is
    /// called after it. The stations that made something for them are told.
    /// </summary>
    public async Task<OrderResult> SeatAsync(int orderId, int version, int tableId, int? guests, int userId, string? tillId = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, _, features) = await StartAsync(db, userId, tillId, ct);
        if (!features.Tables) throw new BusinessRuleException(Loc.T("Err.TablesOff"));
        var order = await LoadOpenAsync(db, orderId, version, ct);
        if (order.TableId is not null) throw new BusinessRuleException(Loc.T("Err.OrderHasTable", order.Label));
        var table = await FreeTableAsync(db, tableId, ct);
        var party = await PartyAsync(db, order, ct);
        var tickets = await RenameAsync(db, party, table, table.Name, features, ct);
        order.Guests = CheckGuests(guests) ?? order.Guests;
        foreach (var o in party) o.OrderType = OrderType.EatIn; // they sat down after all
        await SaveTablesAsync(db, ct);
        return await ResultAsync(order, tickets, ct);
    }

    /// <summary>The party leaves its table for the bar: its order goes on under <paramref name="name"/>, and the table is free again.</summary>
    public async Task<OrderResult> UnseatAsync(int orderId, int version, string name, int userId, string? tillId = null, CancellationToken ct = default)
    {
        name = name.Trim();
        if (name.Length == 0) throw new BusinessRuleException(Loc.T("Err.OpenOrderNeedsName"));
        if (name.Length > MaxLabelLength) throw new BusinessRuleException(Loc.T("Err.CallNameLength"));
        await using var db = await factory.CreateDbContextAsync(ct);
        var (_, _, features) = await StartAsync(db, userId, tillId, ct);
        var order = await LoadOpenAsync(db, orderId, version, ct);
        if (order.TableId is not { } tableId) throw new BusinessRuleException(Loc.T("Err.OrderHasNoTable", order.Label));
        var party = (await AtTableAsync(db, tableId, ct)).OrderBy(o => o.SplitFromOrderId is null ? 0 : 1).ThenBy(o => o.Id).ToList();
        var tickets = await RenameAsync(db, party, null, name, features, ct);
        await SaveAsync(db, ct);
        return await ResultAsync(order, tickets, ct);
    }

    /// <summary>An order and the open bills split from the same one, the first bill first.</summary>
    private static async Task<List<Order>> PartyAsync(PosDbContext db, Order order, CancellationToken ct)
    {
        var rootId = order.SplitFromOrderId ?? order.Id;
        var others = await db.Orders
            .Where(o => o.Status == OrderStatus.Open && o.Id != order.Id && (o.Id == rootId || o.SplitFromOrderId == rootId))
            .Select(o => new { o.Id, o.Version }).ToListAsync(ct);
        var party = new List<Order> { order };
        foreach (var o in others) party.Add(await LoadOpenAsync(db, o.Id, o.Version, ct));
        return party.OrderBy(o => o.SplitFromOrderId is null ? 0 : 1).ThenBy(o => o.Id).ToList();
    }

    /// <summary>Gives a whole party another table (or none) and name: "Table 4", and "Table 4 (2)" for a bill split from it.</summary>
    private static async Task<List<KitchenTicket>> RenameAsync(
        PosDbContext db, List<Order> party, DiningTable? table, string name, FeatureSet features, CancellationToken ct)
    {
        var now = DateTime.Now;
        var tickets = new List<KitchenTicket>();
        // With the first bill already paid, the oldest one left takes its place: it is what keeps the table busy.
        var first = party[0];
        if (first.SplitFromOrderId is not null)
        {
            first.SplitFromOrderId = null;
            foreach (var other in party.Skip(1)) other.SplitFromOrderId = first.Id;
        }
        foreach (var (order, i) in party.Select((o, i) => (o, i)))
        {
            var from = order.Label;
            var suffix = i == 0 ? "" : $" ({i + 1})";
            order.Label = (name.Length + suffix.Length > MaxLabelLength ? name[..(MaxLabelLength - suffix.Length)] : name) + suffix;
            order.Table = table;
            order.TableId = table?.Id;
            order.ChangedAt = now;
            if (features.KitchenTickets) tickets.AddRange(await MovedTicketsAsync(db, order, $"{from} → {order.Label}", now, ct));
        }
        return tickets;
    }

    private static int? CheckGuests(int? guests) =>
        guests is < 1 or > 500 ? throw new BusinessRuleException(Loc.T("Err.Guests")) : guests;

    private static async Task<DiningTable> FreeTableAsync(PosDbContext db, int tableId, CancellationToken ct)
    {
        var table = await db.DiningTables.FirstOrDefaultAsync(t => t.Id == tableId && t.IsActive, ct)
                    ?? throw new BusinessRuleException(Loc.T("Err.TableNotFound"));
        if (await db.Orders.AnyAsync(o => o.TableId == tableId && o.Status == OrderStatus.Open, ct))
            throw new BusinessRuleException(Loc.T("Err.TableBusy", table.Name));
        return table;
    }

    /// <summary>The orders open at a table (more than one when its bill was split), the first one first.</summary>
    private static async Task<List<Order>> AtTableAsync(PosDbContext db, int tableId, CancellationToken ct)
    {
        var ids = await db.Orders.Where(o => o.TableId == tableId && o.Status == OrderStatus.Open).OrderBy(o => o.Id)
            .Select(o => new { o.Id, o.Version }).ToListAsync(ct);
        if (ids.Count == 0) throw new BusinessRuleException(Loc.T("Err.TableFree"));
        var orders = new List<Order>();
        foreach (var o in ids) orders.Add(await LoadOpenAsync(db, o.Id, o.Version, ct));
        return orders;
    }

    /// <summary>A ticket for each station that already got something of the order (not what is still on hold).</summary>
    private static async Task<List<KitchenTicket>> MovedTicketsAsync(
        PosDbContext db, Order order, string detail, DateTime now, CancellationToken ct, string? newLabel = null)
    {
        var stations = await db.KitchenTickets
            .Where(t => t.OrderId == order.Id && (t.Kind == TicketKind.Order || t.Kind == TicketKind.Fire) && t.Station!.IsActive)
            .Select(t => t.StationId).Distinct().ToListAsync(ct);
        return stations.Select(station =>
        {
            var ticket = NewTicket(order, now, round: 1);
            ticket.StationId = station;
            ticket.Kind = TicketKind.Moved;
            ticket.Detail = detail;
            ticket.CallName = newLabel ?? order.Label;
            db.KitchenTickets.Add(ticket);
            return ticket;
        }).ToList();
    }

    private static async Task SaveTablesAsync(PosDbContext db, CancellationToken ct)
    {
        try
        {
            await SaveAsync(db, ct);
        }
        catch (TillConflictException)
        {
            throw new BusinessRuleException(Loc.T("Err.TableTaken")); // somebody was seated there a moment earlier
        }
    }

    // ---- Shared ------------------------------------------------------------------------------

    /// <summary>The order to change or pay (tracked, with its items), refused when it isn't as the till showed it.</summary>
    internal static async Task<Order> LoadOpenAsync(PosDbContext db, int orderId, int version, CancellationToken ct)
    {
        var order = await db.Orders
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Modifiers)
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Product).ThenInclude(p => p!.Station)
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Product).ThenInclude(p => p!.Category)
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Parts).ThenInclude(p => p.Product).ThenInclude(p => p!.Station)
            .Include(o => o.Table)
            .Include(o => o.Server)
            .AsSplitQuery()
            .FirstOrDefaultAsync(o => o.Id == orderId, ct);
        return order switch
        {
            null => throw Changed(),
            { Status: OrderStatus.Paid } => throw new OrderChangedException(Loc.T("Err.OrderPaid", order.Label)),
            { Status: OrderStatus.Merged } => throw new OrderChangedException(Loc.T("Err.OrderMerged", order.Label)),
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

    private static decimal Reduction(Order order, CartTotals totals, StoreSettings settings) =>
        PriceRules.ReductionPercent(order.Lines.Select(l => (l.MenuPrice, l.Quantity)).ToList(), totals, settings.PriceUnit);

    private static decimal BeforeCartDiscount(Order order, StoreSettings settings) =>
        CartCalculator.Calculate(
            order.Lines.Select(l => new CartLineInput(l.UnitPrice, l.Quantity, l.DiscountType, l.DiscountValue)).ToList(),
            DiscountType.None, 0, taxRatePercent: 0, pricesIncludeTax: true, unit: settings.PriceUnit).Total;

    /// <summary>The line's discount for part of it: money goes with the items it is for, a percentage stays the same.</summary>
    private static decimal DiscountFor(OrderLine line, int quantity, MoneyUnit unit) =>
        line.DiscountType == DiscountType.Amount ? unit.Round(line.DiscountValue * quantity / line.Quantity) : line.DiscountValue;

    private static void TakeOff(PosDbContext db, Order order, OrderLine line, int quantity, MoneyUnit unit)
    {
        if (quantity >= line.Quantity)
        {
            order.Lines.Remove(line);
            db.OrderLines.Remove(line);
            return;
        }
        if (line.DiscountType == DiscountType.Amount) line.DiscountValue = unit.Round(line.DiscountValue - DiscountFor(line, quantity, unit));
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
            items.SelectMany(i => Checkout.TicketLines(PricedLine.FromOrder(i.Line) with { Quantity = i.Quantity })),
            () =>
            {
                var ticket = NewTicket(order, now, round: 1);
                ticket.Kind = TicketKind.Void;
                ticket.Detail = reason;
                return ticket;
            });
    }

    private static KitchenTicket NewTicket(Order order, DateTime now, int round) => new()
    {
        Order = order, CreatedAt = now, OrderNumber = order.OrderNumber, OrderType = order.OrderType, CallName = order.Label, Round = round,
        ServerName = order.Server?.FullName,
    };

    /// <summary>Counted items are only taken from the stock when the order is paid, so what open orders hold is left for them.</summary>
    private static async Task CheckStockAsync(PosDbContext db, IReadOnlyList<PricedLine> added, CancellationToken ct)
    {
        var counted = added.SelectMany(l => l.Contents.Select(p => (Product: p, l.Quantity))).Where(x => x.Product.TrackStock).GroupBy(x => x.Product).ToList();
        if (counted.Count == 0) return;
        var ids = counted.Select(g => g.Key.Id).ToList();
        var inCombos = await db.OrderLineParts.Where(p => ids.Contains(p.ProductId) && p.OrderLine!.Order!.Status == OrderStatus.Open)
            .GroupBy(p => p.ProductId).Select(g => new { g.Key, Quantity = g.Sum(p => p.OrderLine!.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);
        var held = await db.OrderLines.Where(l => ids.Contains(l.ProductId) && l.Order!.Status == OrderStatus.Open)
            .GroupBy(l => l.ProductId).Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);
        foreach (var item in counted)
        {
            var left = item.Key.StockQuantity - held.GetValueOrDefault(item.Key.Id) - inCombos.GetValueOrDefault(item.Key.Id);
            var wanted = item.Sum(l => l.Quantity);
            if (wanted > left) throw new BusinessRuleException(Loc.T("Err.NotEnoughStock", item.Key.Name, Math.Max(0, left), wanted));
        }
    }

    private static IQueryable<Order> Full(IQueryable<Order> orders) =>
        orders
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Modifiers)
            .Include(o => o.Lines.OrderBy(l => l.Id)).ThenInclude(l => l.Parts)
            .Include(o => o.Customer)
            .Include(o => o.OpenedBy)
            .Include(o => o.Server)
            .Include(o => o.Table)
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
