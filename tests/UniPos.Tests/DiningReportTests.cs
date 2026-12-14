using System.Text.Json;
using UniPos.Core;
using UniPos.Core.Localization;
using UniPos.Data.OnlineReports;
using UniPos.Data.Services;

namespace UniPos.Tests;

/// <summary>Reports by table, server and order type, what was taken off orders, and what of it reaches the website.</summary>
public class DiningReportTests
{
    private static Task<SalesReport> TodayAsync(TestDatabase db) => db.Reports.GetSalesReportAsync(DateTime.Today, DateTime.Today.AddDays(1));

    private static OnlineReportsBuilder Builder(TestDatabase db) => new(db.Factory, db.Reports, db.Shifts, db.Orders, db.Ingredients);

    [Fact]
    public async Task Tables_and_servers_show_bills_guests_and_tips()
    {
        await using var r = await Restaurant.OpenAsync();
        // Table 1: two guests with a split bill. Two steaks: 40 + 10% service + 10% tax = 48.40, half each.
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Steak.Id, 2))).Order;
        var bill = await r.Db.Orders.SplitAsync(order.Id, order.Version, [new SplitItem(order.Lines[0].Id, 1)], r.Waiter.Id);
        await r.PayAsync(await r.ReadAsync(order), new PaymentInput(PaymentMethod.Card, 24.20m, Tip: 3m));
        await r.PayAsync(bill);
        // Table 2: nobody said how many they are.
        var second = (await r.SeatAsync(r.T2, new CheckoutLine(r.Steak.Id, 1))).Order;
        second = await r.Db.Orders.SetServiceAsync(second.Id, second.Version, null, r.Db.Manager.Id);
        await r.PayAsync(second);
        // And one at the counter, to take away: no service charge.
        await r.Db.Sales.CompleteSaleAsync(new CheckoutRequest
        {
            UserId = r.Db.Cashier.Id, OrderType = OrderType.Takeaway, Lines = [new CheckoutLine(r.Cola.Id, 1)], Payments = [new PaymentInput(PaymentMethod.Cash, 2.20m)],
        });

        var report = await TodayAsync(r.Db);
        Assert.Equal([("Table 1", 2, 2, 48.40m, 3m), ("Table 2", 1, 0, 24.20m, 0m)], report.ByTable.Select(t => (t.Name, t.Bills, t.Guests, t.Total, t.CardTips)));
        Assert.Equal((24.20m, null), (report.ByTable[0].PerGuest, report.ByTable[1].PerGuest));
        Assert.Equal([("Walid Waiter", 2, 48.40m, 3m), ("Morgan Manager", 1, 24.20m, 0m), ("Casey Cashier", 1, 2.20m, 0m)],
            report.ByServer.Select(s => (s.Name, s.Bills, s.Total, s.CardTips)));
        Assert.Equal([(Loc.EnumText(OrderType.EatIn), 3, 72.60m), (Loc.EnumText(OrderType.Takeaway), 1, 2.20m)], report.ByOrderType.Select(t => (t.Name, t.Count, t.Amount)));
        Assert.Equal(report.TotalSales, report.ByOrderType.Sum(t => t.Amount));
        Assert.Equal(report.TotalSales, report.ByServer.Sum(s => s.Total));
    }

    [Fact]
    public async Task Items_taken_off_cancelled_orders_and_voided_sales_are_all_listed()
    {
        await using var r = await Restaurant.OpenAsync();
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Steak.Id, 2), new CheckoutLine(r.Cola.Id, 1))).Order;
        var steak = order.Lines.Single(l => l.ProductId == r.Steak.Id);
        await r.Db.Orders.VoidItemAsync(order.Id, order.Version, steak.Id, 1, "Overcooked", r.Waiter.Id, r.Db.Manager.Id);
        var left = (await r.SeatAsync(r.T2, new CheckoutLine(r.Soup.Id, 2))).Order;
        await r.Db.Orders.CancelAsync(left.Id, left.Version, "Walked out", r.Db.Manager.Id);
        var paid = (await r.SeatAsync(r.T3, new CheckoutLine(r.Cola.Id, 1))).Order;
        var sale = await r.PayAsync(paid);
        await r.Db.Sales.VoidSaleAsync(sale.Id, r.Db.Manager.Id, "Paid twice");

        var report = await TodayAsync(r.Db);
        Assert.Equal([("Table 2", "Soup", 2, 10m, "Walked out", "Morgan Manager", true), ("Table 1", "Steak", 1, 20m, "Overcooked", "Walid Waiter", false)],
            report.Removed.Select(x => (x.Order, x.Item, x.Quantity, x.Amount, x.Reason, x.By, x.OrderCancelled)));
        Assert.All(report.Removed, x => Assert.Equal("Morgan Manager", x.ApprovedBy));
        Assert.Equal((3, 30m, 1), (report.RemovedItems, report.RemovedTotal, report.CancelledOrders));
        Assert.Equal(["Walid Waiter", "Morgan Manager"], report.RemovedByUser.Select(u => u.Name));
        var voided = Assert.Single(report.VoidedSales);
        Assert.Equal((sale.ReceiptNumber, sale.Total, "Paid twice", "Morgan Manager"), (voided.Receipt, voided.Total, voided.Reason, voided.By));
        Assert.Equal(0, report.Transactions); // table 1 hasn't paid
    }

    [Fact]
    public async Task The_website_gets_the_same_figures_and_open_orders_without_the_names_people_gave()
    {
        await using var r = await Restaurant.OpenAsync();
        await r.PayAsync((await r.SeatAsync(r.T1, new CheckoutLine(r.Steak.Id, 1))).Order);
        var seated = (await r.SeatAsync(r.T2, new CheckoutLine(r.Soup.Id, 2))).Order;
        await r.Db.Orders.VoidItemAsync(seated.Id, seated.Version, seated.Lines[0].Id, 1, "Cold", r.Waiter.Id, r.Db.Manager.Id);
        await r.Db.Orders.SaveAsync(new OrderRound { UserId = r.Waiter.Id, Label = "Georgette", NewLines = [new CheckoutLine(r.Cola.Id, 1)] });

        var live = await Builder(r.Db).LiveAsync();
        Assert.Equal((2, 2), (live.OpenOrders!.Count, live.OpenOrders.Guests));
        Assert.Equal(["Table 2", null], live.OpenOrders.Orders.Select(o => o.Table));
        Assert.Equal(live.OpenOrders.Total, live.OpenOrders.Orders.Sum(o => o.Total));
        Assert.Equal((Loc.EnumText(OrderType.EatIn), "Table 1"), (live.RecentSales[0].Type, live.RecentSales[0].Table));

        var doc = await Builder(r.Db).PeriodAsync("today", DateTime.Today);
        var report = await TodayAsync(r.Db);
        Assert.Equal(report.ByTable.Select(t => (t.Name, t.Total, t.PerGuest)), doc.Tables.Select(t => (t.Name, t.Total, t.PerGuest)));
        Assert.Equal(report.ByServer.Select(s => (s.Name, s.Bills)), doc.Servers.Select(s => (s.Name, s.Bills)));
        Assert.Equal((1, 5m, "Cold"), (doc.Removed!.Items, doc.Removed.Amount, Assert.Single(doc.Removed.Last).Reason));
        Assert.Equal(report.ServiceCharges, doc.Totals.ServiceCharges);
        Assert.Null(doc.FoodCost); // no recipes, no waste

        Assert.DoesNotContain("Georgette", JsonSerializer.Serialize(live) + JsonSerializer.Serialize(doc));
    }
}
