using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using UniPos.Data.Services;

namespace UniPos.Tests;

/// <summary>Ingredients, recipes, the waste log and buying ingredients, against a real database.</summary>
public class RecipeTests
{
    /// <summary>
    /// A kitchen (no tax): a burger of a bun, 150 g of beef and 20 g of onions, with the options "Extra beef" (+75 g) and "No
    /// onions" (−20 g); a counted can of cola; a combo of both. Beef costs $10 a kg, onions $1 a kg, buns $0.25 each.
    /// </summary>
    private sealed record Kitchen(TestDatabase Db, Ingredient Beef, Ingredient Onions, Ingredient Bun, Product Burger, Product Cola, Product Combo, int ExtraBeef, int NoOnions)
        : IAsyncDisposable
    {
        public async Task<decimal> StockAsync(Ingredient ingredient) =>
            (await Db.Ingredients.GetAsync(includeInactive: true)).Single(i => i.Id == ingredient.Id).Stock;

        public CheckoutRequest Sale(params CheckoutLine[] lines) =>
            new() { UserId = Db.Cashier.Id, Lines = lines, Payments = [new PaymentInput(PaymentMethod.Cash, 500m)] };

        public async Task SwitchAsync(bool recipes) => await Db.Features.SaveAsync(
            new FeatureChoices(Venue.Restaurant, new Dictionary<Feature, bool?> { [Feature.Recipes] = recipes, [Feature.Combos] = true }), Db.Admin.Id);

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private static async Task<Kitchen> SetUpAsync()
    {
        var db = await TestDatabase.CreateAsync(s =>
        {
            s.TaxRate = 0;
            s.LbpEnabled = false;
        });
        await db.Features.SaveAsync(new FeatureChoices(Venue.Restaurant, new Dictionary<Feature, bool?> { [Feature.Combos] = true }), db.Admin.Id);
        Task<Ingredient> Ingredient(string name, IngredientUnit unit, string pack, decimal size, decimal cost, decimal stock) =>
            db.Ingredients.SaveAsync(new Ingredient { Name = name, Unit = unit, PackName = pack, PackSize = size, PackCost = cost }, stock, db.Manager.Id);
        var beef = await Ingredient("Beef", IngredientUnit.Gram, "Tray", 5000m, 50m, 1000m);
        var onions = await Ingredient("Onions", IngredientUnit.Gram, "Bag", 10_000m, 10m, 500m);
        var bun = await Ingredient("Bun", IngredientUnit.Piece, "Box", 24m, 6m, 10m);

        var food = await db.Categories.SaveAsync(new Category { Name = "Food" });
        var extras = await db.Modifiers.SaveGroupAsync(new ModifierGroup
        {
            Name = "Extras", MaxChoices = 0, Options = [new Modifier { Name = "Extra beef", Price = 2m }, new Modifier { Name = "No onions" }],
        });
        var (extraBeef, noOnions) = (extras.Options[0].Id, extras.Options[1].Id);
        var burger = await db.Products.SaveAsync(new Product
        {
            Name = "Burger", CategoryId = food.Id, Price = 8m, Cost = 5m, ModifierGroups = [new ProductModifierGroup { ModifierGroupId = extras.Id }],
        }, db.Admin.Id);
        var cola = await db.Products.SaveAsync(new Product { Name = "Cola", CategoryId = food.Id, Price = 2m, Cost = 1m, TrackStock = true, StockQuantity = 5 }, db.Admin.Id);
        var combo = await db.Products.SaveAsync(new Product
        {
            Name = "Meal", CategoryId = food.Id, Price = 9m, IsCombo = true,
            ComboParts = [new ComboPart { Name = "Main", Choices = [new ComboChoice { ProductId = burger.Id }] }, new ComboPart { Name = "Drink", Choices = [new ComboChoice { ProductId = cola.Id }] }],
        }, db.Admin.Id);

        await db.Recipes.SaveAsync(new RecipeTarget(burger.Id, false), [(bun.Id, 1m), (beef.Id, 150m), (onions.Id, 20m)]);
        await db.Recipes.SaveAsync(new RecipeTarget(extraBeef, true), [(beef.Id, 75m)]);
        await db.Recipes.SaveAsync(new RecipeTarget(noOnions, true), [(onions.Id, -20m)]);
        return new Kitchen(db, beef, onions, bun, burger, cola, combo, extraBeef, noOnions);
    }

    // ---- Selling -------------------------------------------------------------------------------------

    [Fact]
    public async Task A_sale_takes_what_the_recipe_and_the_options_use()
    {
        await using var k = await SetUpAsync();
        var sale = await k.Db.Sales.CompleteSaleAsync(k.Sale(
            new CheckoutLine(k.Burger.Id, 2, Options: [k.ExtraBeef]), new CheckoutLine(k.Burger.Id, 1, Options: [k.NoOnions])));

        Assert.Equal((400m, 460m, 7m), (await k.StockAsync(k.Beef), await k.StockAsync(k.Onions), await k.StockAsync(k.Bun)));
        // One movement for each ingredient, with the receipt's number.
        var moved = (await k.Db.Ingredients.GetMovementsAsync(k.Beef.Id)).First();
        Assert.Equal((-600m, 400m, StockMovementType.Sale, sale.ReceiptNumber), (moved.QuantityChange, moved.QuantityAfter, moved.Type, moved.Reference));
        // 1.50 of beef, 0.25 for the bun, 0.02 of onions; the extra beef is 0.75 more.
        Assert.Equal([2.52m, 1.77m], sale.Lines.Select(l => l.UnitCost));
    }

    [Fact]
    public async Task Items_in_a_combo_use_their_own_recipe_and_options()
    {
        await using var k = await SetUpAsync();
        var choices = k.Combo.ComboParts.OrderBy(p => p.SortOrder).Select(p => p.Choices[0].Id).ToList();
        await k.Db.Sales.CompleteSaleAsync(k.Sale(
            new CheckoutLine(k.Combo.Id, 2, Combo: [new ComboPick(choices[0], [k.NoOnions]), new ComboPick(choices[1], [])])));

        Assert.Equal((700m, 500m, 8m), (await k.StockAsync(k.Beef), await k.StockAsync(k.Onions), await k.StockAsync(k.Bun)));
        Assert.Equal(3, (await k.Db.GetItemAsync(k.Cola.Id)).StockQuantity);
    }

    [Fact]
    public async Task A_sale_is_never_stopped_by_an_ingredient_that_ran_out()
    {
        await using var k = await SetUpAsync();
        await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 12)));
        Assert.Equal(-2m, await k.StockAsync(k.Bun));
        Assert.Equal(2, (await k.Db.Ingredients.GetSummaryAsync()).BelowZero); // beef too
    }

    [Fact]
    public async Task An_open_order_takes_its_ingredients_once_when_it_is_paid()
    {
        await using var k = await SetUpAsync();
        var order = (await k.Db.Orders.SaveAsync(new OrderRound
        {
            UserId = k.Db.Cashier.Id, Label = "Rami", NewLines = [new CheckoutLine(k.Burger.Id, 1, Options: [k.ExtraBeef])],
        })).Order;
        Assert.Equal(1000m, await k.StockAsync(k.Beef));

        await k.Db.Sales.CompleteSaleAsync(new CheckoutRequest
        {
            UserId = k.Db.Cashier.Id, OrderId = order.Id, OrderVersion = order.Version, Lines = [], Payments = [new PaymentInput(PaymentMethod.Cash, 500m)],
        });
        Assert.Equal(775m, await k.StockAsync(k.Beef));
    }

    [Fact]
    public async Task A_voided_or_deleted_sale_puts_back_what_it_took_even_after_the_recipe_changed()
    {
        await using var k = await SetUpAsync();
        var voided = await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 1)));
        var deleted = await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 2)));
        await k.Db.Recipes.SaveAsync(new RecipeTarget(k.Burger.Id, false), [(k.Beef.Id, 999m)]);

        await k.Db.Sales.VoidSaleAsync(voided.Id, k.Db.Manager.Id, "Wrong table");
        await k.Db.Sales.DeleteSaleAsync(deleted.Id, k.Db.Manager.Id);
        Assert.Equal((1000m, 500m, 10m), (await k.StockAsync(k.Beef), await k.StockAsync(k.Onions), await k.StockAsync(k.Bun)));

        // Deleting the voided one later doesn't put it back a second time.
        await k.Db.Sales.DeleteSaleAsync(voided.Id, k.Db.Manager.Id);
        Assert.Equal(1000m, await k.StockAsync(k.Beef));
    }

    [Fact]
    public async Task A_refund_puts_nothing_back_because_the_food_was_made()
    {
        await using var k = await SetUpAsync();
        var shift = await k.Db.OpenShiftAsync();
        var sale = await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 1)) with { ShiftId = shift.Id });
        await k.Db.Returns.ProcessReturnAsync(new ReturnRequest
        {
            SaleId = sale.Id, UserId = k.Db.Manager.Id, ShiftId = shift.Id, Lines = [new ReturnLineRequest(sale.Lines[0].Id, 1)],
        });
        Assert.Equal(850m, await k.StockAsync(k.Beef));
    }

    [Fact]
    public async Task Two_tills_selling_at_once_both_count()
    {
        await using var k = await SetUpAsync();
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 1)))));
        Assert.Equal((400m, 6m), (await k.StockAsync(k.Beef), await k.StockAsync(k.Bun)));
    }

    // ---- Recipes and cost ---------------------------------------------------------------------------

    [Fact]
    public async Task The_cost_of_an_item_follows_its_ingredients_and_cannot_be_typed()
    {
        await using var k = await SetUpAsync();
        Assert.Equal(1.77m, (await k.Db.GetItemAsync(k.Burger.Id)).Cost);

        var beef = (await k.Db.Ingredients.GetAsync("beef")).Single();
        beef.PackCost = 100m; // $20 a kg
        await k.Db.Ingredients.SaveAsync(beef, 0, k.Db.Manager.Id);
        Assert.Equal(3.27m, (await k.Db.GetItemAsync(k.Burger.Id)).Cost);

        var burger = (await k.Db.Products.GetAsync(k.Burger.Id))!;
        Assert.Equal([1.50m, 0m], burger.ModifierGroups[0].ModifierGroup!.Options.OrderBy(o => o.SortOrder).Select(o => o.Cost));
        burger.Cost = 0.10m;
        Assert.Equal(3.27m, (await k.Db.Products.SaveAsync(burger, k.Db.Admin.Id)).Cost);

        var row = (await k.Db.Recipes.GetAllAsync()).Single(r => r.Name == "Burger");
        Assert.Equal((true, 40.9m), (row.HasRecipe, row.FoodCostPercent));
        Assert.Contains(new RecipeTarget(k.Burger.Id, false), await k.Db.Recipes.GetCostedAsync());
    }

    [Fact]
    public async Task An_item_is_counted_or_has_a_recipe_never_both()
    {
        await using var k = await SetUpAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Recipes.SaveAsync(new RecipeTarget(k.Cola.Id, false), [(k.Beef.Id, 1m)]));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Recipes.SaveAsync(new RecipeTarget(k.Combo.Id, false), [(k.Beef.Id, 1m)]));
        Assert.DoesNotContain(await k.Db.Recipes.GetAllAsync(), r => r.Name is "Cola" or "Meal");

        var burger = (await k.Db.Products.GetAsync(k.Burger.Id))!;
        burger.TrackStock = true;
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Products.SaveAsync(burger, k.Db.Admin.Id));
        await k.Db.Recipes.SaveAsync(new RecipeTarget(k.Burger.Id, false), []);
        Assert.True((await k.Db.Products.SaveAsync(burger, k.Db.Admin.Id)).TrackStock);
    }

    [Fact]
    public async Task A_recipe_refuses_amounts_that_make_no_sense()
    {
        await using var k = await SetUpAsync();
        var burger = new RecipeTarget(k.Burger.Id, false);
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Recipes.SaveAsync(burger, [(k.Beef.Id, 0m)]));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Recipes.SaveAsync(burger, [(k.Beef.Id, -5m)])); // only options take out
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Recipes.SaveAsync(burger, [(k.Beef.Id, 5m), (k.Beef.Id, 6m)]));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Recipes.SaveAsync(burger, [(987_654, 5m)]));
        Assert.Equal(3, (await k.Db.Recipes.GetLinesAsync(burger)).Count);
    }

    [Fact]
    public async Task Switched_off_recipes_are_kept_and_catch_up_when_they_come_back()
    {
        await using var k = await SetUpAsync();
        await k.SwitchAsync(recipes: false);
        await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 1)));
        Assert.Equal(1000m, await k.StockAsync(k.Beef));
        var burger = (await k.Db.Products.GetAsync(k.Burger.Id))!;
        burger.Cost = 4m; // typed, as there is no recipe to follow now
        Assert.Equal(4m, (await k.Db.Products.SaveAsync(burger, k.Db.Admin.Id)).Cost);
        Assert.Empty(await k.Db.Recipes.GetCostedAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Ingredients.SaveAsync(new Ingredient { Name = "Cheese" }, 0, k.Db.Manager.Id));

        await k.SwitchAsync(recipes: true);
        Assert.Equal(1.77m, (await k.Db.GetItemAsync(k.Burger.Id)).Cost);
    }

    // ---- Ingredients --------------------------------------------------------------------------------

    [Fact]
    public async Task Stock_is_received_counted_and_corrected_with_a_history()
    {
        await using var k = await SetUpAsync();
        await k.Db.Ingredients.AdjustAsync(k.Onions.Id, 2500.5m, StockMovementType.PurchaseReceipt, "Market", k.Db.Manager.Id);
        await k.Db.Ingredients.CountAsync(k.Onions.Id, 2900m, null, k.Db.Manager.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Ingredients.CountAsync(k.Onions.Id, -1m, null, k.Db.Manager.Id));

        var history = await k.Db.Ingredients.GetMovementsAsync(k.Onions.Id);
        Assert.Equal([-100.5m, 2500.5m, 500m], history.Select(m => m.QuantityChange));
        Assert.Equal([StockMovementType.StockCount, StockMovementType.PurchaseReceipt, StockMovementType.InitialStock], history.Select(m => m.Type));
        Assert.Equal(2900m, await k.StockAsync(k.Onions));
    }

    [Fact]
    public async Task An_ingredient_in_use_keeps_its_unit_and_is_switched_off_rather_than_deleted()
    {
        await using var k = await SetUpAsync();
        var beef = (await k.Db.Ingredients.GetAsync("beef")).Single();
        beef.Unit = IngredientUnit.Piece;
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Ingredients.SaveAsync(beef, 0, k.Db.Manager.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Ingredients.DeleteAsync(beef.Id)); // in two recipes
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            k.Db.Ingredients.SaveAsync(new Ingredient { Name = "BEEF" }, 0, k.Db.Manager.Id)); // the name is taken

        await k.Db.Recipes.SaveAsync(new RecipeTarget(k.Burger.Id, false), []);
        await k.Db.Recipes.SaveAsync(new RecipeTarget(k.ExtraBeef, true), []);
        Assert.False(await k.Db.Ingredients.DeleteAsync(beef.Id)); // it has a history
        Assert.DoesNotContain(await k.Db.Ingredients.GetAsync(), i => i.Id == beef.Id);

        var unused = await k.Db.Ingredients.SaveAsync(new Ingredient { Name = "Saffron" }, 0, k.Db.Manager.Id);
        Assert.True(await k.Db.Ingredients.DeleteAsync(unused.Id));
    }

    // ---- Waste --------------------------------------------------------------------------------------

    [Fact]
    public async Task Waste_takes_stock_with_its_cost_and_can_be_taken_back_once()
    {
        await using var k = await SetUpAsync();
        Task<WasteEntry> Record(int? ingredient, int? product, decimal quantity) =>
            k.Db.Waste.RecordAsync(new WasteRequest(ingredient, product, quantity, WasteReason.Dropped, null, k.Db.Manager.Id));

        var beef = await Record(k.Beef.Id, null, 200m);
        var burgers = await Record(null, k.Burger.Id, 2m);
        var colas = await Record(null, k.Cola.Id, 1m);
        Assert.Equal((2m, 3.54m, 1m), (beef.Cost, burgers.Cost, colas.Cost));
        Assert.Equal((500m, 8m, 4), (await k.StockAsync(k.Beef), await k.StockAsync(k.Bun), (await k.Db.GetItemAsync(k.Cola.Id)).StockQuantity));
        Assert.Equal(3, (await k.Db.Waste.GetAsync(DateTime.Today, DateTime.Today.AddDays(1))).Count);

        await k.Db.Waste.UndoAsync(burgers.Id, k.Db.Manager.Id);
        await k.Db.Waste.UndoAsync(colas.Id, k.Db.Manager.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Waste.UndoAsync(burgers.Id, k.Db.Manager.Id));
        Assert.Equal((800m, 10m, 5), (await k.StockAsync(k.Beef), await k.StockAsync(k.Bun), (await k.Db.GetItemAsync(k.Cola.Id)).StockQuantity));
        Assert.Equal([beef.Id], (await k.Db.Waste.GetAsync(DateTime.Today, DateTime.Today.AddDays(1))).Select(w => w.Id));
    }

    [Fact]
    public async Task Waste_needs_one_thing_and_a_real_quantity()
    {
        await using var k = await SetUpAsync();
        var good = new WasteRequest(k.Beef.Id, null, 10m, WasteReason.Expired, null, k.Db.Manager.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Waste.RecordAsync(good with { IngredientId = null }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Waste.RecordAsync(good with { ProductId = k.Burger.Id }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Waste.RecordAsync(good with { Quantity = 0m }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Waste.RecordAsync(good with { IngredientId = null, ProductId = k.Burger.Id, Quantity = 1.5m }));
        await Assert.ThrowsAsync<BusinessRuleException>(() => k.Db.Waste.RecordAsync(good with { IngredientId = null, ProductId = k.Combo.Id, Quantity = 1m }));
        Assert.Equal(1000m, await k.StockAsync(k.Beef));
    }

    // ---- Purchase orders ----------------------------------------------------------------------------

    [Fact]
    public async Task Packs_ordered_from_a_supplier_come_into_stock_in_the_ingredients_unit()
    {
        await using var k = await SetUpAsync();
        var supplier = await k.Db.Suppliers.SaveAsync(new Supplier { Name = "Butcher" });
        var po = await k.Db.PurchaseOrders.SaveAsync(new PurchaseOrder
        {
            SupplierId = supplier.Id,
            Lines =
            [
                new PurchaseOrderLine { IngredientId = k.Beef.Id, QuantityOrdered = 2, UnitCost = 100m },
                new PurchaseOrderLine { ProductId = k.Cola.Id, QuantityOrdered = 10, UnitCost = 0.90m },
            ],
        }, k.Db.Manager.Id);
        var beef = po.Lines.Single(l => l.IngredientId is not null);
        Assert.Equal((5000m, "Beef", 209m), (beef.PackSize, beef.ItemName, po.Total));
        await k.Db.PurchaseOrders.MarkOrderedAsync(po.Id);

        // The tray got smaller since the order: what was ordered comes in, and its price is per gram.
        var now = (await k.Db.Ingredients.GetAsync("beef")).Single();
        now.PackSize = 2500m;
        await k.Db.Ingredients.SaveAsync(now, 0, k.Db.Manager.Id);

        po = await k.Db.PurchaseOrders.ReceiveAsync(po.Id, po.Lines.ToDictionary(l => l.Id, l => l.QuantityOrdered), k.Db.Manager.Id);
        Assert.Equal(PurchaseOrderStatus.Received, po.Status);
        Assert.Equal(11_000m, await k.StockAsync(k.Beef));
        Assert.Equal(50m, (await k.Db.Ingredients.GetAsync("beef")).Single().PackCost);
        Assert.Equal(3.27m, (await k.Db.GetItemAsync(k.Burger.Id)).Cost); // at $20 a kg
        Assert.Equal(15, (await k.Db.GetItemAsync(k.Cola.Id)).StockQuantity);
    }

    // ---- The food cost report --------------------------------------------------------------------------

    [Fact]
    public async Task The_food_cost_adds_waste_and_what_was_missing_to_what_the_recipes_say()
    {
        await using var k = await SetUpAsync();
        var (from, to) = (DateTime.Today, DateTime.Today.AddDays(1));
        await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 2))); // 300 g of beef, 40 g of onions, 2 buns
        var voided = await k.Db.Sales.CompleteSaleAsync(k.Sale(new CheckoutLine(k.Burger.Id, 1)));
        await k.Db.Sales.VoidSaleAsync(voided.Id, k.Db.Manager.Id, "Wrong table");
        await k.Db.Waste.RecordAsync(new WasteRequest(k.Beef.Id, null, 100m, WasteReason.Expired, null, k.Db.Manager.Id)); // $1
        await k.Db.Waste.RecordAsync(new WasteRequest(null, k.Burger.Id, 1m, WasteReason.Mistake, null, k.Db.Manager.Id)); // $1.77
        var mistake = await k.Db.Waste.RecordAsync(new WasteRequest(k.Bun.Id, null, 4m, WasteReason.Dropped, null, k.Db.Manager.Id));
        await k.Db.Waste.UndoAsync(mistake.Id, k.Db.Manager.Id);
        await k.Db.Ingredients.CountAsync(k.Beef.Id, 400m, null, k.Db.Manager.Id); // 450 on paper: 50 g missing, $0.50

        var food = (await k.Db.Reports.GetSalesReportAsync(from, to)).FoodCost;
        Assert.Equal((16m, 3.54m, 2.77m, 0.50m, 6.81m), (food.Sales, food.Items, food.Waste, food.Missing, food.Total));
        Assert.Equal((22.1m, 42.6m), (food.ItemsPercent, food.TotalPercent));
        Assert.Equal([(WasteReason.Mistake, 1.77m), (WasteReason.Expired, 1m)],
            food.WasteByReason.Select(w => (Enum.GetValues<WasteReason>().Single(r => Loc.EnumText(r) == w.Name), w.Amount)));
        var beef = food.Ingredients[0];
        Assert.Equal(("Beef", 300m, 250m, -50m, 0m), (beef.Name, beef.Used, beef.Wasted, beef.Difference, beef.Bought));
        Assert.Equal((3m, 2.50m, -0.50m, 6m), (beef.UsedCost, beef.WastedCost, beef.DifferenceCost, beef.Cost));
        Assert.Equal(2m, food.Ingredients.Single(i => i.Name == "Bun").Used); // the opening stock and the voided sale don't count

        // Beef doubles in price: what was used before still cost what it did then.
        var bought = (await k.Db.Ingredients.GetAsync("beef")).Single();
        bought.PackCost = 100m;
        await k.Db.Ingredients.SaveAsync(bought, 0, k.Db.Manager.Id);
        Assert.Equal(6m, (await k.Db.Reports.GetSalesReportAsync(from, to)).FoodCost.Ingredients[0].Cost);

        // The day before has nothing to say.
        Assert.True((await k.Db.Reports.GetSalesReportAsync(from.AddDays(-1), from)).FoodCost.IsEmpty);
    }
}
