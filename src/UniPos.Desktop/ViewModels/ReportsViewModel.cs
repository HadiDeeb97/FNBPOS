using UniPos.Data.Services;
using UniPos.Desktop.Converters;
using UniPos.Desktop.Infrastructure;
using UniPos.Desktop.Services;
using UniPos.Desktop.ViewModels.Dialogs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using UniPos.Core.Text;
using UniPos.Core.Localization;

namespace UniPos.Desktop.ViewModels;

/// <summary>One bar of a simple bar chart (height already scaled to the chart).</summary>
public sealed record ChartBar(string Label, double Height, string Tooltip);

public sealed partial class ReportsViewModel(
    IDialogService dialogs, ReportService reports, SettingsService settings, PrintService print, DeliveryService deliveries, Session session)
    : ViewModelBase(dialogs), IPageViewModel
{
    public string Title => Loc.T("Nav.Reports");

    [ObservableProperty]
    public partial DateTime From { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty]
    public partial DateTime To { get; set; } = DateTime.Today;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DailyBars), nameof(HourlyBars), nameof(SalesChangeText), nameof(TransactionsChangeText),
        nameof(ProfitChangeText), nameof(DeliveryReceived), nameof(DeliveryKept), nameof(ShowCombos), nameof(ShowFoodCost), nameof(ShowOrderTypes),
        nameof(ShowTables), nameof(ShowServers), nameof(ShowDeliveries), nameof(ShowRemoved), nameof(ItemCostText), nameof(RealCostText),
        nameof(MissingLabel), nameof(MissingCost), nameof(RemovedText), nameof(CancelledText))]
    public partial SalesReport? Report { get; set; }

    [ObservableProperty]
    public partial StockAlerts? Alerts { get; set; }

    /// <summary>What delivery companies still owe right now (not limited to the period).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeliveryOwed), nameof(ShowDeliveries))]
    public partial List<CourierBalance> DeliveryBalances { get; set; } = [];

    public decimal DeliveryOwed => DeliveryBalances.Sum(b => b.Owed);
    public decimal DeliveryReceived => Report?.Settlements.Sum(s => s.Received) ?? 0;

    /// <summary>Kept by the companies (fees) or paid short, in the period.</summary>
    public decimal DeliveryKept => -(Report?.Settlements.Sum(s => s.Difference) ?? 0);

    // A section shows when its feature is on at this till, and also while the period has something recorded with it.
    public bool ShowCombos => session.Features.Combos || Report?.ComboPicks.Count > 0;
    public bool ShowFoodCost => session.Features.Recipes || Report?.FoodCost.IsEmpty == false;
    public bool ShowOrderTypes => session.Features.Takeaway || session.Features.Delivery || Report?.ByOrderType.Count > 1;
    public bool ShowTables => session.Features.Tables || Report?.ByTable.Count > 0;

    /// <summary>At a counter everyone serves the orders they take: the cashiers' section says the same.</summary>
    public bool ShowServers => session.Features.OpenOrders || session.Features.Tips;
    public bool ShowDeliveries => session.Features.Delivery || Report?.ByChannel.Count > 1 || Report?.Settlements.Count > 0 || DeliveryOwed != 0;
    public bool ShowRemoved => session.Features.OpenOrders || Report?.Removed.Count > 0;

    public string ItemCostText => PercentText(Report?.FoodCost.ItemsPercent);
    public string RealCostText => PercentText(Report?.FoodCost.TotalPercent);
    private static string PercentText(decimal? percent) => percent is { } p ? Loc.T("Reports.ItemsCostPercent", p.ToString("0.#")) : "";

    /// <summary>Counting can also find more than the system said.</summary>
    public string MissingLabel => Loc.T(Report?.FoodCost.Missing < 0 ? "Reports.FoodCostMore" : "Reports.FoodCostMissing");
    public decimal MissingCost => Math.Abs(Report?.FoodCost.Missing ?? 0);

    public string RemovedText => Report is { } r ? Loc.T("Reports.RemovedTotalFormat", r.RemovedItems, CurrencyFormat.Format(r.RemovedTotal)) : "";
    public string CancelledText => Report is { CancelledOrders: > 0 } r ? Loc.T("Reports.CancelledOrdersFormat", r.CancelledOrders) : "";

    private const double ChartHeight = 150;

    public List<ChartBar> DailyBars => Bars(Report?.ByDay.Select(d => (DateText.DayMonth(d.Date), d.Total, $"{DateText.WithDay(d.Date, DateText.Date(d.Date))}: {CurrencyFormat.Format(d.Total)} · {d.Transactions}")));

    public List<ChartBar> HourlyBars => Bars(Report?.ByHour.Select(h => ($"{h.Hour:00}", h.Total, $"{h.Hour:00}:00–{h.Hour + 1:00}:00: {CurrencyFormat.Format(h.Total)} · {h.Transactions}")));

    public string SalesChangeText => ChangeText(Report?.SalesChangePercent);
    public string TransactionsChangeText => ChangeText(Report?.TransactionsChangePercent);
    public string ProfitChangeText => ChangeText(Report?.ProfitChangePercent);

    private static string ChangeText(decimal? percent) => percent switch
    {
        null => Loc.T("Reports.NoComparison"),
        >= 0 => Loc.T("Reports.ChangeUp", percent.Value.ToString("0.#")),
        _ => Loc.T("Reports.ChangeDown", Math.Abs(percent.Value).ToString("0.#")),
    };

    private static List<ChartBar> Bars(IEnumerable<(string Label, decimal Value, string Tooltip)>? points)
    {
        var list = points?.ToList() ?? [];
        var max = list.Count == 0 ? 0 : list.Max(p => p.Value);
        return list.Select(p => new ChartBar(p.Label, max <= 0 ? 0 : Math.Max(2, (double)(p.Value / max) * ChartHeight), p.Tooltip)).ToList();
    }

    [ObservableProperty]
    public partial InventoryValuation? Valuation { get; set; }

    public Task OnNavigatedToAsync() => LoadAsync();

    /// <summary>The dates the figures on screen are for.</summary>
    [ObservableProperty]
    public partial string? PeriodText { get; set; }

    private bool _reloadPending;
    private bool _settingRange;

    // Picking a date reloads straight away (no need to press Run).
    partial void OnFromChanged(DateTime value)
    {
        if (!_settingRange) _ = LoadAsync();
    }

    partial void OnToChanged(DateTime value)
    {
        if (!_settingRange) _ = LoadAsync();
    }

    [RelayCommand]
    private Task RunReportAsync() => LoadAsync();

    /// <summary>
    /// Loads the report for From–To. A request made while one is loading (a quick-range click, a date change) runs
    /// right after it, so the figures always match the dates shown.
    /// </summary>
    private async Task LoadAsync()
    {
        if (IsBusy)
        {
            _reloadPending = true;
            return;
        }
        do
        {
            _reloadPending = false;
            var from = From.Date;
            var to = To.Date;
            if (to < from) (from, to) = (to, from);
            await RunAsync(async () =>
            {
                // The four parts don't depend on each other: load them side by side.
                var report = reports.GetSalesReportAsync(from, to.AddDays(1));
                var valuation = reports.GetInventoryValuationAsync();
                var alerts = reports.GetStockAlertsAsync(from, to.AddDays(1));
                var balances = deliveries.GetBalancesAsync();
                await Task.WhenAll(report, valuation, alerts, balances);
                Report = report.Result;
                Valuation = valuation.Result;
                Alerts = alerts.Result;
                DeliveryBalances = balances.Result;
                PeriodText = from == to
                    ? Loc.T("Reports.PeriodDay", DateText.LongDate(from))
                    : Loc.T("Reports.PeriodRange", DateText.Date(from), DateText.Date(to));
            });
        }
        while (_reloadPending);
    }

    [RelayCommand]
    private Task QuickRangeAsync(string range)
    {
        var today = DateTime.Today;
        _settingRange = true;
        try
        {
            (From, To) = range switch
            {
                "today" => (today, today),
                "yesterday" => (today.AddDays(-1), today.AddDays(-1)),
                "week" => (today.AddDays(-((7 + (int)today.DayOfWeek - 1) % 7)), today),
                "lastmonth" => (new DateTime(today.Year, today.Month, 1).AddMonths(-1), new DateTime(today.Year, today.Month, 1).AddDays(-1)),
                "year" => (new DateTime(today.Year, 1, 1), today),
                _ => (new DateTime(today.Year, today.Month, 1), today),
            };
        }
        finally
        {
            _settingRange = false;
        }
        return LoadAsync();
    }

    [RelayCommand]
    private void Export(string section)
    {
        if (Report is null) return;
        var path = Dialogs.SaveFile(Loc.T("Reports.ExportTitle"), Loc.T("Common.CsvFilter"), $"{section}_{From:yyyyMMdd}_{To:yyyyMMdd}.csv");
        if (path is null) return;
        try
        {
            switch (section)
            {
                case "daily":
                    CsvExporter.Write(path, [Loc.T("Common.Date"), Loc.T("Reports.Transactions"), Loc.T("Common.Total")],
                        Report.ByDay.Select(d => new object?[] { d.Date.ToString("yyyy-MM-dd"), d.Transactions, d.Total }));
                    break;
                case "payments":
                    CsvExporter.Write(path, [Loc.T("Reports.Method"), Loc.T("Reports.Count"), Loc.T("Common.Amount")], Report.ByPaymentMethod.Select(x => new object?[] { x.Name, x.Count, x.Amount }));
                    break;
                case "channels":
                    CsvExporter.Write(path, [Loc.T("History.Source"), Loc.T("Reports.Sales"), Loc.T("Common.Items"), Loc.T("Common.Total")], Report.ByChannel.Select(x => new object?[] { x.Name, x.Count, x.Quantity, x.Amount }));
                    break;
                case "customers":
                    CsvExporter.Write(path, [Loc.T("Common.Customer"), Loc.T("Reports.Sales"), Loc.T("Common.Items"), Loc.T("Common.Total")], Report.TopCustomers.Select(x => new object?[] { x.Name, x.Count, x.Quantity, x.Amount }));
                    break;
                case "hours":
                    CsvExporter.Write(path, [Loc.T("Reports.Hour"), Loc.T("Reports.Transactions"), Loc.T("Common.Total")], Report.ByHour.Select(h => new object?[] { $"{h.Hour:00}:00", h.Transactions, h.Total }));
                    break;
                case "types":
                    CsvExporter.Write(path, [Loc.T("Common.Type"), Loc.T("Reports.Sales"), Loc.T("Common.Items"), Loc.T("Common.Total"), Loc.T("Reports.AverageBill"), Loc.T("Reports.Share")],
                        Report.ByOrderType.Select(x => new object?[] { x.Name, x.Count, x.Quantity, x.Amount, x.Average, x.SharePercent }));
                    break;
                case "tables" or "servers":
                    CsvExporter.Write(path, [Loc.T(section == "tables" ? "Reports.Table" : "Reports.Server"), Loc.T("Reports.Bills"), Loc.T("Reports.Guests"), Loc.T("Common.Total"), Loc.T("Reports.AverageBill"), Loc.T("Reports.PerGuest"), Loc.T("Reports.Tips")],
                        (section == "tables" ? Report.ByTable : Report.ByServer).Select(x => new object?[] { x.Name, x.Bills, x.Guests, x.Total, x.AverageBill, x.PerGuest, x.CardTips }));
                    break;
                case "combos":
                    CsvExporter.Write(path, [Loc.T("Reports.Combo"), Loc.T("Reports.ComboPart"), Loc.T("Common.Item"), Loc.T("Reports.Units"), Loc.T("Reports.ExtraPrice")],
                        Report.ComboPicks.Select(x => new object?[] { x.Combo, x.Part, x.Item, x.Quantity, x.Extra }));
                    break;
                case "removed":
                    CsvExporter.Write(path, [Loc.T("Common.Date"), Loc.T("Reports.Order"), Loc.T("Common.Item"), Loc.T("Reports.Options"), Loc.T("Common.Qty"), Loc.T("Common.Amount"), Loc.T("Common.Reason"), Loc.T("Reports.RemovedBy"), Loc.T("Reports.ApprovedBy"), Loc.T("Reports.CancelledOrder")],
                        Report.Removed.Select(x => new object?[] { x.At, x.Order, x.Item, x.Options, x.Quantity, x.Amount, x.Reason, x.By, x.ApprovedBy, Loc.T(x.OrderCancelled ? "Common.Yes" : "Common.No") }));
                    break;
                case "voided":
                    CsvExporter.Write(path, [Loc.T("Common.Date"), Loc.T("Common.Receipt"), Loc.T("Common.Total"), Loc.T("Common.Reason"), Loc.T("Common.By")],
                        Report.VoidedSales.Select(x => new object?[] { x.At, x.Receipt, x.Total, x.Reason, x.By }));
                    break;
                case "reductions":
                    CsvExporter.Write(path, [Loc.T("Common.Name"), Loc.T("Common.Items"), Loc.T("Common.Amount")], Report.Reductions.Select(x => new object?[] { x.Name, x.Quantity, x.Amount }));
                    break;
                case "ingredients":
                    CsvExporter.Write(path, [Loc.T("Ingredients.Ingredient"), Loc.T("Ingredients.Unit"), Loc.T("Reports.Used"), Loc.T("Reports.Wasted"), Loc.T("Reports.CountDifference"), Loc.T("Reports.Bought"), Loc.T("Reports.TotalCost")],
                        Report.FoodCost.Ingredients.Select(x => new object?[] { x.Name, Loc.EnumText(x.Unit), x.Used, x.Wasted, x.Difference, x.Bought, x.Cost }));
                    break;
                case "waste":
                    CsvExporter.Write(path, [Loc.T("Common.Reason"), Loc.T("Reports.Count"), Loc.T("Common.Cost")], Report.FoodCost.WasteByReason.Select(x => new object?[] { x.Name, x.Count, x.Amount }));
                    break;
                case "returns":
                    CsvExporter.Write(path, [Loc.T("Common.Item"), Loc.T("Reports.Units"), Loc.T("Reports.Refunded")], Report.TopReturned.Select(x => new object?[] { x.Name, x.Quantity, x.Amount }));
                    break;
                case "settlements":
                    CsvExporter.Write(path, [Loc.T("Common.Date"), Loc.T("Deliveries.Company"), Loc.T("Reports.Method"), Loc.T("Reports.Orders"), Loc.T("Reports.Expected"), Loc.T("Reports.Received"), Loc.T("Reports.Difference")],
                        Report.Settlements.Select(x => new object?[] { x.Date, x.Courier, Loc.EnumText(x.Method), x.Orders, x.Expected, x.Received, x.Difference }));
                    break;
                case "cash":
                    CsvExporter.Write(path, [Loc.T("Common.Date"), Loc.T("Common.User"), Loc.T("Reports.Type"), Loc.T("Reports.Currency"), Loc.T("Common.Amount"), Loc.T("Common.Reason")],
                        Report.CashMovements.Select(x => new object?[] { x.Date, x.User, Loc.EnumText(x.Type), Loc.EnumText(x.Currency), x.Amount, x.Reason }));
                    break;
                case "shifts":
                    CsvExporter.Write(path, [Loc.T("Shift.ClosedCol"), Loc.T("Common.Cashier"), Loc.T("Shift.ExpectedCol"), Loc.T("Shift.CountedCol"), Loc.T("Shift.VarianceCol"), Loc.T("Shift.VarianceLbpCol")],
                        Report.ShiftCloses.Select(x => new object?[] { x.ClosedAt, x.Cashier, x.Expected, x.Counted, x.Variance, x.VarianceLbp }));
                    break;
                case "lowstock" or "slow":
                    var stock = section == "lowstock" ? Alerts?.LowStock ?? [] : Alerts?.SlowMovers ?? [];
                    CsvExporter.Write(path, [Loc.T("Common.Item"), Loc.T("Menu.Code"), Loc.T("Common.Stock"), Loc.T("Reports.ReorderAt"), Loc.T("Reports.ValueAtCost"), Loc.T("Reports.LastSold")],
                        stock.Select(x => new object?[] { x.Product, x.Sku, x.Stock, x.ReorderLevel, x.CostValue, x.LastSold }));
                    break;
                case "cashiers":
                    CsvExporter.Write(path, [Loc.T("Common.Cashier"), Loc.T("Reports.Transactions"), Loc.T("Common.Items"), Loc.T("Common.Total")], Report.ByCashier.Select(x => new object?[] { x.Name, x.Count, x.Quantity, x.Amount }));
                    break;
                default:
                    var rows = section switch
                    {
                        "categories" => Report.ByCategory,
                        "options" => Report.ByOption,
                        _ => Report.TopProducts,
                    };
                    CsvExporter.Write(path, [Loc.T("Common.Name"), Loc.T("Reports.Units"), Loc.T("Reports.NetSales"), Loc.T("Reports.Cost"), Loc.T("Reports.Profit"), Loc.T("Reports.Margin")],
                        rows.Select(x => new object?[] { x.Name, x.Quantity, x.Amount, x.Cost, x.Profit, x.MarginPercent }));
                    break;
            }
            Dialogs.Toast(Loc.T("Reports.Exported"));
        }
        catch (Exception ex)
        {
            Dialogs.Error(Loc.T("Common.ExportFailed"), ex);
        }
    }

    [RelayCommand]
    private void PrintSummary()
    {
        if (Report is not { } r) return;
        string M(decimal v) => CurrencyFormat.Format(v);
        string Row(string l, string v) => $"{l,-28}{v,14}";
        var lines = new List<string>
        {
            settings.Current.StoreName.ToUpperInvariant(),
            Loc.T("Reports.SummaryHeader", r.From, r.To.AddDays(-1)),
            new('-', 42),
            Row(Loc.T("Reports.Transactions"), r.Transactions.ToString()),
            Row(Loc.T("Reports.ItemsSold"), r.ItemsSold.ToString()),
            Row(Loc.T("Reports.GrossSales"), M(r.GrossSales)),
            Row(Loc.T("Common.Discounts"), M(-r.Discounts)),
            Row(Loc.T("Reports.TaxCollected"), M(r.Tax)),
            Row(Loc.T("Reports.ServiceCharges"), M(r.ServiceCharges)),
            Row(Loc.T("Reports.TotalSalesInclTax"), M(r.TotalSales)),
            Row(Loc.T("Shift.Refunds"), M(-r.Refunds)),
            Row(Loc.T("Reports.NetRevenueExTax"), M(r.NetRevenue)),
            Row(Loc.T("Reports.CostOfGoods"), M(r.CostOfGoods)),
            Row(Loc.T("Reports.GrossProfit"), M(r.GrossProfit)),
            Row(Loc.T("Reports.Margin"), $"{r.MarginPercent:0.0}%"),
            Row(Loc.T("Reports.AverageBasket"), M(r.AverageBasket)),
            new('-', 42),
            Loc.T("Common.Payments"),
        };
        lines.AddRange(r.ByPaymentMethod.Select(p => Row("  " + p.Name, M(p.Amount))));
        if (r.CardTips > 0)
        {
            lines.Add(Row("  " + Loc.T("Reports.CardTips"), M(r.CardTips)));
            if (ShowServers) lines.AddRange(r.ByServer.Where(s => s.CardTips > 0).Select(s => Row("    " + s.Name, M(s.CardTips))));
        }
        if (r.ByOrderType.Count > 1)
        {
            lines.Add(new string('-', 42));
            lines.Add(Loc.T("Reports.OrderTypes"));
            lines.AddRange(r.ByOrderType.Select(t => Row($"  {t.Name} ({t.Count})", M(t.Amount))));
        }
        if (!r.FoodCost.IsEmpty)
        {
            lines.Add(new string('-', 42));
            lines.Add(Loc.T("Reports.FoodCost"));
            lines.Add(Row("  " + Loc.T("Reports.FoodCostItems"), M(r.FoodCost.Items)));
            lines.Add(Row("  " + Loc.T("Reports.Waste"), M(r.FoodCost.Waste)));
            if (r.FoodCost.Missing != 0) lines.Add(Row("  " + MissingLabel, M(MissingCost)));
            lines.Add(Row("  " + Loc.T("Reports.FoodCostReal"), $"{M(r.FoodCost.Total)} {r.FoodCost.TotalPercent:0.#}%"));
        }
        if (r.RemovedItems > 0 || r.VoidedCount > 0)
        {
            lines.Add(new string('-', 42));
            if (r.RemovedItems > 0) lines.Add(Row($"{Loc.T("Reports.RemovedItems")} ({r.RemovedItems})", M(r.RemovedTotal)));
            if (r.VoidedCount > 0) lines.Add(Row(Loc.T("Reports.Voided"), r.VoidedCount.ToString()));
        }
        if (r.ByChannel.Any(c => c.Name != Loc.EnumText(Core.SalesChannel.InStore)))
        {
            lines.Add(new string('-', 42));
            lines.Add(Loc.T("Reports.Channels"));
            lines.AddRange(r.ByChannel.Select(c => Row($"  {c.Name} ({c.Count})", M(c.Amount))));
            lines.Add(Row("  " + Loc.T("History.DeliveryFee"), M(r.DeliveryFees)));
        }
        if (r.ReturnsCount > 0)
        {
            lines.Add(new string('-', 42));
            lines.Add(Loc.T("Reports.Returns"));
            lines.AddRange(r.RefundsByMethod.Select(m => Row($"  {m.Name} ({m.Count})", M(-m.Amount))));
        }
        if (r.Settlements.Count > 0 || DeliveryOwed > 0)
        {
            lines.Add(new string('-', 42));
            lines.Add(Loc.T("Reports.Deliveries"));
            lines.Add(Row("  " + Loc.T("Reports.DeliveryReceived"), M(DeliveryReceived)));
            lines.Add(Row("  " + Loc.T("Reports.DeliveryKept"), M(DeliveryKept)));
            lines.Add(Row("  " + Loc.T("Reports.DeliveryOwedNow"), M(DeliveryOwed)));
        }
        lines.Add(new string('-', 42));
        lines.Add(Loc.T("Reports.TopCategories"));
        lines.AddRange(r.ByCategory.Take(10).Select(c => Row($"  {c.Name} ({c.Quantity})", M(c.Amount))));
        lines.Add(new string('-', 42));
        lines.Add(Loc.T("Reports.TopProducts"));
        lines.AddRange(r.TopProducts.Take(10).Select(p => Row($"  {(p.Name.Length > 20 ? p.Name[..20] : p.Name)} ({p.Quantity})", M(p.Amount))));
        Dialogs.ShowDialog(new TextPreviewViewModel(Dialogs, print, Loc.T("Reports.SalesSummary"), lines));
    }
}
