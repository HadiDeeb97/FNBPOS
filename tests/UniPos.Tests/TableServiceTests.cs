using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;
using UniPos.Core.Receipts;
using UniPos.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Tests;

/// <summary>A restaurant with three tables, 10% service and 10% tax on top, a starter, a main and a drink.</summary>
internal sealed record Restaurant(TestDatabase Db, User Waiter, Product Soup, Product Steak, Product Cola, DiningTable T1, DiningTable T2, DiningTable T3)
    : IAsyncDisposable
{
    public static async Task<Restaurant> OpenAsync()
    {
        var db = await TestDatabase.CreateAsync(s =>
        {
            s.ServiceChargePercent = 10m;
            s.LbpEnabled = false;
        });
        await db.Features.SaveAsync(new FeatureChoices(Venue.Restaurant, new Dictionary<Feature, bool?>()), db.Admin.Id);
        var waiter = await db.Users.SaveAsync(new User { Username = "walid", FullName = "Walid Waiter", Role = UserRole.Waiter }, "secret3", db.Manager.Id);
        var kitchen = await db.Kitchen.SaveStationAsync(new Station { Name = "Kitchen" });
        var bar = await db.Kitchen.SaveStationAsync(new Station { Name = "Bar" });
        var starters = await db.Categories.SaveAsync(new Category { Name = "Starters", Course = Course.Starter });
        var mains = await db.Categories.SaveAsync(new Category { Name = "Mains", Course = Course.Main });
        var drinks = await db.Categories.SaveAsync(new Category { Name = "Drinks" });
        var soup = await db.Products.SaveAsync(new Product { Name = "Soup", CategoryId = starters.Id, Price = 5m, StationId = kitchen.Id }, db.Admin.Id);
        var steak = await db.Products.SaveAsync(new Product { Name = "Steak", CategoryId = mains.Id, Price = 20m, StationId = kitchen.Id }, db.Admin.Id);
        var cola = await db.Products.SaveAsync(new Product { Name = "Cola", CategoryId = drinks.Id, Price = 2m, StationId = bar.Id }, db.Admin.Id);
        await db.Floor.SaveAsync([Area("Inside", "Table 1", "Table 2", "Table 3")], db.Manager.Id);
        var tables = (await db.Floor.GetAreasAsync()).Single().Tables;
        return new Restaurant(db, waiter, soup, steak, cola, tables[0], tables[1], tables[2]);
    }

    public static DiningArea Area(string name, params string[] tables) =>
        new() { Name = name, Tables = tables.Select((t, i) => new DiningTable { Name = t, Seats = 4, X = i * 200, Y = 50 }).ToList() };

    public Task<OrderResult> SeatAsync(DiningTable table, params CheckoutLine[] lines) =>
        Db.Orders.SaveAsync(new OrderRound { UserId = Waiter.Id, Label = "", TableId = table.Id, Guests = 2, NewLines = lines });

    public OrderRound Round(Order order, params CheckoutLine[] lines) =>
        new() { UserId = Waiter.Id, OrderId = order.Id, Version = order.Version, Label = order.Label, NewLines = lines };

    public Task<Sale> PayAsync(Order order, PaymentInput? payment = null, int? shiftId = null) => Db.Sales.CompleteSaleAsync(new CheckoutRequest
    {
        UserId = Db.Cashier.Id, ShiftId = shiftId, OrderId = order.Id, OrderVersion = order.Version, Lines = [],
        Payments = [payment ?? new PaymentInput(PaymentMethod.Cash, 500m)],
    });

    public async Task<Order> ReadAsync(Order order) => (await Db.Orders.GetAsync(order.Id))!;

    public ValueTask DisposeAsync() => Db.DisposeAsync();
}

