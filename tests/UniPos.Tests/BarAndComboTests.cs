using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Tests;

/// <summary>Happy hours, order type prices, combos, the age check and tabs, sold and kept open against a real database.</summary>
public class BarAndComboTests
{
    /// <summary>
    /// A bar (no tax, no service charge): beer ($5, for adults, counted in stock) and a cocktail ($10, made at the bar), fries
    /// and a burger from the kitchen with a "Remove" option, and a combo of a burger or fries with a drink.
    /// </summary>
    private sealed record Pub(TestDatabase Db, Category Drinks, Product Beer, Product Cocktail, Product Burger, Product Fries, Product Combo, int NoOnions) : IAsyncDisposable
    {
        public int Choice(Product product) => Combo.ComboParts.SelectMany(p => p.Choices).First(c => c.ProductId == product.Id).Id;

        public CheckoutLine ComboLine(int quantity = 1, bool noOnions = false, Product? drink = null) =>
            new(Combo.Id, quantity, Combo: [new ComboPick(Choice(Burger), noOnions ? [NoOnions] : []), new ComboPick(Choice(drink ?? Cocktail), [])]);

        public CheckoutRequest Sale(params CheckoutLine[] lines) => new()
        {
            UserId = Db.Cashier.Id, Lines = lines, Payments = [new PaymentInput(PaymentMethod.Cash, 500m)], AgeChecked = true,
        };

        public async Task<OrderResult> TabAsync(string name, params CheckoutLine[] lines) =>
            await Db.Orders.SaveAsync(new OrderRound { UserId = Db.Cashier.Id, Label = name, NewLines = lines, AgeChecked = true });

        public CheckoutRequest Pay(Order order) => new()
        {
            UserId = Db.Cashier.Id, OrderId = order.Id, OrderVersion = order.Version, Lines = [], Payments = [new PaymentInput(PaymentMethod.Cash, 500m)],
        };

        /// <summary>A rule that runs now, and until well after the test.</summary>
        public Task<TimeRule> RuleAsync(TimeRuleKind kind, decimal value, params Product[] products) => RuleAsync(kind, value, -60, 120, products);

        /// <summary>A rule from and until so many minutes from now.</summary>
        public Task<TimeRule> RuleAsync(TimeRuleKind kind, decimal value, int from, int until, params Product[] products)
        {
            int Minute(int offset) => (int)DateTime.Now.AddMinutes(offset).TimeOfDay.TotalMinutes;
            return Db.TimeRules.SaveAsync(new TimeRule
            {
                Name = "Happy hour", Kind = kind, Value = value, StartMinute = Minute(from), EndMinute = Minute(until),
                Targets = products.Length == 0 ? [new TimeRuleTarget { CategoryId = Drinks.Id }] : products.Select(p => new TimeRuleTarget { ProductId = p.Id }).ToList(),
            });
        }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static async Task<Pub> SetUpAsync(params Feature[] off)
    {
        var db = await TestDatabase.CreateAsync(s =>
        {
            s.TaxRate = 0;
            s.LbpEnabled = false;
        });
        Feature[] on = [Feature.HappyHour, Feature.OrderTypePrices, Feature.Combos, Feature.AgeCheck, Feature.Tables, Feature.Takeaway];
        await db.Features.SaveAsync(new FeatureChoices(Venue.Bar, on.ToDictionary(f => f, f => (bool?)!off.Contains(f))), db.Admin.Id);
        var kitchen = await db.Kitchen.SaveStationAsync(new Station { Name = "Kitchen" });
        var bar = await db.Kitchen.SaveStationAsync(new Station { Name = "Bar" });
        var drinks = await db.Categories.SaveAsync(new Category { Name = "Drinks" });
        var food = await db.Categories.SaveAsync(new Category { Name = "Food" });
        var remove = await db.Modifiers.SaveGroupAsync(new ModifierGroup { Name = "Remove", MaxChoices = 0, Options = [new Modifier { Name = "No onions" }] });

        Task<Product> Add(Product p) => db.Products.SaveAsync(p, db.Admin.Id);
        var beer = await Add(new Product { Name = "Beer", CategoryId = drinks.Id, Price = 5m, Cost = 2m, TrackStock = true, StockQuantity = 10, AgeRestricted = true });
        var cocktail = await Add(new Product { Name = "Mojito", CategoryId = drinks.Id, Price = 10m, Cost = 3m, StationId = bar.Id });
        var burger = await Add(new Product { Name = "Burger", CategoryId = food.Id, Price = 9m, Cost = 4m, StationId = kitchen.Id, ModifierGroups = [new ProductModifierGroup { ModifierGroupId = remove.Id }] });
        var fries = await Add(new Product { Name = "Fries", CategoryId = food.Id, Price = 4m, Cost = 1m, StationId = kitchen.Id });
        var combo = await Add(new Product
        {
            Name = "Night combo", CategoryId = drinks.Id, Price = 12m, Cost = 99m, IsCombo = true, StationId = bar.Id,
            ComboParts =
            [
                new ComboPart { Name = "Main", Choices = [new ComboChoice { ProductId = burger.Id }, new ComboChoice { ProductId = fries.Id }] },
                new ComboPart { Name = "Drink", Choices = [new ComboChoice { ProductId = beer.Id }, new ComboChoice { ProductId = cocktail.Id, ExtraPrice = 2m }] },
            ],
        });
        return new Pub(db, drinks, beer, cocktail, burger, fries, combo, remove.Options[0].Id);
    }

