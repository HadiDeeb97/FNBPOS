using UniPos.Core;
using Microsoft.EntityFrameworkCore;
using UniPos.Core.Localization;

namespace UniPos.Data.Services;

/// <param name="Cost">Cost of the items (for profit columns); 0 where it doesn't apply.</param>
public sealed record NamedAmount(string Name, int Quantity, decimal Amount, int Count = 0, decimal Cost = 0)
{
    /// <summary>This row's part of the total amount of its table, in percent.</summary>
    public decimal SharePercent { get; init; }

    public decimal Profit => Amount - Cost;
    public decimal MarginPercent => Amount == 0 ? 0 : Math.Round(Profit / Amount * 100m, 1);

    /// <summary>The average of the <see cref="Count"/> sales.</summary>
    public decimal Average => Count == 0 ? 0 : Money.Round(Amount / Count);
}

public sealed record DailySales(DateTime Date, int Transactions, decimal Total);

public sealed record HourlySales(int Hour, int Transactions, decimal Total);

public sealed record SettlementRow(DateTime Date, string? Courier, SettlementMethod Method, int Orders, decimal Expected, decimal Received)
{
    public decimal Difference => Received - Expected;
}

/// <summary>Units in or out of the period's sales: sold (positive) or returned (negative).</summary>
internal sealed record ItemFlow(string Product, string? Category, int Quantity, decimal Net, decimal Cost);

public sealed record CashMovementRow(DateTime Date, string User, CashMovementType Type, CashCurrency Currency, decimal Amount, string Reason);

public sealed record ShiftCloseRow(
    DateTime ClosedAt, string Cashier, decimal Expected, decimal? Counted, decimal ExpectedLbp, decimal? CountedLbp)
{
    public decimal? Variance => Counted - Expected;
    public decimal? VarianceLbp => CountedLbp - ExpectedLbp;
}

internal sealed record StockLevel(int Id, string Product, string Sku, int Stock, int ReorderLevel, decimal Cost);

public sealed record StockAlertRow(string Product, string Sku, int Stock, int ReorderLevel, decimal CostValue, DateTime? LastSold)
{
    public int Id { get; init; }
}

/// <summary>Counted items to reorder, and stock that didn't sell in the period.</summary>
public sealed record StockAlerts(IReadOnlyList<StockAlertRow> LowStock, IReadOnlyList<StockAlertRow> SlowMovers);

