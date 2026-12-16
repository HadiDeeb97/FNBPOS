using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>Something in it is only for adults and nobody confirmed the customer's age yet: the till asks, then tries again.</summary>
public sealed class AgeCheckNeededException(string message) : BusinessRuleException(message);

/// <summary>An option as sold: copied, so a receipt stays right after the menu changes.</summary>
/// <param name="Part">The part of the combo it was picked for; null for an option of the item itself.</param>
internal sealed record PickedOption(int? ModifierId, string GroupName, string Name, decimal Price, decimal Cost, int? Part = null)
{
    public static PickedOption From(Modifier o, int? part = null) => new(o.Id, o.ModifierGroup!.Name, o.Name, o.Price, o.Cost, part);
}

/// <summary>An item picked in a combo, as sold.</summary>
internal sealed record PricedPart(int Number, string PartName, Product Product, string Name, string OptionsText, decimal Extra, decimal Cost)
{
    public T CopyTo<T>(T part) where T : LinePart
    {
        (part.Number, part.PartName, part.Product, part.ProductId, part.ProductName) = (Number, PartName, Product, Product.Id, Name);
        (part.Options, part.ExtraPrice, part.UnitCost) = (OptionsText, Extra, Cost);
        return part;
    }
}

/// <summary>An item being sold or added to an open order: with its price, cost and options as charged.</summary>
internal sealed record PricedLine(
    Product Product, string Name, string OptionsText, IReadOnlyList<PickedOption> Options, string? Note, int Quantity,
    decimal MenuPrice, decimal Charged, decimal Cost, DiscountType DiscountType, decimal DiscountValue)
{
    /// <summary>What one brought in when a manager approved it below cost (items of an open order).</summary>
    public decimal? BelowCostApprovedAt { get; init; }

    public Course Course { get; init; }
    public bool Hold { get; init; }

    /// <summary>The normal price and the happy hour that made it cheaper; null when none did.</summary>
    public decimal? RegularPrice { get; init; }
    public string? RuleName { get; init; }

    /// <summary>What was picked in a combo; empty for any other item.</summary>
    public IReadOnlyList<PricedPart> Parts { get; init; } = [];

    /// <summary>At a price a manager set up (a happy hour or a combo), not one the cashier gave.</summary>
    public bool IsDeal => RegularPrice is not null || Parts.Count > 0;

    /// <summary>What it takes out of stock and who makes it: the item itself, or what was picked in the combo.</summary>
    public IEnumerable<Product> Contents => Parts.Count > 0 ? Parts.Select(p => p.Product) : [Product];

    public CartLineInput ToInput() => new(Charged, Quantity, DiscountType, DiscountValue);

    public static PricedLine FromOrder(OrderLine l) => new(
        l.Product!, l.ProductName, l.Options,
        l.Modifiers.OrderBy(m => m.Id).Select(m => new PickedOption(m.ModifierId, m.GroupName, m.Name, m.Price, m.Cost, m.PartNumber)).ToList(),
        l.Note, l.Quantity, l.MenuPrice, l.UnitPrice, l.UnitCost, l.DiscountType, l.DiscountValue)
    {
        BelowCostApprovedAt = l.BelowCostApprovedAt, Course = l.Course, Hold = l.IsHeld, RegularPrice = l.RegularPrice, RuleName = l.PriceRuleName,
        Parts = l.Parts.OrderBy(p => p.Number)
            .Select(p => new PricedPart(p.Number, p.PartName, p.Product!, p.ProductName, p.Options, p.ExtraPrice, p.UnitCost)).ToList(),
    };
}

/// <summary>What selling and open orders share, so both price, approve, number and send items in exactly the same way.</summary>
internal static class Checkout
{
    /// <summary>How long a price shown at the till still holds: time enough to take the payment for it.</summary>
    internal static readonly TimeSpan PriceHolds = TimeSpan.FromMinutes(30);

    /// <summary>When to price at: the moment the till worked its prices out, unless that is too long ago.</summary>
    internal static DateTime PricingTime(DateTime? shownAt, DateTime now) => shownAt is { } at && at <= now && now - at <= PriceHolds ? at : now;

