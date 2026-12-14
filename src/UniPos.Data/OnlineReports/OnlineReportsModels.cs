namespace UniPos.Data.OnlineReports;

// What the POS uploads to the shop's reports website (cloud/reports-worker). Sent as camelCase JSON; the website only
// displays these, so every figure here is the POS's own (ReportService). No customer names or phone numbers.

/// <summary>The shop, for the website's header and number formatting, and the month's sales target if one is set.</summary>
public sealed record StoreDoc(string Name, string Currency, bool Lbp, decimal LbpRate, string Language, decimal? MonthlyTarget = null)
{
    /// <summary>Google Search Console's verification code, shown on the website's page (see OnlineReportsConfig).</summary>
    public string? GoogleVerification { get; init; }
}

/// <summary>
/// A row of a report table: a payment method, category, product, cashier, option… For products, also what it sold in the
/// period before (for the up/down arrows).
/// </summary>
public sealed record ReportRow(string Name, int Qty, decimal Amount, int Count, decimal Profit, decimal Share)
{
    public int? PreviousQty { get; init; }
    public decimal? PreviousAmount { get; init; }
}

public sealed record ReportTotals(
    decimal TotalSales, decimal GrossSales, decimal Discounts, decimal Tax, decimal NetRevenue, decimal CostOfGoods,
    decimal GrossProfit, decimal MarginPercent, int Transactions, int ItemsSold, decimal AverageBasket, decimal Refunds,
    int ReturnsCount, int VoidedCount, decimal DeliveryFees)
{
    public decimal ServiceCharges { get; init; }

    /// <summary>Tips on card payments: the staff's, not part of the sales.</summary>
    public decimal CardTips { get; init; }
}

/// <summary>A table or a server: bills, guests (where they were counted), sales, the average per guest and card tips.</summary>
public sealed record ServiceDoc(string Name, int Bills, int Guests, decimal Total, decimal? PerGuest, decimal Tips);

/// <summary>An item taken off an order. Not which order: those kept under a name are often called after the customer.</summary>
public sealed record RemovedItemDoc(DateTime Time, string Item, int Qty, decimal Amount, string Reason, string By, string ApprovedBy);

/// <summary>Everything taken off orders after it was sent, who took off how much, and the latest of them.</summary>
public sealed record RemovedDoc(int Items, decimal Amount, int CancelledOrders, IReadOnlyList<ReportRow> ByUser, IReadOnlyList<RemovedItemDoc> Last);

public sealed record ComboPickDoc(string Combo, string Part, string Item, int Qty);

/// <param name="Used">With its unit ("2.5 kg"), in the POS's language.</param>
public sealed record IngredientUseDoc(string Name, string Used, decimal Cost);

/// <summary>What the items sold cost, the waste and what was missing when counting; percentages of the items' sales.</summary>
public sealed record FoodCostDoc(
    decimal Items, decimal? ItemsPercent, decimal Waste, decimal Missing, decimal Total, decimal? TotalPercent,
    IReadOnlyList<ReportRow> WasteByReason, IReadOnlyList<IngredientUseDoc> Ingredients);

/// <summary>Percent change against the same length of time just before (null when there was nothing before).</summary>
public sealed record ReportChange(decimal? Sales, decimal? Transactions, decimal? Profit);

/// <summary>A day's sales; Profit as on the Reports page (net revenue minus cost, returns on the day they came back).</summary>
public sealed record DayPoint(string Date, int Count, decimal Total, decimal Profit);

/// <summary>Sales in one hour of one weekday (0 = Monday) over the period: when the shop is busy.</summary>
public sealed record HeatCell(int Weekday, int Hour, int Count, decimal Total);

/// <summary>Counts only, never who: sales with a customer attached, how many customers, and how many had bought before.</summary>
public sealed record CustomerCounts(int Sales, int Customers, int Returning);

public sealed record HourPoint(int Hour, int Count, decimal Total);

