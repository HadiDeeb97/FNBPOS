using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>An option as sold: copied, so a receipt stays right after the menu changes.</summary>
internal sealed record PickedOption(int? ModifierId, string GroupName, string Name, decimal Price, decimal Cost);

/// <summary>An item being sold or added to an open order: with its price, cost and options as charged.</summary>
internal sealed record PricedLine(
    Product Product, string Name, string OptionsText, IReadOnlyList<PickedOption> Options, string? Note, int Quantity,
    decimal MenuPrice, decimal Charged, decimal Cost, DiscountType DiscountType, decimal DiscountValue)
{
    /// <summary>What one brought in when a manager approved it below cost (items of an open order).</summary>
    public decimal? BelowCostApprovedAt { get; init; }

    public Course Course { get; init; }
    public bool Hold { get; init; }

    public CartLineInput ToInput() => new(Charged, Quantity, DiscountType, DiscountValue);

    public static PricedLine FromOrder(OrderLine l) => new(
        l.Product!, l.ProductName, l.Options,
        l.Modifiers.OrderBy(m => m.Id).Select(m => new PickedOption(m.ModifierId, m.GroupName, m.Name, m.Price, m.Cost)).ToList(),
        l.Note, l.Quantity, l.MenuPrice, l.UnitPrice, l.UnitCost, l.DiscountType, l.DiscountValue)
    {
        BelowCostApprovedAt = l.BelowCostApprovedAt, Course = l.Course, Hold = l.IsHeld,
    };
}

/// <summary>What selling and open orders share, so both price, approve, number and send items in exactly the same way.</summary>
internal static class Checkout
{
    /// <summary>
    /// The items asked for, with their options, at the menu's prices now. Refused when one is gone from the menu, sold out
    /// or asked for with options it doesn't offer.
    /// </summary>
    public static async Task<List<PricedLine>> PriceAsync(PosDbContext db, IReadOnlyList<CheckoutLine> lines, CancellationToken ct)
    {
        if (lines.Any(l => l.Quantity <= 0)) throw new BusinessRuleException(Loc.T("Err.QtyAtLeastOne"));
        if (lines.Any(l => l.Note?.Trim().Length > 200)) throw new BusinessRuleException(Loc.T("Err.LineNoteLength"));

        // Tracked: their stock changes when they are sold.
        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await ProductService.WithOptions(db.Products)
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        var priced = new List<PricedLine>();
        foreach (var line in lines)
        {
            if (!products.TryGetValue(line.ProductId, out var p) || !p.IsActive)
                throw new BusinessRuleException(Loc.T("Err.ItemUnavailable"));
            if (p.SoldOut) throw new BusinessRuleException(Loc.T("Err.ItemSoldOut", p.Name));
            if (ModifierRules.Problem(p, line.PickedOptions) is { } problem) throw new BusinessRuleException(problem);
            // The price charged: the menu price, or one typed at the till (to the cent, and more than nothing).
            var typed = line.UnitPrice is { } price ? CheckPrice(price) : (decimal?)null;

            var options = ModifierRules.Ordered(p, line.PickedOptions);
            var menuPrice = ModifierRules.Price(p, options);
            priced.Add(new PricedLine(
                p, p.Name, ModifierRules.Describe(options),
                options.Select(o => new PickedOption(o.Id, o.ModifierGroup!.Name, o.Name, o.Price, o.Cost)).ToList(),
                QueryHelpers.Clean(line.Note), line.Quantity, menuPrice, typed ?? menuPrice, ModifierRules.Cost(p, options),
                line.DiscountType, line.DiscountValue) { Course = line.Course, Hold = line.Hold });
        }
        return priced;
    }

    public static decimal CheckPrice(decimal typed) =>
        Money.Round(typed) is var price && price > 0 ? price : throw new BusinessRuleException(Loc.T("Err.PriceMustBePositive"));

    /// <param name="ReductionPercent">The biggest reduction from the menu prices.</param>
    /// <param name="ManagerApproved">A manager sold it, or approved it now (nothing to approve: false).</param>
    /// <param name="ApprovedBy">That manager.</param>
    public sealed record Approval(decimal ReductionPercent, bool ManagerApproved, int? ApprovedBy);

