using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Pricing;
using UniPos.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Tests;

/// <summary>A store that types its prices in pounds: selling, refunding, and what a new rate or the other currency does to the prices.</summary>
public class LbpPriceTests
{
    private const decimal Rate = 89_500m, NewRate = 92_300m;
    private static readonly MoneyUnit Pounds = new(Rate);

    private sealed record Shop(TestDatabase Db, Product Crepe, Modifier Nutella, Shift Shift) : IAsyncDisposable
    {
        public CheckoutRequest Sell(int quantity, params PaymentInput[] payments) => new()
        {
            UserId = Db.Cashier.Id, ShiftId = Shift.Id, Lines = [new CheckoutLine(Crepe.Id, quantity)], Payments = payments, ExchangeRate = Rate,
        };

        public async Task<decimal> PriceAsync() => (await Db.Settings.GetAsync()).PriceUnit.ToLbp((await Db.GetItemAsync(Crepe.Id)).Price);

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    /// <summary>No tax, so what is typed is what is paid: a crepe at 100,000 LBP, Nutella 45,000 more.</summary>
    private static async Task<Shop> SetUpAsync(Action<StoreSettings>? configure = null)
    {
        var db = await TestDatabase.CreateAsync(s =>
        {
            s.TaxRate = 0m;
            (s.PriceCurrency, s.DisplayCurrency) = (PriceCurrency.Lbp, PriceCurrency.Lbp);
            configure?.Invoke(s);
        });
        await db.Features.SaveAsync(new FeatureChoices(Venue.Cafe, new Dictionary<Feature, bool?>()), db.Admin.Id);
        var group = await db.Modifiers.SaveGroupAsync(new ModifierGroup
        {
            Name = "Extras", MaxChoices = 0, Options = [new Modifier { Name = "Nutella", Price = Pounds.FromLbp(45_000) }],
        });
        var category = await db.Categories.SaveAsync(new Category { Name = "Menu" });
        var crepe = await db.Products.SaveAsync(new Product
        {
            Name = "Crepe", CategoryId = category.Id, Price = Pounds.FromLbp(100_000), TakeawayPrice = Pounds.FromLbp(95_000), Cost = 0.40m,
            ModifierGroups = [new ProductModifierGroup { ModifierGroupId = group.Id }],
        }, db.Admin.Id);
        return new Shop(db, crepe, group.Options.Single(), await db.OpenShiftAsync());
    }

