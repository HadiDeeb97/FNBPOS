using UniPos.Core;
using UniPos.Core.Localization;
using UniPos.Core.Text;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>What was paid at one table, or on the orders of one server.</summary>
/// <param name="Bills">Receipts: a bill split between two people counts as two.</param>
/// <param name="Guests">People served, where somebody entered how many they were.</param>
/// <param name="GuestTotal">What those guests paid: orders without a number of guests are left out, or they would look generous.</param>
/// <param name="CardTips">Tips on card payments (not part of <paramref name="Total"/>).</param>
public sealed record ServiceSales(string Name, int Bills, int Guests, decimal Total, decimal GuestTotal, decimal CardTips)
{
    public decimal AverageBill => Bills == 0 ? 0 : Money.Round(Total / Bills);
    public decimal? PerGuest => Guests == 0 ? null : Money.Round(GuestTotal / Guests);
}

/// <summary>An item taken off an open order after it was sent to the kitchen.</summary>
/// <param name="Order">What the staff called the order (a table, or a name).</param>
/// <param name="OrderCancelled">It went with the whole order, which was cancelled.</param>
public sealed record RemovedItem(
    DateTime At, string Order, string Item, string Options, int Quantity, decimal Amount, string Reason, string By, string ApprovedBy, bool OrderCancelled);

public sealed record VoidedSale(DateTime At, string Receipt, decimal Total, string Reason, string By);

/// <summary>How often an item was picked for a part of a combo, and what it added to the combo's price.</summary>
public sealed record ComboPicked(string Combo, string Part, string Item, int Quantity, decimal Extra);

/// <summary>
/// What happened to an ingredient's stock in the period, in its own unit. Costs are at what it cost when it was used.
/// </summary>
/// <param name="Used">Taken by the recipes of what was sold.</param>
/// <param name="Difference">Found by counting or corrected by hand: below zero is missing.</param>
public sealed record IngredientUse(
    string Name, IngredientUnit Unit, decimal Used, decimal Wasted, decimal Difference, decimal Bought,
    decimal UsedCost, decimal WastedCost, decimal DifferenceCost)
{
    public string UsedText => QuantityText.Format(Used, Unit);
    public string WastedText => Wasted == 0 ? "" : QuantityText.Format(Wasted, Unit);
    public string DifferenceText => Difference == 0 ? "" : QuantityText.FormatChange(Difference, Unit);
    public string BoughtText => Bought == 0 ? "" : QuantityText.Format(Bought, Unit);

    /// <summary>What it cost in all: used, thrown away and missing.</summary>
    public decimal Cost => UsedCost + WastedCost - DifferenceCost;
}

/// <summary>What the food sold should have cost, and what it really did once waste and missing stock are added.</summary>
public sealed record FoodCost
{
    /// <summary>The items' sales without tax, after returns.</summary>
    public decimal Sales { get; init; }

    /// <summary>The cost of those items: their recipes, or the cost typed in the item.</summary>
    public decimal Items { get; init; }

    /// <summary>The waste log's cost (ingredients and whole items).</summary>
    public decimal Waste { get; init; }

    /// <summary>Ingredients found missing when counting; below zero when there was more than the system said.</summary>
    public decimal Missing { get; init; }

    public decimal Total => Items + Waste + Missing;
    public decimal? ItemsPercent => Percent(Items);
    public decimal? TotalPercent => Percent(Total);

    public IReadOnlyList<NamedAmount> WasteByReason { get; init; } = [];
    public IReadOnlyList<NamedAmount> MostWasted { get; init; } = [];
    public IReadOnlyList<IngredientUse> Ingredients { get; init; } = [];

    /// <summary>Nothing was recorded in the period: the section has nothing to say.</summary>
    public bool IsEmpty => Waste == 0 && Ingredients.Count == 0 && WasteByReason.Count == 0;

    private decimal? Percent(decimal cost) => Sales <= 0 ? null : Math.Round(cost / Sales * 100m, 1);
}

// The parts of the sales report that are about serving food and drinks: order types, tables, servers, what was taken off
// orders, happy hours, combos and the food cost.
public partial class ReportService
{
    /// <summary>Rows at most in the lists of single events (the totals beside them count everything).</summary>
    private const int EventRows = 500;

