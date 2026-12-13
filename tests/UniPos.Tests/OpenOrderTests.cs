using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Localization;
using UniPos.Core.Pricing;
using UniPos.Core.Receipts;
using UniPos.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Tests;

/// <summary>Orders kept open and paid later: rounds, bills, items taken off, splits, and two tills on the same order.</summary>
public class OpenOrderTests
{
    /// <summary>A café (10% service, 10% tax on top) with a crepe made in the kitchen, a latte at the bar and cans of soda counted in stock.</summary>
    private sealed record Cafe(TestDatabase Db, Product Crepe, Product Latte, Product Soda) : IAsyncDisposable
    {
        public OrderRound Round(params CheckoutLine[] lines) =>
            new() { UserId = Db.Cashier.Id, Label = "Rami", NewLines = lines };

        public OrderRound Round(Order order, params CheckoutLine[] lines) =>
            Round(lines) with { OrderId = order.Id, Version = order.Version, Label = order.Label };

        public async Task<Order> OpenAsync(params CheckoutLine[] lines) => (await Db.Orders.SaveAsync(Round(lines))).Order;

        public CheckoutRequest Pay(Order order, params PaymentInput[] payments) => new()
        {
            UserId = Db.Cashier.Id, OrderId = order.Id, OrderVersion = order.Version, Lines = [], Payments = payments, ExchangeRate = 89_500m,
        };

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static async Task<Cafe> SetUpAsync(Action<StoreSettings>? configure = null)
    {
        var db = await TestDatabase.CreateAsync(s =>
        {
            s.ServiceChargePercent = 10m;
            s.LbpEnabled = false;
            configure?.Invoke(s);
        });
        await db.Features.SaveAsync(new FeatureChoices(Venue.Cafe, new Dictionary<Feature, bool?>()), db.Admin.Id);
        var kitchen = await db.Kitchen.SaveStationAsync(new Station { Name = "Kitchen" });
        var bar = await db.Kitchen.SaveStationAsync(new Station { Name = "Bar" });
        var category = await db.Categories.SaveAsync(new Category { Name = "Menu" });
        var crepe = await db.Products.SaveAsync(new Product { Name = "Crepe", CategoryId = category.Id, Price = 10m, Cost = 3m, StationId = kitchen.Id }, db.Admin.Id);
        var latte = await db.Products.SaveAsync(new Product { Name = "Latte", CategoryId = category.Id, Price = 4m, Cost = 1m, StationId = bar.Id }, db.Admin.Id);
        var soda = await db.Products.SaveAsync(
            new Product { Name = "Soda", CategoryId = category.Id, Price = 2m, Cost = 1m, TrackStock = true, StockQuantity = 5 }, db.Admin.Id);
        return new Cafe(db, crepe, latte, soda);
    }

    [Fact]
    public async Task An_order_stays_open_takes_rounds_and_becomes_a_sale_when_paid()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, latte, soda) = cafe;
        var shift = await db.OpenShiftAsync();

        var first = await db.Orders.SaveAsync(cafe.Round(new CheckoutLine(crepe.Id, 1, Note: "no nuts"), new CheckoutLine(soda.Id, 2)));
        Assert.Equal(("Rami", 1, 1), (first.Order.Label, first.Order.OrderNumber, first.Order.Rounds));
        Assert.Equal("Crepe", Assert.Single(Assert.Single(await db.Kitchen.GetByIdsAsync(first.TicketIds)).Ticket.Lines).ProductName);

        // Not a sale yet: nothing sold, no stock moved.
        Assert.Equal(5, (await db.GetItemAsync(soda.Id)).StockQuantity);
        Assert.Equal(0, (await db.Reports.GetSalesReportAsync(DateTime.Today, DateTime.Today.AddDays(1))).Transactions);

        // The second round only prints what is new.
        var second = await db.Orders.SaveAsync(cafe.Round(first.Order, new CheckoutLine(latte.Id, 2)));
        var ticket = Assert.Single(await db.Kitchen.GetByIdsAsync(second.TicketIds));
        Assert.Equal(("Bar", 2, "Rami", ""), (ticket.Station, ticket.Ticket.Round, ticket.Ticket.CallName, ticket.ReceiptNumber));
        Assert.Equal(("Latte", 2), (ticket.Ticket.Lines.Single().ProductName, ticket.Ticket.Lines.Single().Quantity));