public class FloorPlanTests
{
    [Fact]
    public async Task The_plan_is_kept_as_arranged_and_each_table_has_its_own_name()
    {
        await using var r = await Restaurant.OpenAsync();
        var db = r.Db;
        var plan = await db.Floor.GetAreasAsync();

        // Two tables swap names, one is dropped, and an area is added.
        var tables = plan[0].Tables;
        (tables[0].Name, tables[1].Name) = (tables[1].Name, tables[0].Name);
        (tables[0].X, tables[0].Shape, tables[0].Seats) = (5000, TableShape.Round, 2);
        tables.RemoveAt(2);
        plan.Add(Restaurant.Area("Terrace", "Table 9"));
        await db.Floor.SaveAsync(plan, db.Manager.Id);

        var saved = await db.Floor.GetAreasAsync();
        Assert.Equal(["Inside", "Terrace"], saved.Select(a => a.Name));
        Assert.Equal([(r.T1.Id, "Table 2"), (r.T2.Id, "Table 1")], saved[0].Tables.Select(t => (t.Id, t.Name)));
        Assert.Equal((TableShape.Round, DiningTable.PlanWidth - 100), (saved[0].Tables[0].Shape, saved[0].Tables[0].X)); // kept inside the plan

        saved[1].Tables[0].Name = "table 1"; // also in another area, and whatever the case
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Floor.SaveAsync(saved, db.Manager.Id));
        saved[1].Tables[0].Name = " ";
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Floor.SaveAsync(saved, db.Manager.Id));
        saved[1].Tables[0].Name = "Table 9";
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Floor.SaveAsync(saved, db.Cashier.Id));
    }

    [Fact]
    public async Task A_table_with_guests_cant_be_removed_and_one_that_was_used_keeps_its_old_orders()
    {
        await using var r = await Restaurant.OpenAsync();
        var db = r.Db;
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Soup.Id, 1))).Order;
        async Task RemoveFirstAsync()
        {
            var plan = await db.Floor.GetAreasAsync();
            plan[0].Tables.RemoveAll(t => t.Id == r.T1.Id);
            await db.Floor.SaveAsync(plan, db.Manager.Id);
        }
        Assert.Contains("Table 1", (await Assert.ThrowsAsync<BusinessRuleException>(RemoveFirstAsync)).Message);

        await r.PayAsync(order);
        await RemoveFirstAsync();
        Assert.Equal(2, (await db.Floor.GetAreasAsync())[0].Tables.Count);
        Assert.Equal("Table 1", (await r.ReadAsync(order)).Table!.Name);

        // Its name can be given to a new table.
        var again = await db.Floor.GetAreasAsync();
        again[0].Tables.Add(new DiningTable { Name = "Table 1" });
        await db.Floor.SaveAsync(again, db.Manager.Id);
    }

    [Fact]
    public async Task A_restaurants_sample_menu_comes_with_courses_and_a_floor_plan()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Products.AddSampleMenuAsync(Venue.Restaurant);
        Assert.True((await db.Floor.GetAreasAsync()).Single().Tables.Count >= 6);
        var courses = (await db.Categories.GetAllAsync()).ToDictionary(c => c.Name, c => c.Course);
        Assert.Equal((Course.Starter, Course.Main, Course.None), (courses["Starters"], courses["Mains"], courses["Drinks"]));

        await using var cafe = await TestDatabase.CreateAsync();
        await cafe.Products.AddSampleMenuAsync(Venue.Cafe);
        Assert.Empty(await cafe.Floor.GetAreasAsync());
    }
}