    private sealed record Dining(
        IReadOnlyList<NamedAmount> ByOrderType, IReadOnlyList<ServiceSales> ByTable, IReadOnlyList<ServiceSales> ByServer,
        IReadOnlyList<RemovedItem> Removed, IReadOnlyList<NamedAmount> RemovedByUser, int CancelledOrders, IReadOnlyList<VoidedSale> VoidedSales,
        IReadOnlyList<NamedAmount> Reductions, IReadOnlyList<ComboPicked> Combos);

    private static async Task<Dining> DiningAsync(PosDbContext db, DateTime from, DateTime to, CancellationToken ct)
    {
        var periodSales = db.Sales.AsNoTracking().Where(s => s.CreatedAt >= from && s.CreatedAt < to);
        var completed = periodSales.Where(s => s.Status == SaleStatus.Completed);
        var lines = db.SaleLines.AsNoTracking()
            .Where(l => l.Sale!.CreatedAt >= from && l.Sale.CreatedAt < to && l.Sale.Status == SaleStatus.Completed);
        var names = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        string User(int? id) => id is { } known ? names.GetValueOrDefault(known) ?? "?" : "";

        // ---- Eat in, takeaway, delivery ----
        var types = await completed.GroupBy(s => s.OrderType)
            .Select(g => new { g.Key, Count = g.Count(), Total = g.Sum(s => s.Total) }).ToListAsync(ct);
        var typeItems = await lines.GroupBy(l => l.Sale!.OrderType)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);

        // ---- Tables and servers ----
        // The guests are on the first bill of a party; the bills split from it are theirs too.
        var counted = completed.Where(s => s.Guests > 0 || db.Orders.Any(o =>
            o.SaleId == s.Id && o.SplitFromOrderId != null && db.Orders.Any(first => first.Id == o.SplitFromOrderId && first.Guests > 0)));

        var tables = await completed.Where(s => s.TableName != null).GroupBy(s => s.TableName!)
            .Select(g => new { g.Key, Bills = g.Count(), Guests = g.Sum(s => s.Guests ?? 0), Total = g.Sum(s => s.Total) }).ToListAsync(ct);
        var tableGuests = ByName(await counted.Where(s => s.TableName != null).GroupBy(s => s.TableName!)
            .Select(g => new { g.Key, Total = g.Sum(s => s.Total) }).ToListAsync(ct), x => x.Key, x => x.Total);
        var tableTips = ByName(await db.Payments.AsNoTracking()
            .Where(p => p.Tip > 0 && p.Sale!.CreatedAt >= from && p.Sale.CreatedAt < to && p.Sale.Status == SaleStatus.Completed && p.Sale.TableName != null)
            .GroupBy(p => p.Sale!.TableName!)
            .Select(g => new { g.Key, Tips = g.Sum(p => p.Tip) }).ToListAsync(ct), x => x.Key, x => x.Tips);

        // As for the tips at shift close: the server, or the cashier on sales made before servers were kept.
        var servers = await completed.GroupBy(s => s.ServerId ?? s.UserId)
            .Select(g => new { g.Key, Bills = g.Count(), Guests = g.Sum(s => s.Guests ?? 0), Total = g.Sum(s => s.Total) }).ToListAsync(ct);
        var serverGuests = await counted.GroupBy(s => s.ServerId ?? s.UserId)
            .Select(g => new { g.Key, Total = g.Sum(s => s.Total) }).ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var serverTips = await db.Payments.AsNoTracking()
            .Where(p => p.Tip > 0 && p.Sale!.CreatedAt >= from && p.Sale.CreatedAt < to && p.Sale.Status == SaleStatus.Completed)
            .GroupBy(p => p.Sale!.ServerId ?? p.Sale!.UserId)
            .Select(g => new { g.Key, Tips = g.Sum(p => p.Tip) }).ToDictionaryAsync(x => x.Key, x => x.Tips, ct);