        // 10 + 2x2 + 2x4 = 22; service 2.20; tax 10% of 24.20 = 2.42 -> 26.62
        var row = Assert.Single(await db.Orders.GetOpenAsync());
        Assert.Equal(26.62m, row.Total);

        var sale = await db.Sales.CompleteSaleAsync(cafe.Pay(second.Order, new PaymentInput(PaymentMethod.Cash, 30m)) with { ShiftId = shift.Id, ExpectedTotal = 26.62m });
        Assert.Equal((22m, 2.20m, 2.42m, 26.62m), (sale.Subtotal, sale.ServiceCharge, sale.TaxTotal, sale.Total));
        Assert.Equal((1, "Rami", 3, 3.38m), (sale.OrderNumber, sale.CallName, sale.Lines.Count, sale.ChangeGiven));
        Assert.Equal("no nuts", sale.Lines.Single(l => l.ProductId == crepe.Id).Note);
        Assert.Equal(3, (await db.GetItemAsync(soda.Id)).StockQuantity);

        Assert.Empty(await db.Orders.GetOpenAsync());
        var paid = (await db.Orders.GetAsync(second.Order.Id))!;
        Assert.Equal((OrderStatus.Paid, sale.Id), (paid.Status, paid.SaleId));
        // Both rounds' tickets belong to the receipt, and no new ones were made.
        Assert.Equal(2, (await db.Kitchen.GetForSaleAsync(sale.Id)).Count);
        Assert.Equal(2, (await db.Kitchen.GetAsync(DateTime.Today, DateTime.Today.AddDays(1))).Count);
    }

    [Fact]
    public async Task Items_keep_the_price_they_were_ordered_at_and_are_paid_even_when_sold_out_since()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, _, soda) = cafe;
        var order = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 1), new CheckoutLine(soda.Id, 5));

        await using (var ctx = await db.Factory.CreateDbContextAsync())
        {
            await ctx.Products.Where(p => p.Id == crepe.Id).ExecuteUpdateAsync(p => p.SetProperty(x => x.Price, 15m).SetProperty(x => x.SoldOut, true));
            await ctx.Products.Where(p => p.Id == soda.Id).ExecuteUpdateAsync(p => p.SetProperty(x => x.StockQuantity, 1));
        }

        var sale = await db.Sales.CompleteSaleAsync(cafe.Pay(order, new PaymentInput(PaymentMethod.Cash, 50m)));
        Assert.Equal(20m, sale.Subtotal); // 10 + 5x2
        Assert.Equal(-4, (await db.GetItemAsync(soda.Id)).StockQuantity);
        // Ordering it now is refused, as for any sale.
        await Assert.ThrowsAsync<BusinessRuleException>(() => cafe.OpenAsync(new CheckoutLine(crepe.Id, 1)));
    }

    [Fact]
    public async Task Stock_held_by_open_orders_isnt_promised_twice()
    {
        await using var cafe = await SetUpAsync();
        await cafe.OpenAsync(new CheckoutLine(cafe.Soda.Id, 4));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => cafe.OpenAsync(new CheckoutLine(cafe.Soda.Id, 2)));
        Assert.Contains("1 available", ex.Message);
        await cafe.OpenAsync(new CheckoutLine(cafe.Soda.Id, 1));
    }

    [Fact]
    public async Task A_till_with_an_older_copy_is_refused_and_an_order_is_paid_once()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, latte, _) = cafe;
        var shown = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 1)); // both tills show this

        var changed = (await db.Orders.SaveAsync(cafe.Round(shown, new CheckoutLine(latte.Id, 1)))).Order;
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Orders.SaveAsync(cafe.Round(shown, new CheckoutLine(latte.Id, 3))));
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Sales.CompleteSaleAsync(cafe.Pay(shown, new PaymentInput(PaymentMethod.Cash, 50m))));
        Assert.Equal(2, (await db.Orders.GetAsync(shown.Id))!.Lines.Count);

        // Two tills take its payment at the same moment.
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
        {
            try
            {
                await db.Sales.CompleteSaleAsync(cafe.Pay(changed, new PaymentInput(PaymentMethod.Cash, 50m)));
                return true;
            }
            catch (OrderChangedException)
            {
                return false;
            }
        }));
        Assert.Equal(1, results.Count(ok => ok));
        await using var ctx = await db.Factory.CreateDbContextAsync();
        Assert.Equal(1, await ctx.Sales.CountAsync());
    }

    [Fact]
    public async Task Order_numbers_are_shared_by_sales_and_open_orders()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, _, _) = cafe;
        CheckoutRequest Sale() => new()
        {
            UserId = db.Cashier.Id, Lines = [new CheckoutLine(crepe.Id, 1)], Payments = [new PaymentInput(PaymentMethod.Cash, 50m)],
        };
        Assert.Equal(1, (await db.Sales.CompleteSaleAsync(Sale())).OrderNumber);
        var order = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 1));
        Assert.Equal(2, order.OrderNumber);
        Assert.Equal(3, (await db.Sales.CompleteSaleAsync(Sale())).OrderNumber);

        // At the same moment at several tills: every number is given once.
        var numbers = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i => i % 2 == 0
            ? (await db.Sales.CompleteSaleAsync(Sale())).OrderNumber
            : (await cafe.OpenAsync(new CheckoutLine(crepe.Id, 1))).OrderNumber));
        Assert.Equal(Enumerable.Range(4, 6).Cast<int?>(), numbers.Order());
        Assert.Equal(2, (await db.Sales.CompleteSaleAsync(cafe.Pay(order, new PaymentInput(PaymentMethod.Cash, 50m)))).OrderNumber);
    }

    [Fact]
    public async Task Taking_off_a_sent_item_needs_a_manager_is_recorded_and_tells_the_station()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, latte, _) = cafe;
        var order = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 3), new CheckoutLine(latte.Id, 1));
        var line = order.Lines.Single(l => l.ProductId == crepe.Id);

        Task<OrderResult> Void(int quantity, string reason = "Burnt", int? manager = null) =>
            db.Orders.VoidItemAsync(order.Id, order.Version, line.Id, quantity, reason, db.Cashier.Id, manager);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Void(1));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Void(1, manager: db.Cashier.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Void(1, reason: " ", manager: db.Manager.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Void(4, manager: db.Manager.Id));

        var result = await Void(1, manager: db.Manager.Id);
        Assert.Equal(2, result.Order.Lines.Single(l => l.ProductId == crepe.Id).Quantity);
        var ticket = Assert.Single(await db.Kitchen.GetByIdsAsync(result.TicketIds));
        Assert.Equal(("Kitchen", TicketKind.Void, "Burnt", 1), (ticket.Station, ticket.Ticket.Kind, ticket.Ticket.VoidReason, ticket.Ticket.Lines.Single().Quantity));
        var text = string.Join("\n", KitchenTicketFormatter.Format(ticket.Ticket, ticket.Station, ticket.ReceiptNumber, 32, "en"));
        Assert.Contains("VOID", text);
        Assert.Contains("Burnt", text);

        await using var ctx = await db.Factory.CreateDbContextAsync();
        var record = await ctx.OrderVoids.SingleAsync();
        Assert.Equal(("Crepe", 1, 10m, db.Cashier.Id, db.Manager.Id), (record.ProductName, record.Quantity, record.UnitPrice, record.UserId, record.ApprovedByUserId));
    }

    [Fact]
    public async Task Cancelling_an_order_records_every_item_and_the_last_item_cant_be_taken_off_alone()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, latte, _) = cafe;
        var order = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 2), new CheckoutLine(latte.Id, 1));
        var single = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 1));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            db.Orders.VoidItemAsync(single.Id, single.Version, single.Lines[0].Id, 1, "Left", db.Manager.Id));

        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.CancelAsync(order.Id, order.Version, "Walked out", db.Cashier.Id));
        var result = await db.Orders.CancelAsync(order.Id, order.Version, "Walked out", db.Manager.Id);
        Assert.Equal((OrderStatus.Cancelled, "Walked out"), (result.Order.Status, result.Order.CancelReason));
        Assert.Equal(2, result.TicketIds.Count); // kitchen and bar
        Assert.DoesNotContain(await db.Orders.GetOpenAsync(), o => o.Order.Id == order.Id);
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Sales.CompleteSaleAsync(cafe.Pay(result.Order, new PaymentInput(PaymentMethod.Cash, 50m))));

        await using var ctx = await db.Factory.CreateDbContextAsync();
        Assert.Equal(3, await ctx.OrderVoids.Where(v => v.OrderId == order.Id).SumAsync(v => v.Quantity));
    }

    [Fact]
    public async Task A_bill_split_by_item_is_paid_in_two_receipts_that_add_up()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, latte, _) = cafe;
        var opened = await db.Orders.SaveAsync(cafe.Round(new CheckoutLine(crepe.Id, 2), new CheckoutLine(latte.Id, 2))
            with { CartDiscountType = DiscountType.Amount, CartDiscountValue = 2.50m });
        var order = opened.Order;
        var before = (await db.Orders.GetOpenAsync()).Single().Total;

        Task<Order> Split(params SplitItem[] items) => db.Orders.SplitAsync(order.Id, order.Version, items, db.Cashier.Id);
        var lattes = order.Lines.Single(l => l.ProductId == latte.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => Split());
        await Assert.ThrowsAsync<BusinessRuleException>(() => Split(new SplitItem(lattes.Id, 3)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => Split(order.Lines.Select(l => new SplitItem(l.Id, l.Quantity)).ToArray()));

        var bill = await Split(new SplitItem(lattes.Id, 2), new SplitItem(order.Lines.Single(l => l.ProductId == crepe.Id).Id, 1));
        Assert.Equal(("Rami (2)", (int?)null), (bill.Label, bill.OrderNumber));
        Assert.Equal([("Crepe", 1), ("Latte", 2)], bill.Lines.Select(l => (l.ProductName, l.Quantity)).Order());
        order = (await db.Orders.GetAsync(order.Id))!;
        Assert.Equal(("Crepe", 1), (order.Lines.Single().ProductName, order.Lines.Single().Quantity));
        Assert.Equal(2.50m, order.CartDiscountValue + bill.CartDiscountValue);
        Assert.InRange((await db.Orders.GetOpenAsync()).Sum(o => o.Total), before - 0.02m, before + 0.02m); // a cent of rounding on each

        // Each is paid on its own, by a cashier, though sharing the discount's cents moved its percentage a little.
        var one = await db.Sales.CompleteSaleAsync(cafe.Pay(order, new PaymentInput(PaymentMethod.Cash, 50m)));
        var two = await db.Sales.CompleteSaleAsync(cafe.Pay(bill, new PaymentInput(PaymentMethod.Cash, 50m)));
        Assert.NotEqual(one.ReceiptNumber, two.ReceiptNumber);
        Assert.Equal(28m, one.Subtotal + two.Subtotal);

        // A third bill from the second carries on the numbering of the first.
        var next = await cafe.OpenAsync(new CheckoutLine(crepe.Id, 3));
        var second = await db.Orders.SplitAsync(next.Id, next.Version, [new SplitItem(next.Lines[0].Id, 2)], db.Cashier.Id);
        var third = await db.Orders.SplitAsync(second.Id, second.Version, [new SplitItem(second.Lines[0].Id, 1)], db.Cashier.Id);
        Assert.Equal("Rami (3)", third.Label);
    }

    [Fact]
    public async Task A_discount_approved_on_an_order_stays_approved_but_a_bigger_one_asks_again()
    {
        await using var cafe = await SetUpAsync();
        var (db, crepe, latte, _) = cafe;
        var round = cafe.Round(new CheckoutLine(crepe.Id, 1)) with { CartDiscountType = DiscountType.Percent, CartDiscountValue = 30m };
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.SaveAsync(round));
        var order = (await db.Orders.SaveAsync(round with { ApprovedByUserId = db.Manager.Id })).Order;

        // The cashier goes on with it: another round, and the payment.
        var more = cafe.Round(order, new CheckoutLine(latte.Id, 1)) with { CartDiscountType = DiscountType.Percent, CartDiscountValue = 30m };
        order = (await db.Orders.SaveAsync(more)).Order;
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.SaveAsync(
            cafe.Round(order) with { CartDiscountType = DiscountType.Percent, CartDiscountValue = 50m }));
        var sale = await db.Sales.CompleteSaleAsync(cafe.Pay(order, new PaymentInput(PaymentMethod.Cash, 50m)));
        Assert.Equal(4.20m, sale.DiscountTotal);
    }

    [Fact]
    public async Task Open_orders_cant_be_switched_off_while_some_are_unpaid_and_off_means_no_new_ones()
    {
        await using var cafe = await SetUpAsync();
        var db = cafe.Db;
        var order = await cafe.OpenAsync(new CheckoutLine(cafe.Crepe.Id, 1));
        Task SwitchOff() => db.Features.SaveAsync(new FeatureChoices(Venue.Cafe, new Dictionary<Feature, bool?> { [Feature.OpenOrders] = false }), db.Admin.Id);
        Assert.Contains("still open", (await Assert.ThrowsAsync<BusinessRuleException>(SwitchOff)).Message);

        await db.Sales.CompleteSaleAsync(cafe.Pay(order, new PaymentInput(PaymentMethod.Cash, 50m)));
        await SwitchOff();
        await Assert.ThrowsAsync<BusinessRuleException>(() => cafe.OpenAsync(new CheckoutLine(cafe.Crepe.Id, 1)));
    }

    [Fact]
    public async Task Deleting_the_sale_of_an_order_takes_the_order_and_its_tickets_with_it()
    {
        await using var cafe = await SetUpAsync();
        var db = cafe.Db;
        var order = await cafe.OpenAsync(new CheckoutLine(cafe.Crepe.Id, 2), new CheckoutLine(cafe.Soda.Id, 1));
        order = (await db.Orders.VoidItemAsync(order.Id, order.Version, order.Lines[0].Id, 1, "Burnt", db.Manager.Id)).Order;
        var sale = await db.Sales.CompleteSaleAsync(cafe.Pay(order, new PaymentInput(PaymentMethod.Cash, 50m)));

        await db.Sales.DeleteSaleAsync(sale.Id, db.Manager.Id);
        await using var ctx = await db.Factory.CreateDbContextAsync();
        Assert.Equal((0, 0, 0), (await ctx.Sales.CountAsync(), await ctx.Orders.CountAsync(), await ctx.KitchenTickets.CountAsync()));
        Assert.Equal(5, (await db.GetItemAsync(cafe.Soda.Id)).StockQuantity);
    }

    [Fact]
    public async Task The_bill_shows_the_service_charge_and_says_it_is_not_a_receipt()
    {
        await using var cafe = await SetUpAsync();
        var db = cafe.Db;
        var order = await cafe.OpenAsync(new CheckoutLine(cafe.Crepe.Id, 1));
        await db.Orders.MarkBillPrintedAsync(order.Id);
        var listed = Assert.Single(await db.Orders.GetOpenAsync()).Order;
        Assert.NotNull(listed.BillPrintedAt);
        Assert.Equal(order.Version, listed.Version); // printing it doesn't put other tills behind

        var text = ReceiptFormatter.FormatText(new ReceiptDocument
        {
            Title = "Bill", Notice = Loc.T("Receipt.NotAReceipt"), StoreName = "Cafe", Number = "", OrderName = order.Label, Date = DateTime.Now, Cashier = "Casey",
            Subtotal = 10m, ServiceCharge = 1m, ServiceChargePercent = 10m, Tax = 1.10m, TaxRate = 10m, Total = 12.10m,
        });
        foreach (var part in new[] { "Not a receipt", "Rami", "Service 10%", "$12.10" }) Assert.Contains(part, text);
        Assert.DoesNotContain("No:", text);

        // Adding to it makes the printed bill out of date.
        await db.Orders.SaveAsync(cafe.Round(order, new CheckoutLine(cafe.Latte.Id, 1)));
        Assert.Null(Assert.Single(await db.Orders.GetOpenAsync()).Order.BillPrintedAt);
    }
}