public sealed record SalesReport
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public int Transactions { get; init; }
    public int ItemsSold { get; init; }
    public decimal GrossSales { get; init; }
    public decimal Discounts { get; init; }
    public decimal Tax { get; init; }

    /// <summary>Total collected from customers (tax included).</summary>
    public decimal TotalSales { get; init; }

    /// <summary>Sales excluding tax.</summary>
    public decimal NetSales { get; init; }

    public int ReturnsCount { get; init; }
    public decimal Refunds { get; init; }
    public decimal RefundTax { get; init; }

    /// <summary>Net sales excluding tax, after refunds.</summary>
    public decimal NetRevenue { get; init; }

    public decimal CostOfGoods { get; init; }
    public decimal GrossProfit => NetRevenue - CostOfGoods;
    public decimal MarginPercent => NetRevenue == 0 ? 0 : Math.Round(GrossProfit / NetRevenue * 100m, 1);
    public decimal AverageBasket => Transactions == 0 ? 0 : Money.Round(TotalSales / Transactions);
    public int VoidedCount { get; init; }

    public IReadOnlyList<NamedAmount> ByPaymentMethod { get; init; } = [];
    public IReadOnlyList<NamedAmount> ByCategory { get; init; } = [];
    public IReadOnlyList<NamedAmount> TopProducts { get; init; } = [];
    public IReadOnlyList<NamedAmount> ByCashier { get; init; } = [];
    /// <summary>Options picked ("Large", "Extra cheese"): how many items had each, and what it added to their price.</summary>
    public IReadOnlyList<NamedAmount> ByOption { get; init; } = [];

    /// <summary>In store vs WhatsApp, Instagram... (Count = sales).</summary>
    public IReadOnlyList<NamedAmount> ByChannel { get; init; } = [];

    /// <summary>Delivery charges collected on online orders (part of <see cref="TotalSales"/>).</summary>
    public decimal DeliveryFees { get; init; }

    /// <summary>Service charge on eat-in orders (part of <see cref="TotalSales"/>).</summary>
    public decimal ServiceCharges { get; init; }

    /// <summary>Tips on card payments: the staff's, not part of <see cref="TotalSales"/>.</summary>
    public decimal CardTips { get; init; }
    public IReadOnlyList<DailySales> ByDay { get; init; } = [];
    public IReadOnlyList<HourlySales> ByHour { get; init; } = [];

    /// <summary>Eat in, takeaway, delivery (Count = sales).</summary>
    public IReadOnlyList<NamedAmount> ByOrderType { get; init; } = [];
    public IReadOnlyList<ServiceSales> ByTable { get; init; } = [];
    public IReadOnlyList<ServiceSales> ByServer { get; init; } = [];

    /// <summary>Items taken off open orders after they were sent (newest first, the last 500), and who took off how much.</summary>
    public IReadOnlyList<RemovedItem> Removed { get; init; } = [];
    public IReadOnlyList<NamedAmount> RemovedByUser { get; init; } = [];
    public decimal RemovedTotal => RemovedByUser.Sum(r => r.Amount);
    public int RemovedItems => RemovedByUser.Sum(r => r.Quantity);
    public int CancelledOrders { get; init; }
    public IReadOnlyList<VoidedSale> VoidedSales { get; init; } = [];

    /// <summary>What was taken off the menu prices: each happy hour, discounts, and prices typed lower at the till.</summary>
    public IReadOnlyList<NamedAmount> Reductions { get; init; } = [];

    /// <summary>What was picked in each combo.</summary>
    public IReadOnlyList<ComboPicked> ComboPicks { get; init; } = [];
    public FoodCost FoodCost { get; init; } = new();
    public IReadOnlyList<NamedAmount> TopCustomers { get; init; } = [];

    // Returns
    public IReadOnlyList<NamedAmount> ReturnsByReason { get; init; } = [];
    public IReadOnlyList<NamedAmount> TopReturned { get; init; } = [];
    public IReadOnlyList<NamedAmount> RefundsByMethod { get; init; } = [];

    // Delivery companies
    public IReadOnlyList<SettlementRow> Settlements { get; init; } = [];

    // Cash
    public IReadOnlyList<CashMovementRow> CashMovements { get; init; } = [];
    public IReadOnlyList<ShiftCloseRow> ShiftCloses { get; init; } = [];

    // The same length of time just before, for comparison.
    public decimal PreviousTotalSales { get; init; }
    public int PreviousTransactions { get; init; }
    public decimal PreviousGrossProfit { get; init; }

    public decimal? SalesChangePercent => Change(TotalSales, PreviousTotalSales);
    public decimal? TransactionsChangePercent => Change(Transactions, PreviousTransactions);
    public decimal? ProfitChangePercent => Change(GrossProfit, PreviousGrossProfit);

    private static decimal? Change(decimal now, decimal before) =>
        before == 0 ? null : Math.Round((now - before) / Math.Abs(before) * 100m, 1);
}

public sealed record InventoryValuation(
    int Skus,
    int Units,
    decimal CostValue,
    decimal RetailValue,
    int LowStockCount,
    int OutOfStockCount,
    IReadOnlyList<NamedAmount> ByCategoryCost);