public class TableServiceTests
{
    [Fact]
    public async Task An_order_at_a_table_carries_it_the_guests_and_the_server_to_the_receipt()
    {
        await using var r = await Restaurant.OpenAsync();
        var result = await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 2));
        Assert.Equal(("Table 1", 2, "Walid Waiter"), (result.Order.Label, result.Order.Guests, result.Order.Server!.FullName));
        var ticket = Assert.Single(await r.Db.Kitchen.GetByIdsAsync(result.TicketIds)).Ticket;
        Assert.Equal(("Table 1", "Walid Waiter"), (ticket.CallName, ticket.ServerName));

        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Orders.SetServiceAsync(result.Order.Id, result.Order.Version, 0, null));
        var order = await r.Db.Orders.SetServiceAsync(result.Order.Id, result.Order.Version, 3, r.Db.Manager.Id);
        var sale = await r.PayAsync(order);
        Assert.Equal(("Table 1", 3, r.Db.Manager.Id, r.Db.Cashier.Id), (sale.TableName, sale.Guests, sale.ServerId, sale.UserId));
        // At the counter, whoever sells also serves.
        var counter = await r.Db.Sales.CompleteSaleAsync(new CheckoutRequest
        {
            UserId = r.Db.Cashier.Id, Lines = [new CheckoutLine(r.Cola.Id, 1)], Payments = [new PaymentInput(PaymentMethod.Cash, 50m)],
        });
        Assert.Equal(((string?)null, r.Db.Cashier.Id), (counter.TableName, counter.ServerId));
    }

    [Fact]
    public async Task A_table_has_one_party_even_when_two_waiters_seat_it_at_once()
    {
        await using var r = await Restaurant.OpenAsync();
        var seated = await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
        {
            try { await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1)); return true; }
            catch (BusinessRuleException) { return false; }
        }));
        Assert.Equal(1, seated.Count(ok => ok));
        Assert.Single(await r.Db.Orders.GetOpenAsync());
    }

    [Fact]
    public async Task A_split_bill_stays_at_the_table_until_every_part_is_paid()
    {
        await using var r = await Restaurant.OpenAsync();
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 2))).Order;
        var bill = await r.Db.Orders.SplitAsync(order.Id, order.Version, [new SplitItem(order.Lines[0].Id, 1)], r.Waiter.Id);
        Assert.Equal(("Table 1 (2)", r.T1.Id, r.Waiter.Id), (bill.Label, bill.TableId, bill.ServerId));

        await r.PayAsync(await r.ReadAsync(order));
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1)));
        Assert.Equal("Table 1", (await r.PayAsync(bill)).TableName);
        await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1));
    }

    [Fact]
    public async Task A_party_moves_with_all_its_bills_and_the_stations_are_told()
    {
        await using var r = await Restaurant.OpenAsync();
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 2), new CheckoutLine(r.Steak.Id, 1, Course: Course.Main, Hold: true))).Order;
        await r.Db.Orders.SplitAsync(order.Id, order.Version, [new SplitItem(order.Lines.Single(l => l.ProductId == r.Cola.Id).Id, 1)], r.Waiter.Id);
        await r.SeatAsync(r.T2, new CheckoutLine(r.Cola.Id, 1));

        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Orders.MoveTableAsync(r.T1.Id, r.T2.Id, r.Waiter.Id)); // taken
        var tickets = await r.Db.Orders.MoveTableAsync(r.T1.Id, r.T3.Id, r.Waiter.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Orders.MoveTableAsync(r.T1.Id, r.T3.Id, r.Waiter.Id)); // nobody there now

        Assert.Equal(["Table 3", "Table 3 (2)"], (await r.Db.Orders.GetOpenAsync()).Where(o => o.Order.TableId == r.T3.Id).Select(o => o.Order.Label));
        // Only the bar made something so far: the steak is on hold, so the kitchen has nothing to bring elsewhere.
        var ticket = Assert.Single(await r.Db.Kitchen.GetByIdsAsync(tickets));
        Assert.Equal(("Bar", TicketKind.Moved, "Table 1 → Table 3"), (ticket.Station, ticket.Ticket.Kind, ticket.Ticket.Detail));
        var text = string.Join("\n", KitchenTicketFormatter.Format(ticket.Ticket, ticket.Station, "", 32, "en"));
        Assert.Contains("TABLE MOVED", text);
        Assert.Contains("Table 1 → Table 3", text);
    }

    [Fact]
    public async Task Joined_tables_have_one_bill_with_everything_on_it()
    {
        await using var r = await Restaurant.OpenAsync();
        var db = r.Db;
        var one = (await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 2), new CheckoutLine(r.Steak.Id, 1))).Order;
        var two = (await r.SeatAsync(r.T2, new CheckoutLine(r.Steak.Id, 2))).Order;
        // Different discounts, one of them approved by a manager, and an item taken off.
        one = (await db.Orders.VoidItemAsync(one.Id, one.Version, one.Lines[0].Id, 1, "Wrong drink", db.Manager.Id)).Order;
        one = (await db.Orders.SaveAsync(r.Round(one) with { CartDiscountType = DiscountType.Percent, CartDiscountValue = 25m, ApprovedByUserId = db.Manager.Id })).Order;
        two = (await db.Orders.SaveAsync(r.Round(two) with { CartDiscountType = DiscountType.Amount, CartDiscountValue = 4m })).Order;
        var before = (await db.Orders.GetOpenAsync()).Sum(o => o.Total);

        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.MergeTablesAsync(r.T1.Id, r.T1.Id, r.Waiter.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.MergeTablesAsync(r.T1.Id, r.T3.Id, r.Waiter.Id));
        var joined = await db.Orders.MergeTablesAsync(r.T1.Id, r.T2.Id, r.Waiter.Id);

        Assert.Equal((two.Id, "Table 2", 4, 3), (joined.Order.Id, joined.Order.Label, joined.Order.Guests, joined.Order.Lines.Count));
        Assert.Equal((DiscountType.Amount, 9.50m), (joined.Order.CartDiscountType, joined.Order.CartDiscountValue)); // 25% of 22 + 4
        Assert.InRange(Assert.Single(await db.Orders.GetOpenAsync()).Total, before - 0.02m, before + 0.02m);
        Assert.All(await db.Kitchen.GetByIdsAsync(joined.TicketIds), t => Assert.Equal("Table 1 → Table 2", t.Ticket.Detail));

        // The old order is gone for a till that still shows it, its table is free, and the cashier takes one payment.
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Orders.SaveAsync(r.Round(one, new CheckoutLine(r.Cola.Id, 1))));
        await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1));
        var sale = await r.PayAsync(joined.Order);
        Assert.Equal((62m, 9.50m), (sale.Subtotal, sale.DiscountTotal));
        await using var ctx = await db.Factory.CreateDbContextAsync();
        Assert.Equal(two.Id, (await ctx.OrderVoids.SingleAsync()).OrderId);
        Assert.False(await ctx.KitchenTickets.AnyAsync(t => t.OrderId == one.Id));
    }

    [Fact]
    public async Task Joining_tables_makes_split_bills_one_again()
    {
        await using var r = await Restaurant.OpenAsync();
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 3))).Order;
        await r.Db.Orders.SplitAsync(order.Id, order.Version, [new SplitItem(order.Lines[0].Id, 1)], r.Waiter.Id);
        await r.SeatAsync(r.T2, new CheckoutLine(r.Soup.Id, 1));

        var joined = (await r.Db.Orders.MergeTablesAsync(r.T2.Id, r.T1.Id, r.Waiter.Id)).Order;
        Assert.Equal((order.Id, 4, "Table 1"), (joined.Id, joined.ItemCount, joined.Label));
        Assert.Single(await r.Db.Orders.GetOpenAsync());
    }

    [Fact]
    public async Task Tables_need_open_orders_and_stay_on_while_somebody_sits_at_one()
    {
        await using var r = await Restaurant.OpenAsync();
        Task Save(params (Feature Feature, bool On)[] choices) =>
            r.Db.Features.SaveAsync(new FeatureChoices(Venue.Restaurant, choices.ToDictionary(c => c.Feature, c => (bool?)c.On)), r.Db.Admin.Id);

        Assert.Contains("Open orders", (await Assert.ThrowsAsync<BusinessRuleException>(() => Save((Feature.OpenOrders, false)))).Message);
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1))).Order;
        await Assert.ThrowsAsync<BusinessRuleException>(() => Save((Feature.Tables, false)));
        await r.PayAsync(order);
        await Save((Feature.Tables, false));
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1)));
    }
}