public sealed record SettlementDoc(DateTime Date, string? Courier, string Method, int Orders, decimal Expected, decimal Received);

public sealed record DrawerCloseDoc(
    DateTime ClosedAt, string Cashier, string? Till, decimal Expected, decimal? Counted, decimal ExpectedLbp, decimal? CountedLbp);

/// <summary>A full report for a period, a day or a month (the POS Reports page, without customer names).</summary>
public sealed record ReportDoc
{
    /// <summary>First and last day covered (yyyy-MM-dd, both included).</summary>
    public required string From { get; init; }
    public required string To { get; init; }
    public required ReportTotals Totals { get; init; }
    public required ReportChange Change { get; init; }
    public IReadOnlyList<DayPoint> ByDay { get; init; } = [];
    public IReadOnlyList<HourPoint> ByHour { get; init; } = [];

    /// <summary>The same length of time just before, day by day (lined up with <see cref="ByDay"/> by position).</summary>
    public IReadOnlyList<DayPoint> PreviousByDay { get; init; } = [];

    /// <summary>For a single day: the same weekday a week before, hour by hour.</summary>
    public IReadOnlyList<HourPoint> PreviousByHour { get; init; } = [];
    public IReadOnlyList<HeatCell> Heatmap { get; init; } = [];
    public CustomerCounts? Customers { get; init; }
    public IReadOnlyList<ReportRow> Payments { get; init; } = [];
    public IReadOnlyList<ReportRow> Categories { get; init; } = [];
    public IReadOnlyList<ReportRow> Products { get; init; } = [];
    public IReadOnlyList<ReportRow> Cashiers { get; init; } = [];

    /// <summary>Options picked ("Size: Large") and what was picked in combos.</summary>
    public IReadOnlyList<ReportRow> Options { get; init; } = [];
    public IReadOnlyList<ComboPickDoc> Combos { get; init; } = [];

    /// <summary>Eat in, takeaway, delivery.</summary>
    public IReadOnlyList<ReportRow> OrderTypes { get; init; } = [];
    public IReadOnlyList<ServiceDoc> Tables { get; init; } = [];

    /// <summary>Empty where everyone pays at the counter: the cashiers say the same.</summary>
    public IReadOnlyList<ServiceDoc> Servers { get; init; } = [];

    /// <summary>Happy hours, discounts and prices typed lower at the till.</summary>
    public IReadOnlyList<ReportRow> Reductions { get; init; } = [];
    public RemovedDoc? Removed { get; init; }

    /// <summary>Null when nothing was recorded about ingredients or waste.</summary>
    public FoodCostDoc? FoodCost { get; init; }
    public IReadOnlyList<ReportRow> Channels { get; init; } = [];
    public IReadOnlyList<ReportRow> ReturnsByReason { get; init; } = [];
    public IReadOnlyList<ReportRow> TopReturned { get; init; } = [];
    public IReadOnlyList<ReportRow> RefundsByMethod { get; init; } = [];
    public IReadOnlyList<SettlementDoc> Settlements { get; init; } = [];
    public IReadOnlyList<DrawerCloseDoc> DrawerCloses { get; init; } = [];
}

public sealed record OpenDrawerDoc(string? Till, string Cashier, DateTime OpenedAt, int Sales, decimal ExpectedCash, decimal ExpectedCashLbp)
{
    /// <summary>What the drawer's sales came to (every payment method).</summary>
    public decimal TotalSales { get; init; }
}

public sealed record SaleLineDoc(string Product, string Options, int Qty, decimal Amount);

/// <summary>An order not paid yet. No name when it isn't at a table: it is often the customer's.</summary>
/// <param name="Type">Eat in or takeaway, in the POS's language.</param>
public sealed record OpenOrderDoc(string? Table, int? Number, string Type, string? Server, DateTime OpenedAt, int Guests, int Items, decimal Total, bool BillPrinted);

