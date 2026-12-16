using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>
/// Changes every price the store set, all at once and together with the setting that asks for it: to another currency, or,
/// for prices typed in pounds, to a new rate. What was sold already keeps its amounts.
/// </summary>
internal static class StorePrices
{
    /// <summary>
    /// A dollar price as a round number of pounds: to the nearest <paramref name="step"/>, and never down to nothing.
    /// </summary>
    public static Func<decimal, decimal> ToLbp(MoneyUnit unit, int step) => price =>
        price <= 0 ? 0 : unit.FromLbp(Math.Max(Math.Max(1, step), Lbp.RoundNearest(unit.ToLbp(price), step)));

    /// <summary>The menu: items, options, combo extras, deals at a fixed price, and the delivery companies' usual fees.</summary>
    public static async Task ChangeMenuAsync(PosDbContext db, Func<decimal, decimal> change, CancellationToken ct)
    {
        await db.Products.LoadAsync(ct);
        await db.Modifiers.LoadAsync(ct);
        await db.ComboChoices.LoadAsync(ct);
        await db.TimeRules.Where(r => r.Kind == TimeRuleKind.FixedPrice).LoadAsync(ct);
        await db.DeliveryPartners.Where(p => p.DefaultFee != null).LoadAsync(ct);
        ChangeMenu(db, change);
    }

    /// <summary>The same, for what <paramref name="db"/> holds already (a menu about to be added).</summary>
    public static void ChangeMenu(PosDbContext db, Func<decimal, decimal> change)
    {
        decimal? Changed(decimal? price) => price is { } p ? change(p) : null;
        foreach (var entry in db.ChangeTracker.Entries().ToList())
        {
            switch (entry.Entity)
            {
                case Product p: (p.Price, p.TakeawayPrice, p.DeliveryPrice) = (change(p.Price), Changed(p.TakeawayPrice), Changed(p.DeliveryPrice)); break;
                case Modifier m: m.Price = change(m.Price); break;
                case ComboChoice c: c.ExtraPrice = change(c.ExtraPrice); break;
                case TimeRule { Kind: TimeRuleKind.FixedPrice } r: r.Value = change(r.Value); break;
                case DeliveryPartner d: d.DefaultFee = Changed(d.DefaultFee); break;
            }
        }
    }

    /// <summary>The orders still open: their items stay at the pounds they were ordered at.</summary>
    public static async Task ChangeOpenOrdersAsync(PosDbContext db, Func<decimal, decimal> change, CancellationToken ct)
    {
        var orders = await db.Orders
            .Include(o => o.Lines).ThenInclude(l => l.Modifiers)
            .Include(o => o.Lines).ThenInclude(l => l.Parts)
            .AsSplitQuery()
            .Where(o => o.Status == OrderStatus.Open).ToListAsync(ct);
        foreach (var order in orders)
        {
            // Also makes it another version, so a till that has it open reads it again before changing or paying it.
            order.ChangedAt = DateTime.Now;
            if (order.CartDiscountType == DiscountType.Amount) order.CartDiscountValue = change(order.CartDiscountValue);
            foreach (var line in order.Lines)
            {
                (line.MenuPrice, line.UnitPrice) = (change(line.MenuPrice), change(line.UnitPrice));
                if (line.RegularPrice is { } regular) line.RegularPrice = change(regular);
                if (line.BelowCostApprovedAt is { } approved) line.BelowCostApprovedAt = change(approved);
                if (line.DiscountType == DiscountType.Amount) line.DiscountValue = change(line.DiscountValue);
                foreach (var option in line.Modifiers) option.Price = change(option.Price);
                foreach (var part in line.Parts) part.ExtraPrice = change(part.ExtraPrice);
            }
        }
    }

    /// <summary>Saves it; a sale at another till that touched the same items or orders meanwhile means trying again.</summary>
    public static async Task SaveAsync(PosDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new TillConflictException(Loc.T("Err.ConcurrentSale"));
        }
    }
}