public class CourseTests
{
    [Theory]
    [InlineData(Course.Main, new[] { Course.Main }, false)]                              // mains alone go at once
    [InlineData(Course.Main, new[] { Course.Starter, Course.Main }, true)]
    [InlineData(Course.Starter, new[] { Course.Starter, Course.Main }, false)]
    [InlineData(Course.Dessert, new[] { Course.Main, Course.Dessert }, true)]
    [InlineData(Course.None, new[] { Course.Starter, Course.None }, false)]              // drinks never wait
    [InlineData(Course.Main, new[] { Course.None, Course.Main }, false)]                 // nor for drinks
    public void A_later_course_waits_for_an_earlier_one(Course course, Course[] order, bool held) =>
        Assert.Equal(held, CourseRules.HoldByDefault(course, order));

    [Fact]
    public async Task Items_on_hold_reach_the_kitchen_when_their_course_is_fired()
    {
        await using var r = await Restaurant.OpenAsync();
        var db = r.Db;
        var first = await r.SeatAsync(r.T1,
            new CheckoutLine(r.Cola.Id, 1), new CheckoutLine(r.Soup.Id, 2, Course: Course.Starter), new CheckoutLine(r.Steak.Id, 2, Course: Course.Main, Hold: true));
        Assert.Equal(["Cola", "Soup"], (await db.Kitchen.GetByIdsAsync(first.TicketIds)).SelectMany(t => t.Ticket.Lines).Select(l => l.ProductName).Order());
        Assert.Equal(Course.Main, first.Order.NextHeldCourse);

        // Not made yet, so not paid either; nobody else can fire what isn't there.
        Assert.Contains("Steak", (await Assert.ThrowsAsync<BusinessRuleException>(() => r.PayAsync(first.Order))).Message);
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Orders.FireAsync(first.Order.Id, first.Order.Version, Course.Dessert, r.Waiter.Id));