    // ---- Happy hour ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_happy_hour_price_is_charged_without_a_manager_and_kept_with_the_normal_price()
    {
        await using var pub = await SetUpAsync();
        await pub.RuleAsync(TimeRuleKind.PercentOff, 50m); // far over the cashier's 10%

        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 2), new CheckoutLine(pub.Fries.Id, 1)) with { ExpectedTotal = 9m });
        var beer = sale.Lines.Single(l => l.ProductId == pub.Beer.Id);
        Assert.Equal((2.50m, 5m, "Happy hour", null), (beer.UnitPrice, beer.RegularPrice, beer.PriceRuleName, beer.ListPrice));
        Assert.Null(sale.Lines.Single(l => l.ProductId == pub.Fries.Id).RegularPrice);
        Assert.Equal(0m, sale.DiscountTotal);

        // The cashier's own discount on top still has its limit, counted from the happy hour's price.
        var tooMuch = pub.Sale(new CheckoutLine(pub.Cocktail.Id, 1, DiscountType.Percent, 20m));
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Sales.CompleteSaleAsync(tooMuch));
        await pub.Db.Sales.CompleteSaleAsync(tooMuch with { ApprovedByUserId = pub.Db.Manager.Id });
    }

    [Fact]
    public async Task A_happy_hour_below_cost_needs_nobody_until_the_cashier_takes_more_off()
    {
        await using var pub = await SetUpAsync();
        await pub.RuleAsync(TimeRuleKind.FixedPrice, 1m, pub.Beer); // costs 2

        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 1)));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 1, DiscountType.Percent, 5m))));
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 1, UnitPrice: 0.95m))));

        // A price typed over it is the cashier's: no happy hour on the receipt.
        var typed = await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 1, UnitPrice: 3m)));
        Assert.Equal((3m, 1m, null, null), (typed.Lines[0].UnitPrice, typed.Lines[0].ListPrice, typed.Lines[0].RegularPrice, typed.Lines[0].PriceRuleName));
    }

    [Fact]
    public async Task The_price_shown_holds_while_the_customer_pays_but_not_for_hours()
    {
        await using var pub = await SetUpAsync();
        await pub.RuleAsync(TimeRuleKind.PercentOff, 20m, from: -120, until: -5); // ended five minutes ago
        var sale = pub.Sale(new CheckoutLine(pub.Beer.Id, 1));

        Assert.Equal(5m, (await pub.Db.Sales.CompleteSaleAsync(sale)).Total);
        Assert.Equal(4m, (await pub.Db.Sales.CompleteSaleAsync(sale with { PricedAt = DateTime.Now.AddMinutes(-8), ExpectedTotal = 4m })).Total);
        // A till left on since the afternoon, or with a moment in the future, pays today's price.
        Assert.Equal(5m, (await pub.Db.Sales.CompleteSaleAsync(sale with { PricedAt = DateTime.Now.AddMinutes(-90) })).Total);
        Assert.Equal(5m, (await pub.Db.Sales.CompleteSaleAsync(sale with { PricedAt = DateTime.Now.AddHours(22) })).Total);
    }

    [Fact]
    public async Task A_drink_keeps_the_price_it_was_sent_at_however_late_it_is_paid()
    {
        await using var pub = await SetUpAsync();
        var rule = await pub.RuleAsync(TimeRuleKind.PercentOff, 20m);
        var tab = (await pub.TabAsync("Rami", new CheckoutLine(pub.Beer.Id, 2))).Order;
        Assert.Equal((4m, 4m, 5m), (tab.Lines[0].UnitPrice, tab.Lines[0].MenuPrice, tab.Lines[0].RegularPrice));

        await pub.Db.TimeRules.DeleteAsync(rule.Id); // over
        tab = (await pub.Db.Orders.SaveAsync(new OrderRound
        {
            UserId = pub.Db.Cashier.Id, OrderId = tab.Id, Version = tab.Version, Label = tab.Label, NewLines = [new CheckoutLine(pub.Beer.Id, 1)],
        })).Order;
        Assert.Equal([4m, 5m], tab.Lines.Select(l => l.UnitPrice));

        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Pay(tab) with { ExpectedTotal = 13m });
        Assert.Equal(["Happy hour", null], sale.Lines.Select(l => l.PriceRuleName));
    }

    [Fact]
    public async Task An_item_outside_its_hours_is_refused_also_inside_a_combo()
    {
        await using var pub = await SetUpAsync();
        await pub.RuleAsync(TimeRuleKind.OnlyThen, 0, from: 120, until: 240, pub.Burger);
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Burger.Id, 1))));
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine())));
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.TabAsync("Rami", new CheckoutLine(pub.Burger.Id, 1)));
        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Fries.Id, 1)));
    }

    [Fact]
    public async Task Nothing_changes_where_happy_hours_are_switched_off()
    {
        await using var pub = await SetUpAsync(off: Feature.HappyHour);
        await pub.RuleAsync(TimeRuleKind.PercentOff, 50m);
        await pub.RuleAsync(TimeRuleKind.OnlyThen, 0, from: 120, until: 240, pub.Burger);
        Assert.Equal(14m, (await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 1), new CheckoutLine(pub.Burger.Id, 1)))).Total);
    }

    [Fact]
    public async Task A_rule_must_make_sense_and_what_it_covers_is_replaced_when_saved()
    {
        await using var pub = await SetUpAsync();
        var good = new TimeRule { Name = " Happy hour ", Value = 20m, StartMinute = 1020, EndMinute = 1140, Targets = [new TimeRuleTarget { CategoryId = pub.Drinks.Id }] };
        async Task Refused(Action<TimeRule> change)
        {
            var rule = new TimeRule { Name = good.Name, Value = good.Value, StartMinute = good.StartMinute, EndMinute = good.EndMinute, Targets = [.. good.Targets] };
            change(rule);
            await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.TimeRules.SaveAsync(rule));
        }
        await Refused(r => r.Name = " ");
        await Refused(r => r.Days = WeekDays.None);
        await Refused(r => r.Value = 0);
        await Refused(r => r.Value = 101);
        await Refused(r => r.EndMinute = 1440);
        await Refused(r => r.Targets = []);
        await Refused(r => r.Targets = [new TimeRuleTarget { ProductId = 999_999 }]);
        await Refused(r => { r.Kind = TimeRuleKind.FixedPrice; r.Value = -1; });

        var saved = await pub.Db.TimeRules.SaveAsync(good);
        Assert.Equal("Happy hour", saved.Name);
        saved.Targets = [new TimeRuleTarget { ProductId = pub.Beer.Id }, new TimeRuleTarget { ProductId = pub.Beer.Id }];
        saved = await pub.Db.TimeRules.SaveAsync(saved);
        Assert.Equal("Beer", Assert.Single(saved.Targets).Product!.Name);
        Assert.Single(await pub.Db.TimeRules.GetAllAsync());
    }

    // ---- Prices by order type -------------------------------------------------------------------------

    [Fact]
    public async Task Takeaway_and_delivery_can_have_their_own_price()
    {
        await using var pub = await SetUpAsync();
        var fries = pub.Fries;
        (fries.TakeawayPrice, fries.DeliveryPrice) = (4.50m, 6m);
        await pub.Db.Products.SaveAsync(fries, pub.Db.Admin.Id);
        await pub.Db.Features.SaveAsync(new FeatureChoices(Venue.Bar,
            new Dictionary<Feature, bool?> { [Feature.OrderTypePrices] = true, [Feature.Takeaway] = true, [Feature.Delivery] = true }), pub.Db.Admin.Id);
        var sale = pub.Sale(new CheckoutLine(fries.Id, 1), new CheckoutLine(pub.Burger.Id, 1));

        Assert.Equal(13m, (await pub.Db.Sales.CompleteSaleAsync(sale)).Total);
        Assert.Equal(13.50m, (await pub.Db.Sales.CompleteSaleAsync(sale with { OrderType = OrderType.Takeaway })).Total);
        Assert.Equal(15m, (await pub.Db.Sales.CompleteSaleAsync(sale with { Channel = SalesChannel.Phone, CustomerId = await pub.Db.ShopperIdAsync() })).Total);

        // Not a discount: no manager, and no "was" price.
        fries.TakeawayPrice = 1.50m;
        await pub.Db.Products.SaveAsync(fries, pub.Db.Admin.Id);
        var cheap = await pub.Db.Sales.CompleteSaleAsync(sale with { OrderType = OrderType.Takeaway });
        Assert.Null(cheap.Lines[0].RegularPrice);
        Assert.Null(cheap.Lines[0].ListPrice);

        fries.TakeawayPrice = -1m;
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Products.SaveAsync(fries, pub.Db.Admin.Id));
    }

    // ---- Combos -----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_combo_has_one_price_prints_at_each_station_and_takes_its_items_from_stock()
    {
        await using var pub = await SetUpAsync();
        Assert.Equal((0m, false, null), (pub.Combo.Cost, pub.Combo.TrackStock, pub.Combo.StationId)); // it is what is picked in it

        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine(2, noOnions: true, drink: pub.Beer), pub.ComboLine()) with { ExpectedTotal = 38m }); // 2 x 12 + 14
        var withBeer = sale.Lines[0];
        Assert.Equal(("Night combo", "Burger (No onions) · Beer", 12m, 6m), (withBeer.ProductName, withBeer.Options, withBeer.UnitPrice, withBeer.UnitCost));
        Assert.Equal(14m, sale.Lines[1].UnitPrice); // a mojito is 2 more
        Assert.Equal(8, (await pub.Db.GetItemAsync(pub.Beer.Id)).StockQuantity);

        var tickets = (await pub.Db.Kitchen.GetForSaleAsync(sale.Id)).ToDictionary(t => t.Station, t => t.Ticket.Lines);
        Assert.Equal([("Burger", "No onions", 2), ("Burger", "", 1)], tickets["Kitchen"].Select(l => (l.ProductName, l.Options, l.Quantity)));
        Assert.Equal([("Mojito", 1)], tickets["Bar"].Select(l => (l.ProductName, l.Quantity)));

        // Voided: the beers are back.
        await pub.Db.Sales.VoidSaleAsync(sale.Id, pub.Db.Manager.Id, "Mistake");
        Assert.Equal(10, (await pub.Db.GetItemAsync(pub.Beer.Id)).StockQuantity);
    }

    [Fact]
    public async Task A_combo_deleted_or_refunded_gives_its_items_back()
    {
        await using var pub = await SetUpAsync();
        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine(3, drink: pub.Beer)));
        var shift = await pub.Db.OpenShiftAsync(pub.Db.Manager); // cash comes out of a drawer
        await pub.Db.Returns.ProcessReturnAsync(new ReturnRequest
        {
            SaleId = sale.Id, UserId = pub.Db.Manager.Id, ShiftId = shift.Id, RefundTo = RefundDestination.Cash,
            Lines = [new ReturnLineRequest(sale.Lines[0].Id, 1)], Reason = "Flat beer",
        });
        Assert.Equal(8, (await pub.Db.GetItemAsync(pub.Beer.Id)).StockQuantity);

        var other = await pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine(drink: pub.Beer)));
        await pub.Db.Sales.DeleteSaleAsync(other.Id, pub.Db.Admin.Id);
        Assert.Equal(8, (await pub.Db.GetItemAsync(pub.Beer.Id)).StockQuantity);
    }

    [Fact]
    public async Task A_combo_on_a_tab_is_held_split_voided_and_paid_whole()
    {
        await using var pub = await SetUpAsync();
        var opened = await pub.TabAsync("Rami", pub.ComboLine(3, noOnions: true, drink: pub.Beer), new CheckoutLine(pub.Fries.Id, 1));
        Assert.Equal(2, Assert.Single(await pub.Db.Kitchen.GetByIdsAsync(opened.TicketIds)).Ticket.Lines.Count); // the beer has no station
        Assert.Equal(10, (await pub.Db.GetItemAsync(pub.Beer.Id)).StockQuantity); // only when it is paid

        // What is in combos on open orders is spoken for: 10 - 3 = 7 left.
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.TabAsync("Sara", new CheckoutLine(pub.Beer.Id, 8)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.TabAsync("Sara", pub.ComboLine(8, drink: pub.Beer)));

        var line = opened.Order.Lines[0];
        var voided = await pub.Db.Orders.VoidItemAsync(opened.Order.Id, opened.Order.Version, line.Id, 1, "Too slow", pub.Db.Manager.Id);
        var ticket = Assert.Single(await pub.Db.Kitchen.GetByIdsAsync(voided.TicketIds)).Ticket;
        Assert.Equal((TicketKind.Void, "Burger", "No onions", 1), (ticket.Kind, ticket.Lines[0].ProductName, ticket.Lines[0].Options, ticket.Lines[0].Quantity));

        var bill = await pub.Db.Orders.SplitAsync(voided.Order.Id, voided.Order.Version, [new SplitItem(line.Id, 1)], pub.Db.Cashier.Id);
        Assert.Equal(["Burger", "Beer"], bill.Lines.Single().Parts.OrderBy(p => p.Number).Select(p => p.ProductName));
        Assert.Equal(0, bill.Lines.Single().Modifiers.Single().PartNumber);

        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Pay(bill) with { ExpectedTotal = 12m });
        Assert.Equal("Burger (No onions) · Beer", sale.Lines.Single().Options);
        Assert.Equal(9, (await pub.Db.GetItemAsync(pub.Beer.Id)).StockQuantity);
        await using var ctx = await pub.Db.Factory.CreateDbContextAsync();
        Assert.Equal(2, await ctx.SaleLineParts.CountAsync(p => p.SaleLine!.SaleId == sale.Id));
    }

    [Fact]
    public async Task Combos_can_be_paid_for_but_not_ordered_where_they_are_switched_off()
    {
        await using var pub = await SetUpAsync();
        var tab = (await pub.TabAsync("Rami", pub.ComboLine())).Order;
        await pub.Db.Features.SaveAsync(new FeatureChoices(Venue.Bar, new Dictionary<Feature, bool?> { [Feature.Combos] = false }), pub.Db.Admin.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine())));
        Assert.Equal(14m, (await pub.Db.Sales.CompleteSaleAsync(pub.Pay(tab))).Total);
    }

    [Fact]
    public async Task A_combo_is_checked_when_saved_and_keeps_its_parts_when_edited()
    {
        await using var pub = await SetUpAsync();
        async Task Refused(Action<Product> change)
        {
            var combo = (await pub.Db.Products.GetAsync(pub.Combo.Id))!;
            change(combo);
            await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Products.SaveAsync(combo, pub.Db.Admin.Id));
        }
        await Refused(c => c.ComboParts = []);
        await Refused(c => c.ComboParts[0].Name = " ");
        await Refused(c => c.ComboParts[0].Choices = []);
        await Refused(c => c.ComboParts[0].Choices.Add(new ComboChoice { ProductId = pub.Burger.Id }));
        await Refused(c => c.ComboParts[0].Choices.Add(new ComboChoice { ProductId = pub.Combo.Id }));
        await Refused(c => c.ComboParts[0].Choices[0].ExtraPrice = -1);
        // An item of a combo can't become one, nor can one with stock.
        var beer = (await pub.Db.Products.GetAsync(pub.Beer.Id))!;
        (beer.IsCombo, beer.ComboParts) = (true, [new ComboPart { Name = "X", Choices = [new ComboChoice { ProductId = pub.Fries.Id }] }]);
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Products.SaveAsync(beer, pub.Db.Admin.Id));

        // Swap the order, drop fries: a combo already in a cart at another till still fits.
        var edited = (await pub.Db.Products.GetAsync(pub.Combo.Id))!;
        edited.ComboParts.Reverse();
        edited.ComboParts[1].Choices.RemoveAll(c => c.ProductId == pub.Fries.Id);
        edited.Price = 13m;
        edited = await pub.Db.Products.SaveAsync(edited, pub.Db.Admin.Id);
        Assert.Equal(["Drink", "Main"], edited.ComboParts.Select(p => p.Name));
        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine()));
        Assert.Equal(("Mojito · Burger", 15m), (sale.Lines[0].Options, sale.Total));

        // Items in a combo are switched off instead of deleted, and then no longer offered.
        Assert.False(await pub.Db.Products.DeleteAsync(pub.Burger.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine())));
    }

    [Fact]
    public async Task A_held_cart_remembers_what_was_picked()
    {
        await using var pub = await SetUpAsync();
        var picks = pub.ComboLine(noOnions: true).Combo!;
        var held = await pub.Db.Sales.HoldAsync("Rami", pub.Db.Cashier.Id, new HeldCart([new HeldCartLine(pub.Combo.Id, 1, DiscountType.None, 0, Combo: picks)], DiscountType.None, 0, null));
        var back = (await pub.Db.Sales.ResumeAsync(held.Id)).Lines.Single().Combo!;
        Assert.Equal(picks.Select(p => (p.ChoiceId, string.Join(",", p.Options))), back.Select(p => (p.ChoiceId, string.Join(",", p.Options))));
    }

    // ---- Age check ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Alcohol_needs_the_age_confirmed_once_and_keeps_who_did_it()
    {
        await using var pub = await SetUpAsync();
        var beer = pub.Sale(new CheckoutLine(pub.Beer.Id, 1)) with { AgeChecked = false };
        await Assert.ThrowsAsync<AgeCheckNeededException>(() => pub.Db.Sales.CompleteSaleAsync(beer));
        await Assert.ThrowsAsync<AgeCheckNeededException>(() => pub.Db.Sales.CompleteSaleAsync(beer with { Lines = [pub.ComboLine(drink: pub.Beer)] }));
        Assert.Equal(pub.Db.Cashier.Id, (await pub.Db.Sales.CompleteSaleAsync(beer with { AgeChecked = true })).AgeCheckedByUserId);

        // Nothing for adults: nobody is asked and nothing is recorded, whatever the till says.
        var fries = pub.Sale(new CheckoutLine(pub.Fries.Id, 1));
        Assert.Null((await pub.Db.Sales.CompleteSaleAsync(fries with { AgeChecked = false })).AgeCheckedAt);
        Assert.Null((await pub.Db.Sales.CompleteSaleAsync(fries)).AgeCheckedAt);

        // Once per tab: later rounds, its split bills and the payment don't ask again.
        var tab = (await pub.TabAsync("Rami", new CheckoutLine(pub.Beer.Id, 2))).Order;
        Assert.Equal(pub.Db.Cashier.Id, tab.AgeCheckedByUserId);
        tab = (await pub.Db.Orders.SaveAsync(new OrderRound
        {
            UserId = pub.Db.Manager.Id, OrderId = tab.Id, Version = tab.Version, Label = tab.Label, NewLines = [new CheckoutLine(pub.Beer.Id, 1)],
        })).Order;
        Assert.Equal(pub.Db.Cashier.Id, tab.AgeCheckedByUserId);
        var bill = await pub.Db.Orders.SplitAsync(tab.Id, tab.Version, [new SplitItem(tab.Lines[0].Id, 1)], pub.Db.Cashier.Id);
        var sale = await pub.Db.Sales.CompleteSaleAsync(pub.Pay(bill) with { UserId = pub.Db.Manager.Id });
        Assert.Equal((pub.Db.Cashier.Id, true), (sale.AgeCheckedByUserId!.Value, sale.AgeCheckedAt is not null));
        Assert.Equal("Casey Cashier", (await pub.Db.Sales.SearchAsync(DateTime.Today, DateTime.Today.AddDays(1))).First(s => s.Id == sale.Id).AgeCheckedBy!.FullName);
    }

    [Fact]
    public async Task A_whole_category_can_be_for_adults_and_nobody_is_asked_where_the_check_is_off()
    {
        await using var pub = await SetUpAsync();
        pub.Drinks.AgeRestricted = true;
        await pub.Db.Categories.SaveAsync(pub.Drinks);
        var mojito = pub.Sale(new CheckoutLine(pub.Cocktail.Id, 1)) with { AgeChecked = false };
        await Assert.ThrowsAsync<AgeCheckNeededException>(() => pub.Db.Sales.CompleteSaleAsync(mojito));
        await pub.Db.Features.SaveAsync(new FeatureChoices(Venue.Bar, new Dictionary<Feature, bool?> { [Feature.AgeCheck] = false }), pub.Db.Admin.Id);
        Assert.Null((await pub.Db.Sales.CompleteSaleAsync(mojito)).AgeCheckedAt);
    }

    // ---- Tabs -----------------------------------------------------------------------------------------------

    private static async Task<DiningTable[]> AddTablesAsync(TestDatabase db, int count)
    {
        await db.Floor.SaveAsync([new DiningArea { Name = "Inside", Tables = Enumerable.Range(1, count).Select(i => new DiningTable { Name = $"Table {i}", X = i * 130 }).ToList() }], db.Admin.Id);
        return (await db.Floor.GetAreasAsync()).SelectMany(a => a.Tables).OrderBy(t => t.Name).ToArray();
    }

    [Fact]
    public async Task A_tab_sits_down_at_a_table_with_its_split_bills_and_can_leave_it_again()
    {
        await using var pub = await SetUpAsync();
        var db = pub.Db;
        var tables = await AddTablesAsync(db, 2);
        var tab = (await db.Orders.SaveAsync(new OrderRound
        {
            UserId = db.Cashier.Id, Label = "Rami", OrderType = OrderType.Takeaway, NewLines = [new CheckoutLine(pub.Cocktail.Id, 2)],
        })).Order;
        await db.Orders.SplitAsync(tab.Id, tab.Version, [new SplitItem(tab.Lines[0].Id, 1)], db.Cashier.Id);
        tab = (await db.Orders.GetAsync(tab.Id))!;

        var seated = await db.Orders.SeatAsync(tab.Id, tab.Version, tables[0].Id, 3, db.Cashier.Id);
        Assert.Equal(("Table 1", tables[0].Id, 3, OrderType.EatIn), (seated.Order.Label, seated.Order.TableId!.Value, seated.Order.Guests!.Value, seated.Order.OrderType));
        Assert.Equal(["Table 1", "Table 1 (2)"], (await db.Orders.GetOpenAsync()).Select(o => o.Order.Label).Order());
        var ticket = Assert.Single(await db.Kitchen.GetByIdsAsync(seated.TicketIds)).Ticket; // only the bill the bar made something for
        Assert.Equal((TicketKind.Moved, "Rami → Table 1"), (ticket.Kind, ticket.Detail));

        // The table is taken, and the order already has one.
        var sara = (await pub.TabAsync("Sara", new CheckoutLine(pub.Fries.Id, 1))).Order;
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.SeatAsync(sara.Id, sara.Version, tables[0].Id, 2, db.Cashier.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.SeatAsync(seated.Order.Id, seated.Order.Version, tables[1].Id, 2, db.Cashier.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.UnseatAsync(sara.Id, sara.Version, "Sara", db.Cashier.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.UnseatAsync(seated.Order.Id, seated.Order.Version, " ", db.Cashier.Id));

        var left = await db.Orders.UnseatAsync(seated.Order.Id, seated.Order.Version, "Rami B", db.Cashier.Id);
        Assert.Equal(("Rami B", null), (left.Order.Label, left.Order.TableId));
        Assert.Equal(["Rami B", "Rami B (2)", "Sara"], (await db.Orders.GetOpenAsync()).Select(o => o.Order.Label).Order());
        await db.Orders.SeatAsync(sara.Id, sara.Version, tables[0].Id, 2, db.Cashier.Id); // free again
    }

    [Fact]
    public async Task With_the_first_bill_paid_the_rest_still_keeps_the_table_for_itself()
    {
        await using var pub = await SetUpAsync();
        var db = pub.Db;
        var tables = await AddTablesAsync(db, 1);
        var tab = (await pub.TabAsync("Rami", new CheckoutLine(pub.Fries.Id, 2))).Order;
        var rest = await db.Orders.SplitAsync(tab.Id, tab.Version, [new SplitItem(tab.Lines[0].Id, 1)], db.Cashier.Id);
        await db.Sales.CompleteSaleAsync(pub.Pay((await db.Orders.GetAsync(tab.Id))!));

        var seated = (await db.Orders.SeatAsync(rest.Id, rest.Version, tables[0].Id, null, db.Cashier.Id)).Order;
        Assert.Equal(("Table 1", null), (seated.Label, seated.SplitFromOrderId));
        await using var ctx = await db.Factory.CreateDbContextAsync(); // the database itself refuses a second party
        ctx.Orders.Add(new Order { Label = "Table 1", TableId = tables[0].Id, OpenedByUserId = db.Cashier.Id });
        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task Two_tabs_become_one_bill_with_their_discounts_tickets_and_age_check()
    {
        await using var pub = await SetUpAsync();
        var db = pub.Db;
        var rami = (await pub.TabAsync("Rami", new CheckoutLine(pub.Beer.Id, 2))).Order; // 10
        var sara = (await db.Orders.SaveAsync(new OrderRound
        {
            UserId = db.Cashier.Id, Label = "Sara", CartDiscountType = DiscountType.Percent, CartDiscountValue = 10m, NewLines = [pub.ComboLine(), new CheckoutLine(pub.Fries.Id, 1)], // 18 - 1.80
        })).Order;
        Assert.Null(sara.AgeCheckedAt);
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.JoinOrdersAsync(rami.Id, rami.Version, rami.Id, db.Cashier.Id));
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Orders.JoinOrdersAsync(rami.Id, rami.Version + 1, sara.Id, db.Cashier.Id));

        var joined = await db.Orders.JoinOrdersAsync(rami.Id, rami.Version, sara.Id, db.Cashier.Id);
        Assert.Equal(("Sara", 3), (joined.Order.Label, joined.Order.Lines.Count));
        Assert.Equal((DiscountType.Amount, 1.80m), (joined.Order.CartDiscountType, joined.Order.CartDiscountValue));
        Assert.Equal(db.Cashier.Id, joined.Order.AgeCheckedByUserId);
        Assert.Equal(26.20m, Assert.Single(await db.Orders.GetOpenAsync()).Total);
        Assert.Equal(OrderStatus.Merged, (await db.Orders.GetAsync(rami.Id))!.Status);

        var sale = await db.Sales.CompleteSaleAsync(pub.Pay(joined.Order) with { ExpectedTotal = 26.20m });
        Assert.Equal(2, sale.Lines.Single(l => l.Options.Length > 0).Options.Split(" · ").Length);
        Assert.Equal(8, (await db.GetItemAsync(pub.Beer.Id)).StockQuantity);
    }

    [Fact]
    public async Task A_split_bill_can_be_put_back_and_a_tab_can_join_a_table()
    {
        await using var pub = await SetUpAsync();
        var db = pub.Db;
        var tables = await AddTablesAsync(db, 1);
        var tab = (await pub.TabAsync("Rami", new CheckoutLine(pub.Cocktail.Id, 2))).Order;
        var bill = await db.Orders.SplitAsync(tab.Id, tab.Version, [new SplitItem(tab.Lines[0].Id, 1)], db.Cashier.Id);
        // The first bill joins the one split from it, which is then the first bill.
        tab = (await db.Orders.GetAsync(tab.Id))!;
        var back = (await db.Orders.JoinOrdersAsync(tab.Id, tab.Version, bill.Id, db.Cashier.Id)).Order;
        Assert.Equal((2, null), (back.ItemCount, back.SplitFromOrderId));

        var table = (await db.Orders.SaveAsync(new OrderRound { UserId = db.Cashier.Id, Label = "", TableId = tables[0].Id, Guests = 2, NewLines = [new CheckoutLine(pub.Fries.Id, 1)] })).Order;
        var joined = await db.Orders.JoinOrdersAsync(back.Id, back.Version, table.Id, db.Cashier.Id);
        Assert.Equal(("Table 1", tables[0].Id, 3), (joined.Order.Label, joined.Order.TableId!.Value, joined.Order.ItemCount));
        Assert.Equal("Rami (2) → Table 1", Assert.Single(await db.Kitchen.GetByIdsAsync(joined.TicketIds)).Ticket.Detail);
    }

    [Fact]
    public async Task Closing_a_shift_lists_the_open_tabs_with_what_they_owe()
    {
        await using var pub = await SetUpAsync();
        var shift = await pub.Db.OpenShiftAsync();
        await pub.TabAsync("Rami", new CheckoutLine(pub.Beer.Id, 2));
        await pub.TabAsync("Sara", pub.ComboLine());
        (string, int, decimal)[] expected = [("Rami", 2, 10m), ("Sara", 1, 14m)];

        Assert.Equal(expected, (await pub.Db.Shifts.GetSummaryAsync(shift.Id)).OpenOrderList.Select(o => (o.Name, o.Quantity, o.Amount)));
        var closed = await pub.Db.Shifts.CloseShiftAsync(shift.Id, 100m, null);
        Assert.Equal(2, closed.OpenOrders);
        Assert.Equal(expected, closed.OpenOrderList.Select(o => (o.Name, o.Quantity, o.Amount)));
        // Looked at again later, only how many there were: by then they may be paid.
        var later = await pub.Db.Shifts.GetSummaryAsync(shift.Id);
        Assert.Equal((2, 0), (later.OpenOrders, later.OpenOrderList.Count));
    }

    // ---- Sample menus ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(Venue.CounterService, 1)]
    [InlineData(Venue.FoodTruck, 2)]
    [InlineData(Venue.Bar, 0)]
    public async Task The_sample_menus_have_combos_that_sell_and_a_bar_asks_the_age(Venue venue, int combos)
    {
        await using var db = await TestDatabase.CreateAsync(s => s.LbpEnabled = false);
        await db.Features.SaveAsync(new FeatureChoices(venue, new Dictionary<Feature, bool?>()), db.Admin.Id);
        await db.Products.AddSampleMenuAsync(venue);
        var menu = await db.Products.SearchAsync();
        Assert.Equal(combos, menu.Count(p => p.IsCombo));
        foreach (var combo in menu.Where(p => p.IsCombo))
        {
            var picks = combo.ComboParts.Select(p => new ComboPick(p.Choices[^1].Id, [])).ToList();
            var problem = ComboRules.Problem(combo, picks);
            if (problem is null)
                await db.Sales.CompleteSaleAsync(new CheckoutRequest { UserId = db.Cashier.Id, Lines = [new CheckoutLine(combo.Id, 1, Combo: picks)], Payments = [new PaymentInput(PaymentMethod.Cash, 50m)] });
            else
                Assert.Contains("Size", problem); // its drink asks a size
        }
        Assert.Equal(venue == Venue.Bar, menu.Any(AgeRules.IsRestricted));
        Assert.All(await db.TimeRules.GetAllAsync(), r => Assert.False(r.IsActive));
    }

    // ---- Reports --------------------------------------------------------------------------------------

    [Fact]
    public async Task The_report_says_what_happy_hour_gave_away_and_what_was_picked_in_combos()
    {
        await using var pub = await SetUpAsync();
        var rule = await pub.RuleAsync(TimeRuleKind.PercentOff, 20m, pub.Beer);
        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Beer.Id, 3))); // $1 off each
        await pub.Db.TimeRules.DeleteAsync(rule.Id);
        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Fries.Id, 1, UnitPrice: 3.80m))); // typed 20 cents lower
        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(new CheckoutLine(pub.Burger.Id, 1, DiscountType.Amount, 0.50m)));
        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine(2), pub.ComboLine(1, drink: pub.Beer)));

        var report = await pub.Db.Reports.GetSalesReportAsync(DateTime.Today, DateTime.Today.AddDays(1));
        Assert.Equal([("Happy hour", 3, 3m), (Loc.T("Common.Discounts"), 1, 0.50m), (Loc.T("Reports.TypedPrices"), 1, 0.20m)],
            report.Reductions.Select(r => (r.Name, r.Quantity, r.Amount)));
        Assert.Equal([("Main", "Burger", 3, 0m), ("Drink", "Mojito", 2, 4m), ("Drink", "Beer", 1, 0m)],
            report.ComboPicks.Select(c => (c.Part, c.Item, c.Quantity, c.Extra)));
        Assert.All(report.ComboPicks, c => Assert.Equal("Night combo", c.Combo));
        Assert.Equal((Loc.EnumText(OrderType.EatIn), 4), (Assert.Single(report.ByOrderType).Name, report.ByOrderType[0].Count));
    }

    [Fact]
    public async Task A_drink_that_only_goes_out_in_combos_is_not_reported_as_unsold()
    {
        await using var pub = await SetUpAsync();
        await pub.Db.Sales.CompleteSaleAsync(pub.Sale(pub.ComboLine(2, drink: pub.Beer)));
        var alerts = await pub.Db.Reports.GetStockAlertsAsync(DateTime.Today, DateTime.Today.AddDays(1));
        Assert.Empty(alerts.SlowMovers);

        var builder = new UniPos.Data.OnlineReports.OnlineReportsBuilder(pub.Db.Factory, pub.Db.Reports, pub.Db.Shifts, pub.Db.Orders, pub.Db.Ingredients);
        var beer = Assert.Single(Assert.Single(await builder.CatalogAsync(DateTime.Today)).Items);
        Assert.Equal(("Beer", 8, 2), (beer.N, beer.Q, beer.S));
    }
}