/// <summary>The service charge on eat-in sales, what refunds give back of it, tips on cards, and bills split evenly.</summary>
public class ServiceTipsAndSplitTests
{
    private static async Task<(TestDatabase Db, Product Item)> SetUpAsync(Action<StoreSettings>? configure = null)
    {
        var db = await TestDatabase.CreateAsync(s =>
        {
            s.ServiceChargePercent = 10m;
            s.LbpEnabled = false;
            configure?.Invoke(s);
        });
        await db.Features.SaveAsync(new FeatureChoices(Venue.Restaurant, new Dictionary<Feature, bool?>()), db.Admin.Id);
        var category = await db.Categories.SaveAsync(new Category { Name = "Menu" });
        return (db, await db.Products.SaveAsync(new Product { Name = "Burger", CategoryId = category.Id, Price = 10m, Cost = 3m }, db.Admin.Id));
    }

    private static CheckoutRequest Sale(TestDatabase db, Product item, int quantity, params PaymentInput[] payments) => new()
    {
        UserId = db.Cashier.Id, Lines = [new CheckoutLine(item.Id, quantity)], Payments = payments, ExchangeRate = 89_500m,
    };

    [Theory]
    [InlineData(false, 33.33, 3.33, 3.66, 40.32)] // tax added: 3.33 on the items + 0.33 on the charge
    [InlineData(true, 33.33, 3.33, 3.33, 36.66)]  // prices include it, and so does the charge
    public void The_service_charge_is_taxed_like_the_items(bool pricesIncludeTax, decimal price, decimal service, decimal tax, decimal total)
    {
        var totals = CartCalculator.Calculate([new CartLineInput(price, 1)], DiscountType.None, 0, 10m, pricesIncludeTax, 10m);
        Assert.Equal((service, tax, total), (totals.ServiceCharge, totals.TaxTotal, totals.Total));
        Assert.Equal(0m, CartCalculator.Calculate([new CartLineInput(price, 1)], DiscountType.None, 0, 10m, pricesIncludeTax).ServiceCharge);
    }