    [Fact]
    public async Task Three_crepes_at_100_000_are_paid_with_300_000()
    {
        await using var shop = await SetUpAsync();
        var sale = await shop.Db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.CashLbp, 300_000m)));

        Assert.Equal((PriceCurrency.Lbp, 300_000m, 300_000m, 0m), (sale.PriceCurrency, sale.PriceUnit.ToLbp(sale.Total), sale.CashTenderedLbp, sale.ChangeGivenLbp));
        Assert.Equal(300_000m, (await shop.Db.Shifts.GetSummaryAsync(shop.Shift.Id)).ExpectedCashLbp);

        await Assert.ThrowsAsync<BusinessRuleException>(() => shop.Db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.CashLbp, 299_000m))));
    }

    [Fact]
    public async Task It_can_be_paid_by_card_in_dollars_or_with_both()
    {
        await using var shop = await SetUpAsync();
        var db = shop.Db;
        var total = Pounds.FromLbp(300_000);

        var card = await db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.Card, total)));
        Assert.Equal(total, Assert.Single(card.Payments).Amount);

        var cents = await db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.Cash, 3.35m)));
        Assert.Equal((3.35m, 0m, 0m), (cents.CashTendered, cents.ChangeGiven, cents.ChangeGivenLbp));
        Assert.Equal(PaymentMethod.Cash, Assert.Single(cents.Payments).Method);

        var both = await db.Sales.CompleteSaleAsync(shop.Sell(3,
            new PaymentInput(PaymentMethod.Card, Pounds.FromLbp(120_000)), new PaymentInput(PaymentMethod.CashLbp, 200_000m)) with { ChangeIn = ChangeCurrency.Lbp });
        Assert.Equal(20_000m, both.ChangeGivenLbp);
        Assert.Equal(300_000m, both.Payments.Sum(p => Pounds.ToLbp(p.Amount)));

        // The drawer is counted in real notes: dollars to the cent.
        var summary = await db.Shifts.GetSummaryAsync(shop.Shift.Id);
        Assert.Equal((103.35m, 180_000m), (summary.ExpectedCash, summary.ExpectedCashLbp));
    }

    [Fact]
    public async Task A_new_rate_leaves_the_pounds_alone()
    {
        await using var shop = await SetUpAsync();
        var db = shop.Db;
        var happyHour = await db.TimeRules.SaveAsync(new TimeRule
        {
            Name = "Evening", Kind = TimeRuleKind.FixedPrice, Value = Pounds.FromLbp(80_000), Days = WeekDays.All, IsActive = true,
            Targets = [new TimeRuleTarget { ProductId = shop.Crepe.Id }],
        });
        for (var i = 0; i < 5; i++) await db.Settings.SetExchangeRateAsync(i % 2 == 0 ? NewRate : Rate, db.Manager.Id);

        var unit = new MoneyUnit(NewRate);
        var crepe = (await db.Products.GetAsync(shop.Crepe.Id))!;
        Assert.Equal((100_000m, 95_000m), (unit.ToLbp(crepe.Price), unit.ToLbp(crepe.TakeawayPrice!.Value)));
        Assert.Equal(0.40m, crepe.Cost); // a cost is in dollars
        Assert.Equal(45_000m, unit.ToLbp((await db.Modifiers.GetGroupsAsync()).Single().Options.Single().Price));
        Assert.Equal(80_000m, unit.ToLbp((await db.TimeRules.GetAllAsync()).Single(r => r.Id == happyHour.Id).Value));

        // The price on the till's screen was at the old rate: it has to look again, also when paid in dollars.
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Sales.CompleteSaleAsync(shop.Sell(1, new PaymentInput(PaymentMethod.Cash, 10m))));
    }

    [Fact]
    public async Task An_open_order_keeps_its_pounds_when_the_rate_changes_and_the_till_reads_it_again()
    {
        await using var shop = await SetUpAsync();
        var db = shop.Db;
        var order = (await db.Orders.SaveAsync(new OrderRound
        {
            UserId = db.Cashier.Id, Label = "Rami", CartDiscountType = DiscountType.Amount, CartDiscountValue = Pounds.FromLbp(5_000),
            NewLines = [new CheckoutLine(shop.Crepe.Id, 2, Options: [shop.Nutella.Id])],
        })).Order;
        await db.Settings.SetExchangeRateAsync(NewRate, db.Manager.Id);

        CheckoutRequest Pay(int version) => new()
        {
            UserId = db.Cashier.Id, ShiftId = shop.Shift.Id, OrderId = order.Id, OrderVersion = version, Lines = [],
            Payments = [new PaymentInput(PaymentMethod.CashLbp, 285_000m)], ExchangeRate = NewRate,
        };
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Sales.CompleteSaleAsync(Pay(order.Version)));
        var sale = await db.Sales.CompleteSaleAsync(Pay((await db.Orders.GetAsync(order.Id))!.Version));
        Assert.Equal((285_000m, 0m), (new MoneyUnit(NewRate).ToLbp(sale.Total), sale.ChangeGivenLbp)); // 2 x 145,000 - 5,000
    }

    [Fact]
    public async Task A_refund_gives_back_the_pounds_that_were_paid_even_at_a_new_rate()
    {
        await using var shop = await SetUpAsync();
        var db = shop.Db;
        var sale = await db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.CashLbp, 300_000m)));
        await db.Settings.SetExchangeRateAsync(NewRate, db.Manager.Id);

        for (var i = 1; i <= 3; i++)
        {
            var ret = await db.Returns.ProcessReturnAsync(new ReturnRequest
            {
                SaleId = sale.Id, UserId = db.Cashier.Id, ShiftId = shop.Shift.Id, ExchangeRate = NewRate,
                Lines = [new ReturnLineRequest(sale.Lines.Single().Id, 1)],
            });
            Assert.Equal((100_000m, Rate), (Assert.Single(ret.Refunds).AmountLbp, ret.ExchangeRate));
        }
        Assert.Equal(0m, (await db.Shifts.GetSummaryAsync(shop.Shift.Id)).ExpectedCashLbp);
        var after = (await db.Sales.SearchAsync(DateTime.Today, DateTime.Today.AddDays(1))).Single();
        Assert.Equal(0m, Money.Round(after.NetTotal));
    }

    [Fact]
    public async Task Store_credit_from_a_refund_buys_the_same_again()
    {
        await using var shop = await SetUpAsync();
        var db = shop.Db;
        var customer = await db.Customers.SaveAsync(new Customer { FirstName = "Rana", LastName = "K", Phone = "71000000" });
        var sale = await db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.CashLbp, 300_000m)) with { CustomerId = customer.Id });
        await db.Returns.ProcessReturnAsync(new ReturnRequest
        {
            SaleId = sale.Id, UserId = db.Cashier.Id, ShiftId = shop.Shift.Id, RefundTo = RefundDestination.StoreCredit, ExchangeRate = Rate,
            Lines = [new ReturnLineRequest(sale.Lines.Single().Id, 3)],
        });
        var credit = (await db.GetCustomerAsync(customer.Id)).StoreCredit;
        Assert.Equal(300_000m, Pounds.ToLbp(credit));

        await db.Sales.CompleteSaleAsync(shop.Sell(3, new PaymentInput(PaymentMethod.StoreCredit, Pounds.FromLbp(300_000))) with { CustomerId = customer.Id });
        Assert.Equal(0m, (await db.GetCustomerAsync(customer.Id)).StoreCredit);
    }

    [Fact]
    public async Task A_delivery_in_pounds_is_settled_to_nothing_owed()
    {
        await using var shop = await SetUpAsync();
        var db = shop.Db;
        await db.Features.SaveAsync(new FeatureChoices(Venue.Cafe, new Dictionary<Feature, bool?> { [Feature.Delivery] = true }), db.Admin.Id);
        var fee = Pounds.FromLbp(150_000);
        var sale = await db.Sales.CompleteSaleAsync(shop.Sell(1, new PaymentInput(PaymentMethod.Delivery, Pounds.FromLbp(250_000))) with
        {
            Channel = SalesChannel.WhatsApp, CustomerId = await db.ShopperIdAsync(), DeliveryFee = fee, Courier = "Toters",
        });
        Assert.Equal((250_000m, 150_000m), (Pounds.ToLbp(sale.Total), Pounds.ToLbp(sale.DeliveryFee)));
        var settled = await db.Deliveries.SettleAsync(new SettleDeliveriesRequest
        {
            SaleIds = [sale.Id], UserId = db.Cashier.Id, ShiftId = shop.Shift.Id, Method = SettlementMethod.CashLbp, ExchangeRate = Rate,
        });
        Assert.Equal((250_000m, 0m), (settled.ReceivedLbp, settled.Difference));
    }

    [Fact]
    public async Task Choosing_pounds_turns_the_menu_into_round_pounds_and_dollars_back_into_cents()
    {
        await using var shop = await SetUpAsync(s => (s.PriceCurrency, s.DisplayCurrency) = (PriceCurrency.Usd, PriceCurrency.Usd));
        var db = shop.Db;
        var crepe = await db.GetItemAsync(shop.Crepe.Id);
        Assert.Equal(1.12m, crepe.Price); // dollars, to the cent

        async Task ChooseAsync(Action<StoreSettings> change)
        {
            var settings = (await db.Settings.GetAsync()).Clone();
            change(settings);
            await db.Settings.SaveAsync(settings);
        }
        await ChooseAsync(s => s.DisplayCurrency = PriceCurrency.Lbp);
        Assert.Equal(1.12m, (await db.GetItemAsync(shop.Crepe.Id)).Price); // showing pounds changes no price

        await ChooseAsync(s => s.PriceCurrency = PriceCurrency.Lbp);
        Assert.Equal(100_000m, await shop.PriceAsync()); // 100,240 to the nearest 1,000
        Assert.Equal(0.40m, (await db.GetItemAsync(shop.Crepe.Id)).Cost);

        await ChooseAsync(s => s.LbpEnabled = false); // pounds off: dollars again, typed and shown
        var off = await db.Settings.GetAsync();
        Assert.Equal((PriceCurrency.Usd, PriceCurrency.Usd, 1.12m), (off.PriceCurrency, off.DisplayCurrency, (await db.GetItemAsync(shop.Crepe.Id)).Price));
    }

    [Fact]
    public async Task Another_till_picks_up_the_currencies()
    {
        await using var shop = await SetUpAsync();
        var other = new SettingsService(shop.Db.Factory);
        await other.GetAsync();
        var changes = 0;
        other.SettingsChanged += (_, _) => changes++;

        var settings = (await shop.Db.Settings.GetAsync()).Clone();
        settings.DisplayCurrency = PriceCurrency.Usd;
        await shop.Db.Settings.SaveAsync(settings);

        Assert.True(await other.RefreshCurrencyAsync());
        Assert.False(await other.RefreshCurrencyAsync());
        Assert.Equal((PriceCurrency.Usd, 1), (other.Current.DisplayCurrency, changes));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Service_tax_discount_and_a_split_bill_work_in_pounds(bool pricesIncludeTax)
    {
        await using var shop = await SetUpAsync(s => (s.TaxRate, s.PricesIncludeTax, s.ServiceChargePercent) = (11m, pricesIncludeTax, 10m));
        var db = shop.Db;
        var order = (await db.Orders.SaveAsync(new OrderRound
        {
            UserId = db.Cashier.Id, Label = "Table", CartDiscountType = DiscountType.Percent, CartDiscountValue = 7m,
            NewLines = [new CheckoutLine(shop.Crepe.Id, 2, Options: [shop.Nutella.Id]), new CheckoutLine(shop.Crepe.Id, 1)],
        })).Order;
        var total = (await db.Orders.GetOpenAsync()).Single().Total;
        Assert.Equal(total, Pounds.Round(total));

        var parts = OrderPricing.SplitEvenly(total, 3, Pounds, 1_000)
            .Select(p => new PaymentPart(p, [new PaymentInput(PaymentMethod.CashLbp, Lbp.ToPay(p, Rate, 1_000))]) { ChangeIn = ChangeCurrency.Lbp }).ToList();
        var sale = await db.Sales.CompleteSaleAsync(new CheckoutRequest
        {
            UserId = db.Cashier.Id, ShiftId = shop.Shift.Id, OrderId = order.Id, OrderVersion = order.Version, Lines = [], Payments = [],
            Parts = parts, ExpectedTotal = total, ExchangeRate = Rate,
        });
        Assert.InRange(sale.CashTenderedLbp - sale.ChangeGivenLbp - Pounds.ToLbp(sale.Total), 0m, 999m); // never more than one note too much

        var all = await db.Returns.ProcessReturnAsync(new ReturnRequest
        {
            SaleId = sale.Id, UserId = db.Cashier.Id, ShiftId = shop.Shift.Id, ExchangeRate = Rate,
            Lines = sale.Lines.Select(l => new ReturnLineRequest(l.Id, l.Quantity)).ToList(),
        });
        Assert.Equal(Pounds.ToLbp(sale.Total), Pounds.ToLbp(all.TotalRefund));
        Assert.Equal(Pounds.ToLbp(sale.TaxTotal), Pounds.ToLbp(all.TaxRefund));
    }
}