/// <summary>Every order waiting to be paid, and the oldest of them.</summary>
public sealed record OpenOrdersDoc(int Count, decimal Total, int Guests, IReadOnlyList<OpenOrderDoc> Orders);

public sealed record RecentSaleDoc(string Receipt, DateTime Time, string? Cashier, decimal Total, int Items, string Status, string? Channel)
{
    public IReadOnlyList<SaleLineDoc> Lines { get; init; } = [];

    /// <summary>Eat in, takeaway or delivery, and the table it was served at.</summary>
    public string? Type { get; init; }
    public string? Table { get; init; }
}

/// <summary>What is happening now: open drawers, orders waiting to be paid, the last sales, recent drawer closes, low stock.</summary>
public sealed record LiveDoc(
    IReadOnlyList<OpenDrawerDoc> OpenDrawers, IReadOnlyList<RecentSaleDoc> RecentSales, IReadOnlyList<DrawerCloseDoc> RecentCloses,
    int LowStockCount, int OutOfStockCount)
{
    /// <summary>The last 14 days including today, for the small trend lines.</summary>
    public IReadOnlyList<DayPoint> Trend14 { get; init; } = [];

    /// <summary>Null where orders are always paid straight away.</summary>
    public OpenOrdersDoc? OpenOrders { get; init; }
}

/// <summary>An item to reorder, with what it sold in the last 30 days and how many days its stock lasts at that pace.</summary>
public sealed record LowStockDoc(string Product, string Sku, int Stock, int Reorder)
{
    public int Sold30 { get; init; }
    public int? DaysLeft { get; init; }
}

public sealed record SlowMoverDoc(string Product, int Stock, decimal Value, DateTime? LastSold);

public sealed record StockDoc(
    int Skus, int Units, decimal CostValue, decimal RetailValue, int LowStockCount, int OutOfStockCount, int SlowSinceDays,
    IReadOnlyList<ReportRow> ByCategory, IReadOnlyList<LowStockDoc> LowStock, IReadOnlyList<SlowMoverDoc> SlowMovers)
{
    /// <summary>Null when the store doesn't keep ingredients.</summary>
    public IngredientStockDoc? Ingredients { get; init; }
}

/// <summary>The ingredients' stock: how many, what it cost, and the ones to buy.</summary>
public sealed record IngredientStockDoc(int Count, decimal Value, int BelowZero, IReadOnlyList<LowIngredientDoc> Low);

/// <param name="Stock">With its unit ("2.5 kg"), in the POS's language, as is <paramref name="LowAt"/>.</param>
/// <param name="BelowZero">More was used than there was on paper: it needs counting.</param>
public sealed record LowIngredientDoc(string Name, string Stock, string LowAt, bool BelowZero);

/// <summary>
/// Every item counted in stock, for looking it up from the website ("how many colas are left?"). Short names, as it is the
/// biggest thing the POS sends. Split in parts so a long list still fits; selling prices only, never costs.
/// </summary>
public sealed record CatalogDoc(int Part, int Parts, IReadOnlyList<CatalogItem> Items);

/// <param name="N">Name.</param>
/// <param name="C">Category.</param>
/// <param name="P">Price.</param>
/// <param name="K">Code (SKU).</param>
/// <param name="B">Barcode.</param>
/// <param name="Q">In stock.</param>
/// <param name="R">Reorder level.</param>
/// <param name="S">Sold in the last 30 days, in combos too.</param>
public sealed record CatalogItem(string N, string? C, decimal P, string K, string? B, int Q, int R, int S);

/// <summary>
/// An account allowed to sign in (managers and admins). Never the password: the PBKDF2 salt the browser needs, and a
/// SHA-256 of the stored PBKDF2 key that the website compares with what the browser works out.
/// </summary>
public sealed record OnlineUser(string Username, string Name, string Role, string Salt, int Iterations, string Verifier);