    [Fact]
    public async Task It_is_for_eating_in_only_and_comes_off_with_a_manager()
    {
        var (db, item) = await SetUpAsync();
        await using var _ = db;
        var cash = new PaymentInput(PaymentMethod.Cash, 50m);

        Assert.Equal((1m, 12.10m), Charge(await db.Sales.CompleteSaleAsync(Sale(db, item, 1, cash))));
        Assert.Equal((0m, 11m), Charge(await db.Sales.CompleteSaleAsync(Sale(db, item, 1, cash) with { OrderType = OrderType.Takeaway })));
        Assert.Equal((0m, 11m), Charge(await db.Sales.CompleteSaleAsync(
            Sale(db, item, 1, cash) with { Channel = SalesChannel.WhatsApp, CustomerId = await db.ShopperIdAsync() })));

        var without = Sale(db, item, 1, cash) with { RemoveServiceCharge = true };
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Sales.CompleteSaleAsync(without));
        var sale = await db.Sales.CompleteSaleAsync(without with { ServiceChargeApprovedByUserId = db.Manager.Id });
        Assert.Equal((0m, 11m), Charge(sale));
        Assert.Equal(db.Manager.Id, sale.ServiceChargeRemovedByUserId);

        await db.Features.SaveAsync(new FeatureChoices(Venue.Restaurant, new Dictionary<Feature, bool?> { [Feature.ServiceCharge] = false }), db.Admin.Id);
        Assert.Equal((0m, 11m), Charge(await db.Sales.CompleteSaleAsync(Sale(db, item, 1, cash))));