        var fired = await db.Orders.FireAsync(first.Order.Id, first.Order.Version, Course.Main, r.Waiter.Id);
        var ticket = Assert.Single(await db.Kitchen.GetByIdsAsync(fired.TicketIds)).Ticket;
        Assert.Equal((TicketKind.Fire, "Steak", 2), (ticket.Kind, ticket.Lines.Single().ProductName, ticket.Lines.Single().Quantity));
        Assert.Null(fired.Order.NextHeldCourse);
        await Assert.ThrowsAsync<OrderChangedException>(() => db.Orders.FireAsync(fired.Order.Id, fired.Order.Version, Course.Main, r.Waiter.Id));
        Assert.Equal(3, (await r.PayAsync(fired.Order)).Lines.Count);
    }

    [Fact]
    public async Task An_item_on_hold_comes_off_without_a_manager_and_without_a_ticket()
    {
        await using var r = await Restaurant.OpenAsync();
        var db = r.Db;
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Soup.Id, 1, Course: Course.Starter), new CheckoutLine(r.Steak.Id, 2, Course: Course.Main, Hold: true))).Order;
        var result = await db.Orders.VoidItemAsync(order.Id, order.Version, order.Lines.Single(l => l.IsHeld).Id, 2, "", r.Waiter.Id);
        Assert.Empty(result.TicketIds);
        Assert.Equal("Soup", Assert.Single(result.Order.Lines).ProductName);
        await using var ctx = await db.Factory.CreateDbContextAsync();
        Assert.Equal(0, await ctx.OrderVoids.CountAsync());

        // What was sent still needs one; an order with nothing but held items doesn't.
        await Assert.ThrowsAsync<BusinessRuleException>(() => db.Orders.CancelAsync(order.Id, result.Order.Version, "Left", r.Waiter.Id));
        var held = (await r.SeatAsync(r.T2, new CheckoutLine(r.Steak.Id, 1, Course: Course.Main, Hold: true))).Order;
        Assert.Equal(OrderStatus.Cancelled, (await db.Orders.CancelAsync(held.Id, held.Version, "Left", r.Waiter.Id)).Order.Status);
    }

    [Fact]
    public async Task Without_the_feature_everything_goes_at_once()
    {
        await using var r = await Restaurant.OpenAsync();
        await r.Db.Features.SaveAsync(new FeatureChoices(Venue.Restaurant, new Dictionary<Feature, bool?> { [Feature.Courses] = false }), r.Db.Admin.Id);
        var result = await r.SeatAsync(r.T1, new CheckoutLine(r.Steak.Id, 1, Course: Course.Main, Hold: true));
        Assert.False(result.Order.Lines[0].IsHeld);
        Assert.Single(result.TicketIds);
    }

    [Fact]
    public void A_ticket_lists_the_courses_in_the_order_they_are_served()
    {
        var ticket = new KitchenTicket
        {
            CallName = "Table 4", ServerName = "Walid", Kind = TicketKind.Fire,
            Lines =
            [
                new() { ProductName = "Steak", Quantity = 1, Course = Course.Main },
                new() { ProductName = "Soup", Quantity = 2, Course = Course.Starter },
                new() { ProductName = "Bread", Quantity = 1 },
            ],
        };
        var lines = KitchenTicketFormatter.Format(ticket, "Kitchen", null, 32, "en").ToList();
        int At(string part) => lines.FindIndex(l => l.Contains(part));
        Assert.True(At("FIRE") >= 0 && At("Walid") >= 0);
        Assert.True(At("Bread") < At("- Starter -") && At("- Starter -") < At("Soup") && At("Soup") < At("- Main -") && At("- Main -") < At("Steak"));
    }
}