        // ---- Taken off orders, cancelled, voided ----
        var voids = db.OrderVoids.AsNoTracking().Where(v => v.At >= from && v.At < to);
        var removed = await voids.OrderByDescending(v => v.At).ThenByDescending(v => v.Id).Take(EventRows)
            .Select(v => new
            {
                v.At, v.Order!.Label, v.ProductName, v.Options, v.Quantity, v.UnitPrice, v.Reason, v.UserId, v.ApprovedByUserId,
                // Cancelling an order records all its items at that moment.
                Cancelled = v.Order.Status == OrderStatus.Cancelled && v.Order.ClosedAt == v.At,
            })
            .ToListAsync(ct);
        var removedBy = await voids.GroupBy(v => v.UserId)
            .Select(g => new { g.Key, Quantity = g.Sum(v => v.Quantity), Amount = g.Sum(v => v.UnitPrice * v.Quantity), Count = g.Count() }).ToListAsync(ct);
        var cancelledOrders = await db.Orders.CountAsync(o => o.Status == OrderStatus.Cancelled && o.ClosedAt >= from && o.ClosedAt < to, ct);
        var voidedSales = await periodSales.Where(s => s.Status == SaleStatus.Voided)
            .OrderByDescending(s => s.VoidedAt).Take(EventRows)
            .Select(s => new { At = s.VoidedAt ?? s.CreatedAt, s.ReceiptNumber, s.Total, s.VoidReason, s.VoidedByUserId }).ToListAsync(ct);