        static (decimal, decimal) Charge(Sale s) => (s.ServiceCharge, s.Total);
    }

    [Fact]
    public async Task A_total_that_isnt_the_one_shown_is_refused()
    {
        var (db, item) = await SetUpAsync();
        await using var _ = db;
        var request = Sale(db, item, 1, new PaymentInput(PaymentMethod.Cash, 50m));
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Sales.CompleteSaleAsync(request with { ExpectedTotal = 11m }));
        await db.Sales.CompleteSaleAsync(request with { ExpectedTotal = 12.10m });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refunds_give_back_the_items_share_of_the_service_charge_to_the_cent(bool pricesIncludeTax)
    {
        var (db, item) = await SetUpAsync(s => { s.PricesIncludeTax = pricesIncludeTax; s.TaxRate = 11m; });
        await using var _ = db;
        var shift = await db.OpenShiftAsync();
        var sale = await db.Sales.CompleteSaleAsync(Sale(db, item, 3, new PaymentInput(PaymentMethod.Cash, 50m)) with { ShiftId = shift.Id });

        decimal refunded = 0, tax = 0, service = 0;
        for (var i = 0; i < 3; i++)
        {
            var plan = await db.Returns.PlanAsync(sale.Id, [new ReturnLineRequest(sale.Lines[0].Id, 1)], RefundDestination.OriginalPayment);
            var ret = await db.Returns.ProcessReturnAsync(new ReturnRequest
            {
                SaleId = sale.Id, UserId = db.Manager.Id, ShiftId = shift.Id, Lines = [new ReturnLineRequest(sale.Lines[0].Id, 1)],
            });
            Assert.Equal((plan.Total, plan.ServiceCharge), (ret.TotalRefund, ret.ServiceChargeRefund));
            refunded += ret.TotalRefund;
            tax += ret.TaxRefund;
            service += ret.ServiceChargeRefund;
        }
        Assert.Equal((sale.Total, sale.TaxTotal, sale.ServiceChargePaid), (refunded, tax, service));
        Assert.Equal(shift.OpeningFloat, (await db.Shifts.GetSummaryAsync(shift.Id)).ExpectedCash);
    }

    [Fact]
    public async Task Card_tips_arent_sales_and_are_paid_out_when_the_shift_closes()
    {
        var (db, item) = await SetUpAsync();
        await using var _ = db;
        var shift = await db.OpenShiftAsync(openingFloat: 100m);

        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            db.Sales.CompleteSaleAsync(Sale(db, item, 1, new PaymentInput(PaymentMethod.Cash, 50m, Tip: 2m))));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            db.Sales.CompleteSaleAsync(Sale(db, item, 1, new PaymentInput(PaymentMethod.Card, 12.10m, Tip: -1m))));
        var sale = await db.Sales.CompleteSaleAsync(Sale(db, item, 1, new PaymentInput(PaymentMethod.Card, 12.10m, "A1", 2.50m)) with { ShiftId = shift.Id });
        Assert.Equal((12.10m, 2.50m), (sale.Total, sale.TipTotal));

        // A voided sale's tip was never earned.
        var voided = await db.Sales.CompleteSaleAsync(Sale(db, item, 1, new PaymentInput(PaymentMethod.Card, 12.10m, Tip: 9m)) with { ShiftId = shift.Id });
        await db.Sales.VoidSaleAsync(voided.Id, db.Manager.Id, "Mistake");

        var open = await db.Shifts.GetSummaryAsync(shift.Id);
        Assert.Equal((12.10m, 2.50m, 2.50m, 100m, 97.50m), (open.TotalSales, open.CardTips, open.TipsToPayOut, open.ExpectedCash, open.ExpectedAtCount));

        var closed = await db.Shifts.CloseShiftAsync(shift.Id, 97.50m, null);
        Assert.Equal((97.50m, 0m, 2.50m, 0m), (closed.ExpectedCash, closed.Variance, closed.TipsPaidOut, closed.TipsOwed));
        var movement = Assert.Single(closed.CashMovements);
        Assert.Equal((CashMovementType.PayOut, 2.50m, true), (movement.Type, movement.Amount, movement.IsTipPayout));

        var report = await db.Reports.GetSalesReportAsync(DateTime.Today, DateTime.Today.AddDays(1));
        Assert.Equal((12.10m, 1m, 2.50m), (report.TotalSales, report.ServiceCharges, report.CardTips));
    }

    [Fact]
    public async Task Tips_the_drawer_cant_cover_are_reported_as_still_owed()
    {
        var (db, item) = await SetUpAsync();
        await using var _ = db;
        var shift = await db.OpenShiftAsync(openingFloat: 5m);
        await db.Sales.CompleteSaleAsync(Sale(db, item, 2, new PaymentInput(PaymentMethod.Card, 24.20m, Tip: 8m)) with { ShiftId = shift.Id });

        var closed = await db.Shifts.CloseShiftAsync(shift.Id, 0m, null);
        Assert.Equal((0m, 5m, 3m), (closed.ExpectedCash, closed.TipsPaidOut, closed.TipsOwed));
    }

    [Fact]
    public async Task The_z_report_keeps_how_many_orders_were_open_at_closing()
    {
        var (db, item) = await SetUpAsync();
        await using var _ = db;
        var shift = await db.OpenShiftAsync();
        var order = (await db.Orders.SaveAsync(new OrderRound { UserId = db.Cashier.Id, Label = "Table by the door", NewLines = [new CheckoutLine(item.Id, 1)] })).Order;
        Assert.Equal(1, (await db.Shifts.CloseShiftAsync(shift.Id, 100m, null)).OpenOrders);

        // Paid in the next shift; the old report still says one was open.
        var next = await db.OpenShiftAsync();
        await db.Sales.CompleteSaleAsync(new CheckoutRequest
        {
            UserId = db.Cashier.Id, ShiftId = next.Id, OrderId = order.Id, OrderVersion = order.Version, Lines = [], Payments = [new PaymentInput(PaymentMethod.Cash, 50m)],
        });
        Assert.Equal((1, 0), ((await db.Shifts.GetSummaryAsync(shift.Id)).OpenOrders, (await db.Shifts.GetSummaryAsync(next.Id)).OpenOrders));
    }

    [Theory]
    [InlineData(10, 3, new[] { 3.34, 3.33, 3.33 })]
    [InlineData(12.10, 2, new[] { 6.05, 6.05 })]
    [InlineData(0.05, 3, new[] { 0.02, 0.02, 0.01 })]
    public void Equal_parts_always_add_up(double total, int people, double[] parts) =>
        Assert.Equal(parts.Select(p => (decimal)p), OrderPricing.SplitEvenly((decimal)total, people));

    [Fact]
    public async Task A_bill_split_evenly_is_one_receipt_with_each_persons_payment_and_change()
    {
        // Pounds on: each person's change is rounded to a note on its own, and the drawer records what really went out.
        var (db, item) = await SetUpAsync(s => { s.LbpEnabled = true; s.LbpRate = 89_500m; s.LbpRounding = 1_000; });
        await using var _ = db;
        await db.Settings.SetExchangeRateAsync(89_500m, db.Admin.Id);
        var shift = await db.OpenShiftAsync();
        var parts = OrderPricing.SplitEvenly(24.20m, 3); // 8.07, 8.07, 8.06
        CheckoutRequest Request(params PaymentPart[] paid) => Sale(db, item, 2) with { ShiftId = shift.Id, Parts = paid };

        PaymentPart Cash(decimal due) => new(due, [new PaymentInput(PaymentMethod.Cash, 10m)]) { ChangeIn = ChangeCurrency.Mixed };
        var card = new PaymentPart(parts[1], [new PaymentInput(PaymentMethod.Card, parts[1], Tip: 1m)]);
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Sales.CompleteSaleAsync(Request(Cash(parts[0]), card))); // one part missing
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Sales.CompleteSaleAsync(
            Request(Cash(parts[0]), card, new PaymentPart(parts[2], [new PaymentInput(PaymentMethod.Cash, 5m)])))); // the last one is short

        var sale = await db.Sales.CompleteSaleAsync(Request(Cash(parts[0]), card, Cash(parts[2])));
        // 1.93 back = $1 + 83,235 -> 83,000; 1.94 back = $1 + 84,130 -> 84,000
        Assert.Equal((20m, 2m, 167_000m), (sale.CashTendered, sale.ChangeGiven, sale.ChangeGivenLbp));
        Assert.Equal((24.20m, 1m), (sale.Payments.Sum(p => p.Amount), sale.TipTotal));
        Assert.Equal(parts[1], sale.Payments.Single(p => p.Method == PaymentMethod.Card).Amount);
        var summary = await db.Shifts.GetSummaryAsync(shift.Id);
        Assert.Equal((118m, -167_000m), (summary.ExpectedCash, summary.ExpectedCashLbp));
    }

    [Fact]
    public async Task Store_credit_is_spent_once_over_all_the_parts()
    {
        var (db, item) = await SetUpAsync();
        await using var _ = db;
        var customer = await db.Customers.SaveAsync(new Customer { FirstName = "Nour", Phone = "71000000" });
        await using (var ctx = await db.Factory.CreateDbContextAsync())
            await ctx.Customers.ExecuteUpdateAsync(c => c.SetProperty(x => x.StoreCredit, 10m));
        PaymentPart Credit() => new(6.05m, [new PaymentInput(PaymentMethod.StoreCredit, 6.05m)]);
        var request = Sale(db, item, 1) with { CustomerId = customer.Id };

        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Sales.CompleteSaleAsync(request with { Parts = [Credit(), Credit()] }));
        await db.Sales.CompleteSaleAsync(request with { Parts = [Credit(), new PaymentPart(6.05m, [new PaymentInput(PaymentMethod.Cash, 6.05m)])] });
        Assert.Equal(3.95m, (await db.GetCustomerAsync(customer.Id)).StoreCredit);
    }
}