public class WaiterAndPinTests
{
    [Fact]
    public async Task A_waiter_takes_orders_but_no_payments_and_runs_no_drawer()
    {
        await using var r = await Restaurant.OpenAsync();
        var order = (await r.SeatAsync(r.T1, new CheckoutLine(r.Cola.Id, 1))).Order;
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Sales.CompleteSaleAsync(new CheckoutRequest
        {
            UserId = r.Waiter.Id, OrderId = order.Id, OrderVersion = order.Version, Lines = [], Payments = [new PaymentInput(PaymentMethod.Cash, 50m)],
        }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Shifts.OpenShiftAsync(r.Waiter.Id, 100m));
        var drawer = await r.Db.OpenShiftAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Shifts.TakeOverAsync(drawer.Id, r.Waiter.Id));
        await r.PayAsync(order, shiftId: drawer.Id);
    }

    [Fact]
    public async Task Each_servers_card_tips_are_listed_and_paid_out_together()
    {
        await using var r = await Restaurant.OpenAsync();
        var shift = await r.Db.OpenShiftAsync();
        async Task Tip(DiningTable table, decimal tip, int? server = null)
        {
            var order = (await r.SeatAsync(table, new CheckoutLine(r.Steak.Id, 1))).Order;
            if (server is not null) order = await r.Db.Orders.SetServiceAsync(order.Id, order.Version, 2, server);
            await r.PayAsync(order, new PaymentInput(PaymentMethod.Card, 24.20m, Tip: tip), shift.Id);
        }
        await Tip(r.T1, 3m);
        await Tip(r.T1, 2m);
        await Tip(r.T2, 4m, r.Db.Manager.Id);

        var closed = await r.Db.Shifts.CloseShiftAsync(shift.Id, 91m, null);
        Assert.Equal([("Walid Waiter", 5m), ("Morgan Manager", 4m)], closed.TipsByServer.Select(t => (t.Name, t.Amount)));
        Assert.Equal((9m, 91m), (Assert.Single(closed.CashMovements).Amount, closed.ExpectedCash));
    }

    [Fact]
    public async Task Managers_look_after_waiter_accounts()
    {
        await using var r = await Restaurant.OpenAsync(); // whose waiter the manager made
        await r.Db.Users.ResetPasswordAsync(r.Waiter.Id, "another1", r.Db.Manager.Id);
        await r.Db.Users.SetPinAsync(r.Waiter.Id, "2580", r.Db.Manager.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Users.SetPinAsync(r.Db.Admin.Id, "258013", r.Db.Manager.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => r.Db.Users.SetPinAsync(r.Db.Cashier.Id, "2580", r.Waiter.Id));
    }

    [Fact]
    public async Task A_pin_signs_its_owner_in_and_stops_working_after_a_few_wrong_tries()
    {
        await using var db = await TestDatabase.CreateAsync();
        var users = db.Users;
        await Assert.ThrowsAsync<BusinessRuleException>(() => users.SetOwnPinAsync(db.Cashier.Id, "wrong", "2580"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => users.SetOwnPinAsync(db.Cashier.Id, "secret1", "258"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => users.SetOwnPinAsync(db.Cashier.Id, "secret1", "25a0"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => users.SetOwnPinAsync(db.Cashier.Id, "secret1", "1111"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => users.SetOwnPinAsync(db.Manager.Id, "secret2", "2580")); // managers: 6 digits
        Assert.Null(await users.AuthenticatePinAsync(db.Cashier.Id, "2580")); // none yet

        await users.SetOwnPinAsync(db.Cashier.Id, "secret1", "2580");
        Assert.Equal("cashier", Assert.Single(await users.GetPinUsersAsync()).Username);
        Assert.Equal(db.Cashier.Id, (await users.AuthenticatePinAsync(db.Cashier.Id, "2580"))!.Id);

        for (var i = 0; i < UserService.MaxPinFailures; i++) Assert.Null(await users.AuthenticatePinAsync(db.Cashier.Id, "0000"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => users.AuthenticatePinAsync(db.Cashier.Id, "2580")); // the right one, too late
        Assert.NotNull(await users.AuthenticateAsync("cashier", "secret1"));
        Assert.NotNull(await users.AuthenticatePinAsync(db.Cashier.Id, "2580"));

        await users.SetOwnPinAsync(db.Cashier.Id, "secret1", null);
        Assert.Empty(await users.GetPinUsersAsync());
    }

    [Fact]
    public async Task A_short_pin_doesnt_come_along_to_a_managers_account()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Users.SetPinAsync(db.Cashier.Id, "2580", db.Admin.Id);
        var cashier = (await db.Users.GetAllAsync()).Single(u => u.Id == db.Cashier.Id);
        cashier.Role = UserRole.Manager;
        await db.Users.SaveAsync(cashier, null, db.Admin.Id);
        Assert.Empty(await db.Users.GetPinUsersAsync());
    }
}