        // ---- Sold for less than the menu says ----
        var rules = await lines.Where(l => l.RegularPrice != null && l.PriceRuleName != null).GroupBy(l => l.PriceRuleName!)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity), Amount = g.Sum(l => (l.RegularPrice!.Value - l.UnitPrice) * l.Quantity) })
            .ToListAsync(ct);
        var typed = await lines.Where(l => l.ListPrice != null && l.ListPrice > l.UnitPrice).GroupBy(_ => 1)
            .Select(g => new { Quantity = g.Sum(l => l.Quantity), Amount = g.Sum(l => (l.ListPrice!.Value - l.UnitPrice) * l.Quantity) })
            .FirstOrDefaultAsync(ct);
        var discounted = await lines.Where(l => l.DiscountAmount > 0).GroupBy(_ => 1)
            .Select(g => new { Quantity = g.Sum(l => l.Quantity), Amount = g.Sum(l => l.DiscountAmount) })
            .FirstOrDefaultAsync(ct);
        var reductions = rules.OrderByDescending(r => r.Amount).Select(r => new NamedAmount(r.Key, r.Quantity, r.Amount)).ToList();
        if (discounted is not null) reductions.Add(new NamedAmount(Loc.T("Common.Discounts"), discounted.Quantity, discounted.Amount));
        if (typed is not null) reductions.Add(new NamedAmount(Loc.T("Reports.TypedPrices"), typed.Quantity, typed.Amount));

        // ---- Combos ----
        // From the lines to their parts: summing the line's quantity from the parts' side would read the period again for every row.
        var combos = await lines
            .SelectMany(l => l.Parts, (l, p) => new { Combo = l.ProductName, p.PartName, p.ProductName, p.Number, l.Quantity, p.ExtraPrice })
            .GroupBy(p => new { p.Combo, p.PartName, p.ProductName })
            .Select(g => new
            {
                g.Key.Combo, g.Key.PartName, g.Key.ProductName, Number = g.Min(p => p.Number),
                Quantity = g.Sum(p => p.Quantity), Extra = g.Sum(p => p.ExtraPrice * p.Quantity),
            })
            .ToListAsync(ct);

        return new Dining(
            WithShares(types.OrderByDescending(x => x.Total)
                .Select(x => new NamedAmount(Loc.EnumText(x.Key), typeItems.GetValueOrDefault(x.Key), x.Total, x.Count))),
            tables.OrderByDescending(x => x.Total).ThenBy(x => x.Key)
                .Select(x => new ServiceSales(x.Key, x.Bills, x.Guests, x.Total, tableGuests.GetValueOrDefault(x.Key), tableTips.GetValueOrDefault(x.Key))).ToList(),
            servers.OrderByDescending(x => x.Total)
                .Select(x => new ServiceSales(User(x.Key), x.Bills, x.Guests, x.Total, serverGuests.GetValueOrDefault(x.Key), serverTips.GetValueOrDefault(x.Key))).ToList(),
            removed.Select(v => new RemovedItem(v.At, v.Label, v.ProductName, v.Options, v.Quantity, v.UnitPrice * v.Quantity, v.Reason,
                User(v.UserId), User(v.ApprovedByUserId), v.Cancelled)).ToList(),
            WithShares(removedBy.OrderByDescending(x => x.Amount).Select(x => new NamedAmount(User(x.Key), x.Quantity, x.Amount, x.Count))),
            cancelledOrders,
            voidedSales.Select(s => new VoidedSale(s.At, s.ReceiptNumber, s.Total, s.VoidReason ?? "", User(s.VoidedByUserId))).ToList(),
            reductions,
            combos.OrderBy(c => c.Combo).ThenBy(c => c.Number).ThenByDescending(c => c.Quantity)
                .Select(c => new ComboPicked(c.Combo, c.PartName, c.ProductName, c.Quantity, c.Extra)).ToList());
    }

    /// <summary>SQL Server groups names whatever their case, so the two sides of a lookup may be spelled differently.</summary>
    private static Dictionary<string, decimal> ByName<T>(List<T> rows, Func<T, string> name, Func<T, decimal> value) =>
        rows.ToDictionary(name, value, StringComparer.OrdinalIgnoreCase);

    /// <summary>The waste log and what moved in the ingredients' stock, beside what the items sold cost.</summary>
    private static async Task<FoodCost> FoodCostAsync(PosDbContext db, DateTime from, DateTime to, decimal sales, decimal items, CancellationToken ct)
    {
        var waste = db.WasteEntries.AsNoTracking().Where(w => w.At >= from && w.At < to && w.UndoneAt == null);
        var byReason = await waste.GroupBy(w => w.Reason)
            .Select(g => new { g.Key, Count = g.Count(), Cost = g.Sum(w => w.Cost) }).ToListAsync(ct);
        var byName = await waste.GroupBy(w => w.Name)
            .Select(g => new { g.Key, Count = g.Count(), Cost = g.Sum(w => w.Cost) })
            .OrderByDescending(x => x.Cost).Take(50).ToListAsync(ct);

        var moved = await db.IngredientMovements.AsNoTracking()
            .Where(m => m.CreatedAt >= from && m.CreatedAt < to && m.Type != StockMovementType.InitialStock)
            .GroupBy(m => new { m.IngredientId, m.Type })
            .Select(g => new { g.Key.IngredientId, g.Key.Type, Quantity = g.Sum(m => m.QuantityChange), Cost = g.Sum(m => m.QuantityChange * m.UnitCost) })
            .ToListAsync(ct);
        var ids = moved.Select(m => m.IngredientId).Distinct().ToList();
        var ingredients = await db.Ingredients.AsNoTracking().Where(i => ids.Contains(i.Id))
            .Select(i => new { i.Id, i.Name, i.Unit }).ToListAsync(ct);

        var use = new List<IngredientUse>();
        foreach (var i in ingredients)
        {
            (decimal Quantity, decimal Cost) Sum(params StockMovementType[] types)
            {
                var rows = moved.Where(m => m.IngredientId == i.Id && types.Contains(m.Type)).ToList();
                return (rows.Sum(m => m.Quantity), Money.Round(rows.Sum(m => m.Cost)));
            }
            // A voided or deleted sale put back what it took.
            var used = Sum(StockMovementType.Sale, StockMovementType.Void, StockMovementType.SaleDeleted);
            var wasted = Sum(StockMovementType.Waste);
            var difference = Sum(StockMovementType.StockCount, StockMovementType.Adjustment, StockMovementType.Damaged);
            var bought = Sum(StockMovementType.PurchaseReceipt);
            if (used.Quantity == 0 && wasted.Quantity == 0 && difference.Quantity == 0 && bought.Quantity == 0) continue;
            use.Add(new IngredientUse(i.Name, i.Unit, -used.Quantity, -wasted.Quantity, difference.Quantity, bought.Quantity, -used.Cost, -wasted.Cost, difference.Cost));
        }

        return new FoodCost
        {
            Sales = sales,
            Items = items,
            Waste = byReason.Sum(x => x.Cost),
            Missing = -use.Sum(u => u.DifferenceCost),
            WasteByReason = WithShares(byReason.OrderByDescending(x => x.Cost).Select(x => new NamedAmount(Loc.EnumText(x.Key), 0, x.Cost, x.Count))),
            MostWasted = byName.Select(x => new NamedAmount(x.Key, 0, x.Cost, x.Count)).ToList(),
            Ingredients = use.OrderByDescending(u => u.Cost).ThenBy(u => u.Name).ToList(),
        };
    }
}