    /// <summary>
    /// The items asked for, with their options or what was picked in a combo, at the menu's prices for
    /// <paramref name="orderType"/> at <paramref name="at"/>. Refused when one is gone from the menu, sold out, not served
    /// then, or asked for with options it doesn't offer.
    /// </summary>
    public static async Task<List<PricedLine>> PriceAsync(PosDbContext db, IReadOnlyList<CheckoutLine> lines, FeatureSet features,
        StoreSettings settings, OrderType orderType, DateTime at, CancellationToken ct)
    {
        if (lines.Any(l => l.Quantity <= 0)) throw new BusinessRuleException(Loc.T("Err.QtyAtLeastOne"));
        if (lines.Any(l => l.Note?.Trim().Length > 200)) throw new BusinessRuleException(Loc.T("Err.LineNoteLength"));

        // Tracked: their stock changes when they are sold.
        var productIds = lines.Select(l => l.ProductId).Distinct().ToList();
        var products = await ProductService.WithOptions(db.Products)
            .Where(p => productIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        var combos = products.Values.Where(p => p.IsCombo).Select(p => p.Id).ToList();
        if (combos.Count > 0) await ProductService.PartsOf(db, combos).LoadAsync(ct); // attached to the combos above
        var pricing = new MenuPricing(features, features.HappyHour ? await TimeRuleService.ReadActiveAsync(db, ct) : [], orderType, at, settings.PriceUnit);

        var priced = new List<PricedLine>();
        foreach (var line in lines)
        {
            if (!products.TryGetValue(line.ProductId, out var p) || !p.IsActive)
                throw new BusinessRuleException(Loc.T("Err.ItemUnavailable"));
            if (p.SoldOut) throw new BusinessRuleException(Loc.T("Err.ItemSoldOut", p.Name));
            if (p.IsCombo && !features.Combos) throw new BusinessRuleException(Loc.T("Err.CombosOff"));
            CheckServed(pricing, p);
            if (p.IsCombo)
            {
                priced.Add(PriceCombo(pricing, p, line, settings.PriceUnit));
                continue;
            }
            if (ModifierRules.Problem(p, line.PickedOptions) is { } problem) throw new BusinessRuleException(problem);
            // The price charged: the menu price, or one typed at the till (to the cent or the pound, and more than nothing).
            var typed = line.UnitPrice is { } price ? CheckPrice(price, settings.PriceUnit) : (decimal?)null;

            var options = ModifierRules.Ordered(p, line.PickedOptions);
            var menu = pricing.Price(p, options);
            priced.Add(new PricedLine(
                p, p.Name, ModifierRules.Describe(options),
                options.Select(o => PickedOption.From(o)).ToList(),
                QueryHelpers.Clean(line.Note), line.Quantity, menu.Price, typed ?? menu.Price, ModifierRules.Cost(p, options),
                line.DiscountType, line.DiscountValue)
            {
                Course = line.Course, Hold = line.Hold, RegularPrice = menu.RegularPrice, RuleName = menu.RuleName,
            });
        }
        return priced;
    }

    private static PricedLine PriceCombo(MenuPricing pricing, Product combo, CheckoutLine line, MoneyUnit unit)
    {
        if (ComboRules.Problem(combo, line.PickedParts) is { } problem) throw new BusinessRuleException(problem);
        var parts = ComboRules.Resolve(combo, line.PickedParts);
        foreach (var part in parts) CheckServed(pricing, part.Product);

        var typed = line.UnitPrice is { } price ? CheckPrice(price, unit) : (decimal?)null;
        var menu = pricing.Price(combo, parts);
        var text = ComboRules.Describe(parts);
        return new PricedLine(
            combo, combo.Name, text.Length > 500 ? text[..499] + "…" : text,
            parts.SelectMany(p => p.Options.Select(o => PickedOption.From(o, p.Number))).ToList(),
            QueryHelpers.Clean(line.Note), line.Quantity, menu.Price, typed ?? menu.Price, Money.Round(parts.Sum(p => p.Cost)),
            line.DiscountType, line.DiscountValue)
        {
            Course = line.Course, Hold = line.Hold, RegularPrice = menu.RegularPrice, RuleName = menu.RuleName,
            Parts = parts.Select(p => new PricedPart(p.Number, p.Part.Name, p.Product, p.Product.Name, ModifierRules.Describe(p.Options), p.Choice.ExtraPrice, p.Cost)).ToList(),
        };
    }

    private static void CheckServed(MenuPricing pricing, Product product)
    {
        if (pricing.NotServed(product) is { } hours) throw new BusinessRuleException(Loc.T("Err.NotServedNow", product.Name, hours));
    }

    /// <summary>Refuses items for adults until somebody at the till confirmed the customer's age; true when there are any.</summary>
    public static bool CheckAge(FeatureSet features, StoreSettings settings, IEnumerable<PricedLine> lines, bool confirmed)
    {
        if (!features.AgeCheck || lines.FirstOrDefault(l => AgeRules.IsRestricted(l.Product) || l.Parts.Any(p => AgeRules.IsRestricted(p.Product))) is not { } restricted)
            return false;
        return confirmed ? true : throw new AgeCheckNeededException(Loc.T("Err.AgeCheckNeeded", restricted.Name, settings.MinimumAge));
    }

    public static decimal CheckPrice(decimal typed, MoneyUnit unit) =>
        unit.Round(typed) is var price && price > 0 ? price : throw new BusinessRuleException(Loc.T("Err.PriceMustBePositive"));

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
        var reduction = PriceRules.ReductionPercent(lines.Select(l => (l.MenuPrice, l.Quantity)).ToList(), totals, settings.PriceUnit);
        var belowCost = lines
            .Where((l, i) => PriceRules.IsBelowCost(totals.Lines[i], l.Quantity, l.Cost)
                             && !PriceRules.IsSetPrice(l.IsDeal, l.MenuPrice, l.Charged, totals.Lines[i])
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

    /// <summary>What the stations make for an item: itself, or each item of a combo at its own station (with the combo's note).</summary>
    public static IEnumerable<(Product, KitchenTicketLine)> TicketLines(PricedLine l) => l.Parts.Count == 0
        ? [(l.Product, new KitchenTicketLine { ProductName = l.Name, Options = l.OptionsText, Note = l.Note, Course = l.Course, Quantity = l.Quantity })]
        : l.Parts.Select(p => (p.Product,
            new KitchenTicketLine { ProductName = p.Name, Options = p.OptionsText, Note = l.Note, Course = l.Course, Quantity = l.Quantity }));
}