    /// <summary>
    /// A cashier needs a manager's approval to give more than the discount limit off the menu prices (typed prices and
    /// discounts together), or to sell anything below cost. On an open order, what was approved before stays approved.
    /// </summary>
    public static async Task<Approval> EnforcePriceRulesAsync(PosDbContext db, User user, int? approverId, CartTotals totals,
        IReadOnlyList<PricedLine> lines, StoreSettings settings, decimal approvedPercent, CancellationToken ct)
    {
        var reduction = PriceRules.ReductionPercent(lines.Select(l => (l.MenuPrice, l.Quantity)).ToList(), totals);
        var belowCost = lines
            .Where((l, i) => PriceRules.IsBelowCost(totals.Lines[i], l.Quantity, l.Cost)
                             && !PriceRules.IsStillApproved(PriceRules.NetEach(totals.Lines[i], l.Quantity), l.BelowCostApprovedAt))
            .Select(l => l.Name)
            .ToList();
        if (reduction <= Math.Max(settings.MaxCashierDiscountPercent, approvedPercent) && belowCost.Count == 0)
            return new Approval(reduction, false, null);

        if (await ApproverAsync(db, user, approverId, Permission.OverrideDiscountLimit, ct) is { } manager)
            return new Approval(reduction, true, manager);

        throw new BusinessRuleException(belowCost.Count > 0
            ? Loc.T("Err.BelowCostNeedsApproval", string.Join(", ", belowCost))
            : Loc.T("Err.DiscountNeedsApproval", settings.MaxCashierDiscountPercent));
    }

    /// <summary>Who allows it: the user, when they may; else the approver, when they may; else null.</summary>
    public static async Task<int?> ApproverAsync(PosDbContext db, User user, int? approverId, Permission permission, CancellationToken ct)
    {
        if (Permissions.Has(user.Role, permission)) return user.Id;
        if (approverId is null) return null;
        var approver = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == approverId && u.IsActive, ct);
        return approver is not null && Permissions.Has(approver.Role, permission) ? approver.Id : null;
    }

    /// <summary>
    /// The day's next order number, taken for a sale or an open order. Two tills taking the same one at once: the second
    /// save fails on the number's key and tries again with the next.
    /// </summary>
    public static async Task<int> TakeOrderNumberAsync(PosDbContext db, DateTime day, CancellationToken ct)
    {
        var taken = await db.DailyOrderNumbers.Where(n => n.Day == day).MaxAsync(n => (int?)n.Number, ct) ?? 0;
        var sold = await db.Sales.Where(s => s.OrderDay == day).MaxAsync(s => s.OrderNumber, ct) ?? 0;
        var number = Math.Max(taken, sold) + 1;
        db.DailyOrderNumbers.Add(new DailyOrderNumber { Day = day, Number = number });
        return number;
    }

    /// <summary>
    /// One ticket per station for the items made there, saved with the sale or order (printed afterwards; see
    /// <see cref="KitchenService"/>). Items with no station, or whose station is switched off, get none.
    /// </summary>
    public static List<KitchenTicket> AddTickets(
        PosDbContext db, IEnumerable<(Product Product, KitchenTicketLine Line)> items, Func<KitchenTicket> ticket)
    {
        var tickets = new List<KitchenTicket>();
        foreach (var station in items.Where(i => i.Product.Station is { IsActive: true }).GroupBy(i => i.Product.StationId!.Value))
        {
            var t = ticket();
            t.StationId = station.Key;
            t.Lines = station.Select(i => i.Line).ToList();
            db.KitchenTickets.Add(t);
            tickets.Add(t);
        }
        return tickets;
    }

    public static (Product, KitchenTicketLine) TicketLine(PricedLine l) =>
        (l.Product, new KitchenTicketLine { ProductName = l.Name, Options = l.OptionsText, Note = l.Note, Course = l.Course, Quantity = l.Quantity });
}