public partial class ReportService(IDbContextFactory<PosDbContext> factory)
{
    public async Task<SalesReport> GetSalesReportAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        var report = await BuildAsync(from, to, ct);
        // Same length of time just before, for the "vs previous period" figures.
        var previous = await ComparisonAsync(from - (to - from), from, ct);
        return report with
        {
            PreviousTotalSales = previous.TotalSales,
            PreviousTransactions = previous.Transactions,
            PreviousGrossProfit = previous.GrossProfit,
        };
    }

    /// <summary>
    /// Only the three figures the comparison shows, added up by SQL Server (worked out as in <see cref="BuildAsync"/>):
    /// building a whole report for them doubled the time of long periods.
    /// </summary>
    private async Task<(decimal TotalSales, int Transactions, decimal GrossProfit)> ComparisonAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var sales = await db.Sales.AsNoTracking()
            .Where(s => s.CreatedAt >= from && s.CreatedAt < to && s.Status == SaleStatus.Completed)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(s => s.Total), Tax = g.Sum(s => s.TaxTotal) })
            .FirstOrDefaultAsync(ct);
        var cost = await db.SaleLines.AsNoTracking()
            .Where(l => l.Sale!.CreatedAt >= from && l.Sale.CreatedAt < to && l.Sale.Status == SaleStatus.Completed)
            .SumAsync(l => (decimal?)(l.UnitCost * l.Quantity), ct) ?? 0m;
        var returns = await db.Returns.AsNoTracking()
            .Where(r => r.CreatedAt >= from && r.CreatedAt < to)
            .GroupBy(_ => 1)
            .Select(g => new { Refunds = g.Sum(r => r.TotalRefund), Tax = g.Sum(r => r.TaxRefund) })
            .FirstOrDefaultAsync(ct);
        var returnedCost = await db.ReturnLines.AsNoTracking()
            .Where(rl => rl.SaleReturn!.CreatedAt >= from && rl.SaleReturn.CreatedAt < to && rl.Restocked)
            .SumAsync(rl => (decimal?)(rl.Quantity * (rl.SaleLine != null ? rl.SaleLine.UnitCost : 0m)), ct) ?? 0m;

        var total = sales?.Total ?? 0m;
        var netRevenue = total - (sales?.Tax ?? 0m) - ((returns?.Refunds ?? 0m) - (returns?.Tax ?? 0m));
        return (total, sales?.Count ?? 0, netRevenue - (cost - returnedCost));
    }

    private async Task<SalesReport> BuildAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        // A long period of a busy shop has hundreds of thousands of sales and lines: SQL Server adds them up (overall,
        // and per cashier, channel, day, hour, customer, product, category and option) instead of each being downloaded.
        var periodSales = db.Sales.AsNoTracking().Where(s => s.CreatedAt >= from && s.CreatedAt < to);
        var completed = periodSales.Where(s => s.Status == SaleStatus.Completed);
        var totals = await completed
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Count = g.Count(), Total = g.Sum(s => s.Total), Tax = g.Sum(s => s.TaxTotal), Gross = g.Sum(s => s.Subtotal),
                Discounts = g.Sum(s => s.DiscountTotal), Fees = g.Sum(s => s.DeliveryFee), Service = g.Sum(s => s.ServiceCharge),
            })
            .FirstOrDefaultAsync(ct);
        var voided = await periodSales.CountAsync(s => s.Status != SaleStatus.Completed, ct);

        var periodLines = db.SaleLines.AsNoTracking()
            .Where(l => l.Sale!.CreatedAt >= from && l.Sale.CreatedAt < to && l.Sale.Status == SaleStatus.Completed);
        var lines = await periodLines
            .GroupBy(l => new { l.ProductName, l.CategoryName })
            .Select(g => new
            {
                g.Key.ProductName, g.Key.CategoryName, Quantity = g.Sum(l => l.Quantity),
                Net = g.Sum(l => l.LineTotal - l.TaxAmount), Cost = g.Sum(l => l.UnitCost * l.Quantity), FirstLine = g.Min(l => l.Id),
            })
            .ToListAsync(ct);
        lines = lines.OrderBy(l => l.FirstLine).ToList(); // ties in the lists stay in the order things were first sold

        // Per cashier, channel and customer: sales, amount and items. Ties stay in the order of each one's first sale.
        var byUser = (await completed.GroupBy(s => s.UserId)
                .Select(g => new { g.Key, Count = g.Count(), Total = g.Sum(s => s.Total), First = g.Min(s => s.Id) }).ToListAsync(ct))
            .OrderBy(x => x.First).ToList();
        var userItems = await periodLines.GroupBy(l => l.Sale!.UserId)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);
        var userIds = byUser.Select(x => x.Key).ToList();
        var userNames = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var byChannel = (await completed.GroupBy(s => s.Channel)
                .Select(g => new { g.Key, Count = g.Count(), Total = g.Sum(s => s.Total), First = g.Min(s => s.Id) }).ToListAsync(ct))
            .OrderBy(x => x.First).ToList();
        var channelItems = await periodLines.GroupBy(l => l.Sale!.Channel)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);

        var byDay = await completed.GroupBy(s => s.CreatedAt.Date)
            .Select(g => new DailySales(g.Key, g.Count(), g.Sum(s => s.Total))).ToListAsync(ct);
        var byHour = await completed.GroupBy(s => s.CreatedAt.Hour)
            .Select(g => new HourlySales(g.Key, g.Count(), g.Sum(s => s.Total))).ToListAsync(ct);

        // By customer, not by name: two customers called the same are two rows.
        var topCustomers = (await completed.Where(s => s.CustomerId != null).GroupBy(s => s.CustomerId!.Value)
                .Select(g => new { g.Key, Count = g.Count(), Total = g.Sum(s => s.Total), First = g.Min(s => s.Id) })
                .OrderByDescending(x => x.Total).ThenBy(x => x.First).Take(50).ToListAsync(ct));
        var customerIds = topCustomers.Select(x => x.Key).ToList();
        var customerNames = await db.Customers.AsNoTracking().Where(c => customerIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => (c.FirstName + " " + c.LastName).Trim(), ct);
        var customerItems = await periodLines.Where(l => customerIds.Contains(l.Sale!.CustomerId!.Value)).GroupBy(l => l.Sale!.CustomerId!.Value)
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Quantity, ct);

        // SQL Server sums decimals exactly, so payment totals are grouped on the server.
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.Sale!.CreatedAt >= from && p.Sale.CreatedAt < to && p.Sale.Status == SaleStatus.Completed)
            .GroupBy(p => p.Method)
            .Select(g => new { Method = g.Key, Amount = g.Sum(p => p.Amount), Tips = g.Sum(p => p.Tip), Count = g.Count() })
            .ToListAsync(ct);

        var returns = await db.Returns.AsNoTracking()
            .Where(r => r.CreatedAt >= from && r.CreatedAt < to)
            .Select(r => new { r.TotalRefund, r.TaxRefund, r.Reason })
            .ToListAsync(ct);
        var returnedCost = (await db.ReturnLines.AsNoTracking()
                .Where(rl => rl.SaleReturn!.CreatedAt >= from && rl.SaleReturn.CreatedAt < to && rl.Restocked)
                .Select(rl => new { rl.Quantity, UnitCost = rl.SaleLine != null ? rl.SaleLine.UnitCost : 0m })
                .ToListAsync(ct))
            .Sum(rl => rl.Quantity * rl.UnitCost);

        // Items sold minus items returned in the period, so category and product figures add up to the overall
        // figures (which take returns off too). Returned units only take their cost back when they went back on the shelf.
        var returnedItems = await db.ReturnLines.AsNoTracking()
            .Where(rl => rl.SaleReturn!.CreatedAt >= from && rl.SaleReturn.CreatedAt < to)
            .Select(rl => new
            {
                rl.Quantity, Net = rl.RefundAmount - rl.TaxAmount, Cost = rl.Restocked && rl.SaleLine != null ? rl.SaleLine.UnitCost * rl.Quantity : 0m,
                ProductName = rl.SaleLine != null ? rl.SaleLine.ProductName : "",
                CategoryName = rl.SaleLine != null ? rl.SaleLine.CategoryName : null,
            })
            .ToListAsync(ct);
        var items = lines
            .Select(l => new ItemFlow(l.ProductName, l.CategoryName, l.Quantity, l.Net, l.Cost))
            .Concat(returnedItems.Select(r => new ItemFlow(r.ProductName, r.CategoryName, -r.Quantity, -r.Net, -r.Cost)))
            .ToList();

        // Options picked on the period's sales (returns aside: an option comes back with its item, not on its own).
        // From the lines to their options: the other way round, SQL Server would read the period again for every option.
        var options = await periodLines
            .SelectMany(l => l.Modifiers, (l, m) => new { m.GroupName, m.Name, m.Price, l.Quantity })
            .GroupBy(m => new { m.GroupName, m.Name })
            .Select(g => new { g.Key.GroupName, g.Key.Name, Quantity = g.Sum(m => m.Quantity), Amount = g.Sum(m => m.Price * m.Quantity) })
            .ToListAsync(ct);

        var extra = await DetailsAsync(db, from, to, ct);
        var dining = await DiningAsync(db, from, to, ct);
        var foodCost = await FoodCostAsync(db, from, to, items.Sum(i => i.Net), items.Sum(i => i.Cost), ct);
        var totalSales = totals?.Total ?? 0m;
        var tax = totals?.Tax ?? 0m;
        var refunds = returns.Sum(r => r.TotalRefund);
        var refundTax = returns.Sum(r => r.TaxRefund);

        return new SalesReport
        {
            From = from,
            To = to,
            Transactions = totals?.Count ?? 0,
            VoidedCount = voided,
            ItemsSold = lines.Sum(l => l.Quantity),
            GrossSales = totals?.Gross ?? 0m,
            Discounts = totals?.Discounts ?? 0m,
            Tax = tax,
            TotalSales = totalSales,
            NetSales = totalSales - tax,
            ReturnsCount = returns.Count,
            Refunds = refunds,
            RefundTax = refundTax,
            NetRevenue = totalSales - tax - (refunds - refundTax),
            CostOfGoods = lines.Sum(l => l.Cost) - returnedCost,

            ByPaymentMethod = WithShares(payments
                .Select(p => new NamedAmount(Loc.EnumText(p.Method), 0, p.Amount, p.Count))
                .OrderByDescending(x => x.Amount)),

            ByCategory = WithShares(items
                .GroupBy(l => l.Category ?? Loc.T("Reports.Uncategorised"))
                .Select(g => new NamedAmount(g.Key, g.Sum(l => l.Quantity), g.Sum(l => l.Net), 0, g.Sum(l => l.Cost)))
                .OrderByDescending(x => x.Amount)),

            TopProducts = items
                .GroupBy(l => l.Product)
                .Select(g => new NamedAmount(g.Key, g.Sum(l => l.Quantity), g.Sum(l => l.Net), 0, g.Sum(l => l.Cost)))
                .Where(x => x.Quantity > 0)
                .OrderByDescending(x => x.Quantity).ThenByDescending(x => x.Amount)
                .Take(100).ToList(),

            ByOption = WithShares(options
                .Select(o => new NamedAmount($"{o.GroupName}: {o.Name}", o.Quantity, o.Amount))
                .OrderByDescending(x => x.Quantity).ThenByDescending(x => x.Amount)),

            // Two cashiers with the same name are one row, as before.
            ByCashier = WithShares(byUser
                .GroupBy(x => userNames.GetValueOrDefault(x.Key) ?? "?")
                .Select(g => new NamedAmount(g.Key, g.Sum(x => userItems.GetValueOrDefault(x.Key)), g.Sum(x => x.Total), g.Sum(x => x.Count)))
                .OrderByDescending(x => x.Amount)),

            DeliveryFees = totals?.Fees ?? 0m,
            ServiceCharges = totals?.Service ?? 0m,
            CardTips = payments.Sum(p => p.Tips),

            ByChannel = WithShares(byChannel
                .Select(x => new NamedAmount(Loc.EnumText(x.Key), channelItems.GetValueOrDefault(x.Key), x.Total, x.Count))
                .OrderByDescending(x => x.Amount)),

            ByDay = byDay.OrderBy(d => d.Date).ToList(),
            ByHour = byHour.OrderBy(h => h.Hour).ToList(),

            TopCustomers = topCustomers
                .Select(x => new NamedAmount(customerNames.GetValueOrDefault(x.Key) ?? "", customerItems.GetValueOrDefault(x.Key), x.Total, x.Count))
                .ToList(),

            ReturnsByReason = returns
                .GroupBy(r => string.IsNullOrWhiteSpace(r.Reason) ? Loc.T("Reports.NoReason") : r.Reason.Trim())
                .Select(g => new NamedAmount(g.Key, 0, g.Sum(r => r.TotalRefund), g.Count()))
                .OrderByDescending(x => x.Count).ToList(),

            TopReturned = extra.TopReturned,
            RefundsByMethod = extra.RefundsByMethod,
            Settlements = extra.Settlements,
            CashMovements = extra.CashMovements,
            ShiftCloses = extra.ShiftCloses,

            ByOrderType = dining.ByOrderType,
            ByTable = dining.ByTable,
            ByServer = dining.ByServer,
            Removed = dining.Removed,
            RemovedByUser = dining.RemovedByUser,
            CancelledOrders = dining.CancelledOrders,
            VoidedSales = dining.VoidedSales,
            Reductions = dining.Reductions,
            ComboPicks = dining.Combos,
            FoodCost = foodCost,
        };
    }

    private sealed record Details(
        IReadOnlyList<NamedAmount> TopReturned, IReadOnlyList<NamedAmount> RefundsByMethod, IReadOnlyList<SettlementRow> Settlements,
        IReadOnlyList<CashMovementRow> CashMovements, IReadOnlyList<ShiftCloseRow> ShiftCloses);

    /// <summary>Lists that come straight from the database: returns, refunds, settlements, cash in/out, drawer closes.</summary>
    private static async Task<Details> DetailsAsync(PosDbContext db, DateTime from, DateTime to, CancellationToken ct)
    {
        var returnedLines = await db.ReturnLines.AsNoTracking()
            .Where(rl => rl.SaleReturn!.CreatedAt >= from && rl.SaleReturn.CreatedAt < to)
            .GroupBy(rl => rl.SaleLine!.ProductName)
            .Select(g => new { Name = g.Key, Qty = g.Sum(x => x.Quantity), Amount = g.Sum(x => x.RefundAmount), Count = g.Count() })
            .OrderByDescending(x => x.Qty).Take(50)
            .ToListAsync(ct);

        var refundMethods = await db.ReturnRefunds.AsNoTracking()
            .Where(r => r.SaleReturn!.CreatedAt >= from && r.SaleReturn.CreatedAt < to)
            .GroupBy(r => r.Method)
            .Select(g => new { Method = g.Key, Amount = g.Sum(r => r.Amount), Count = g.Count() })
            .ToListAsync(ct);

        var settlements = await db.DeliverySettlements.AsNoTracking()
            .Where(d => d.CreatedAt >= from && d.CreatedAt < to)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new SettlementRow(d.CreatedAt, d.Courier, d.Method, d.Sales.Count, d.Expected, d.Received))
            .ToListAsync(ct);

        var movements = await db.CashMovements.AsNoTracking()
            .Where(m => m.CreatedAt >= from && m.CreatedAt < to)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => new CashMovementRow(
                m.CreatedAt, db.Users.Where(u => u.Id == m.UserId).Select(u => u.FullName).FirstOrDefault() ?? "",
                m.Type, m.Currency, m.Amount, m.Reason))
            .ToListAsync(ct);

        var closes = await db.Shifts.AsNoTracking()
            .Where(s => s.Status == ShiftStatus.Closed && s.ClosedAt >= from && s.ClosedAt < to)
            .OrderByDescending(s => s.ClosedAt)
            .Select(s => new ShiftCloseRow(s.ClosedAt!.Value, s.User != null ? s.User.FullName : "", s.ExpectedCash, s.CountedCash, s.ExpectedCashLbp, s.CountedCashLbp))
            .ToListAsync(ct);

        return new Details(
            returnedLines.Select(x => new NamedAmount(x.Name, x.Qty, x.Amount, x.Count)).ToList(),
            refundMethods.Select(x => new NamedAmount(Loc.EnumText(x.Method), 0, x.Amount, x.Count)).OrderByDescending(x => x.Amount).ToList(),
            settlements, movements, closes);
    }

    /// <summary>Counted items at or below their reorder level, and stock with no sales between the two dates.</summary>
    public async Task<StockAlerts> GetStockAlertsAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var items = await db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.TrackStock)
            .Select(p => new StockLevel(p.Id, p.Name, p.Sku, p.StockQuantity, p.ReorderLevel, p.Cost))
            .ToListAsync(ct);

        var lastSold = await db.SaleLines.AsNoTracking()
            .Where(l => l.Sale!.Status == SaleStatus.Completed)
            .GroupBy(l => l.ProductId)
            .Select(g => new { Id = g.Key, Last = g.Max(l => l.Sale!.CreatedAt) })
            .ToDictionaryAsync(x => x.Id, x => x.Last, ct);
        // A drink that only goes out in combos sells too.
        foreach (var inCombo in await db.SaleLines.AsNoTracking()
                     .Where(l => l.Sale!.Status == SaleStatus.Completed)
                     .SelectMany(l => l.Parts, (l, p) => new { p.ProductId, l.Sale!.CreatedAt })
                     .GroupBy(x => x.ProductId)
                     .Select(g => new { Id = g.Key, Last = g.Max(x => x.CreatedAt) })
                     .ToListAsync(ct))
            if (!lastSold.TryGetValue(inCombo.Id, out var known) || known < inCombo.Last) lastSold[inCombo.Id] = inCombo.Last;

        StockAlertRow Row(StockLevel v) => new(
            v.Product, v.Sku, v.Stock, v.ReorderLevel,
            v.Stock > 0 ? v.Stock * v.Cost : 0m, lastSold.TryGetValue(v.Id, out var last) ? last : null) { Id = v.Id };

        // Sold at any time inside the dates (not just "last sold" inside them: an item sold in the period and again
        // since would otherwise look unsold for a past period).
        var soldInPeriod = (await db.SaleLines.AsNoTracking()
            .Where(l => l.Sale!.Status == SaleStatus.Completed && l.Sale.CreatedAt >= from && l.Sale.CreatedAt < to)
            .Select(l => l.ProductId).Distinct().ToListAsync(ct)).ToHashSet();
        soldInPeriod.UnionWith(await db.SaleLineParts.AsNoTracking()
            .Where(p => p.SaleLine!.Sale!.Status == SaleStatus.Completed && p.SaleLine.Sale.CreatedAt >= from && p.SaleLine.Sale.CreatedAt < to)
            .Select(p => p.ProductId).Distinct().ToListAsync(ct));
        bool SoldInPeriod(StockLevel v) => soldInPeriod.Contains(v.Id);

        var low = items.Where(v => v.Stock <= v.ReorderLevel)
            .OrderBy(v => v.Stock).ThenBy(v => v.Product)
            .Take(500).Select(Row).ToList();
        var slow = items
            .Where(v => v.Stock > 0 && !SoldInPeriod(v))
            .OrderByDescending(v => v.Stock * v.Cost)
            .Take(500).Select(Row).ToList();
        return new StockAlerts(low, slow);
    }

    public async Task<InventoryValuation> GetInventoryValuationAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var items = await db.Products.AsNoTracking()
            .Include(p => p.Category)
            .Where(p => p.IsActive && p.TrackStock)
            .ToListAsync(ct);

        var inStock = items.Where(v => v.StockQuantity > 0).ToList();
        return new InventoryValuation(
            Skus: items.Count,
            Units: inStock.Sum(v => v.StockQuantity),
            CostValue: inStock.Sum(v => v.StockQuantity * v.Cost),
            RetailValue: inStock.Sum(v => v.StockQuantity * v.Price),
            LowStockCount: items.Count(v => v.IsLowStock && v.StockQuantity > 0),
            OutOfStockCount: items.Count(v => v.StockQuantity <= 0),
            ByCategoryCost: inStock
                .GroupBy(v => v.Category?.Name ?? Loc.T("Reports.Uncategorised"))
                .Select(g => new NamedAmount(g.Key, g.Sum(v => v.StockQuantity), g.Sum(v => v.StockQuantity * v.Cost)))
                .OrderByDescending(x => x.Amount).ToList());
    }

    /// <summary>How many of each item were sold since a date (returns taken off), on their own and in combos.</summary>
    internal static async Task<Dictionary<int, int>> SoldSinceAsync(PosDbContext db, DateTime since, CancellationToken ct)
    {
        var lines = db.SaleLines.AsNoTracking().Where(l => l.Sale!.Status == SaleStatus.Completed && l.Sale.CreatedAt >= since);
        var sold = await lines.GroupBy(l => l.ProductId)
            .Select(g => new { Id = g.Key, Quantity = g.Sum(l => l.Quantity - l.ReturnedQuantity) })
            .ToDictionaryAsync(x => x.Id, x => x.Quantity, ct);
        foreach (var part in await lines.SelectMany(l => l.Parts, (l, p) => new { p.ProductId, Quantity = l.Quantity - l.ReturnedQuantity })
                     .GroupBy(x => x.ProductId)
                     .Select(g => new { Id = g.Key, Quantity = g.Sum(x => x.Quantity) })
                     .ToListAsync(ct))
            sold[part.Id] = sold.GetValueOrDefault(part.Id) + part.Quantity;
        return sold;
    }

    /// <summary>Adds each row's share of the table's total amount.</summary>
    private static List<NamedAmount> WithShares(IEnumerable<NamedAmount> rows)
    {
        var list = rows.ToList();
        var total = list.Sum(r => r.Amount);
        return list.Select(r => r with { SharePercent = total == 0 ? 0 : Math.Round(r.Amount / total * 100m, 1) }).ToList();
    }
}
