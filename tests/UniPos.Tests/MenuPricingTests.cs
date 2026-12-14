using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;

namespace UniPos.Tests;

/// <summary>The pure rules behind happy hours, time menus, order type prices and combos.</summary>
public class MenuPricingTests
{
    private static readonly DateTime Friday = new(2026, 12, 11); // a Friday

    private static Product Beer => new() { Id = 1, CategoryId = 10, Name = "Beer", Price = 5m };

    private static TimeRule Rule(TimeRuleKind kind, decimal value, int from, int to, WeekDays days = WeekDays.All, int? category = 10, int? product = null, string name = "Happy hour") => new()
    {
        Name = name, Kind = kind, Value = value, StartMinute = from * 60, EndMinute = to * 60, Days = days,
        Targets = [new TimeRuleTarget { CategoryId = product is null ? category : null, ProductId = product }],
    };

    private static MenuPricing At(DateTime at, params TimeRule[] rules) => new(FeatureSet.All, rules, OrderType.EatIn, at);

    [Theory]
    [InlineData(16, 59, false)]
    [InlineData(17, 0, true)]
    [InlineData(18, 59, true)]
    [InlineData(19, 0, false)] // "until 19:00" ends at 19:00
    public void A_rule_runs_from_its_start_up_to_its_end(int hour, int minute, bool runs) =>
        Assert.Equal(runs, TimeRules.IsRunning(Rule(TimeRuleKind.PercentOff, 20, 17, 19), Friday.AddHours(hour).AddMinutes(minute)));

    [Fact]
    public void A_rule_past_midnight_belongs_to_the_day_it_starts_on()
    {
        var late = Rule(TimeRuleKind.PercentOff, 20, 22, 2, WeekDays.Friday);
        Assert.True(TimeRules.IsRunning(late, Friday.AddHours(23)));
        Assert.True(TimeRules.IsRunning(late, Friday.AddHours(25))); // Saturday 01:00
        Assert.False(TimeRules.IsRunning(late, Friday.AddHours(26))); // Saturday 02:00
        Assert.False(TimeRules.IsRunning(late, Friday.AddHours(1))); // Friday 01:00 is Thursday's night
        Assert.False(TimeRules.IsRunning(late, Friday.AddHours(47))); // Saturday 23:00
    }

    [Fact]
    public void The_same_start_and_end_is_the_whole_day_and_a_rule_switched_off_never_runs()
    {
        var day = Rule(TimeRuleKind.PercentOff, 20, 0, 0, WeekDays.Friday);
        Assert.True(TimeRules.IsRunning(day, Friday));
        Assert.True(TimeRules.IsRunning(day, Friday.AddHours(23.9)));
        Assert.False(TimeRules.IsRunning(day, Friday.AddDays(1)));
        day.IsActive = false;
        Assert.False(TimeRules.IsRunning(day, Friday));
    }

    [Fact]
    public void The_lowest_price_wins_and_rules_never_add_up()
    {
        var at = Friday.AddHours(18);
        var percent = Rule(TimeRuleKind.PercentOff, 20, 17, 19); // 5.00 -> 4.00
        var each = Rule(TimeRuleKind.FixedPrice, 3.50m, 17, 19, name: "Beer night");
        Assert.Equal(new MenuPrice(4m, 5m, "Happy hour"), At(at, percent).Price(Beer));
        Assert.Equal(new MenuPrice(3.50m, 5m, "Beer night"), At(at, percent, each).Price(Beer));
        Assert.Equal(new MenuPrice(3.50m, 5m, "Beer night"), At(at, each, percent).Price(Beer));
        Assert.Equal(new MenuPrice(5m), At(Friday.AddHours(20), percent, each).Price(Beer));

        // A "fixed price" above the normal one doesn't make the item dearer.
        Assert.Equal(new MenuPrice(5m), At(at, Rule(TimeRuleKind.FixedPrice, 6m, 17, 19)).Price(Beer));
    }

    [Fact]
    public void A_percentage_covers_the_options_and_a_fixed_price_adds_them()
    {
        var at = Friday.AddHours(18);
        Modifier[] large = [new() { Price = 1m }];
        Assert.Equal(4.80m, At(at, Rule(TimeRuleKind.PercentOff, 20, 17, 19)).Price(Beer, large).Price); // 6.00 - 20%
        Assert.Equal(4.00m, At(at, Rule(TimeRuleKind.FixedPrice, 3m, 17, 19)).Price(Beer, large).Price); // 3.00 + 1.00
    }

    [Fact]
    public void A_category_s_happy_hour_leaves_combos_alone_but_one_for_the_combo_counts()
    {
        var at = Friday.AddHours(18);
        var combo = new Product { Id = 2, CategoryId = 10, Name = "Beer & fries", Price = 8m, IsCombo = true };
        Assert.Equal(new MenuPrice(8m), At(at, Rule(TimeRuleKind.PercentOff, 50, 17, 19)).Price(combo));
        Assert.Equal(4m, At(at, Rule(TimeRuleKind.PercentOff, 50, 17, 19, product: 2)).Price(combo).Price);
        // A menu with its own hours does cover the combos in its category.
        Assert.NotNull(At(Friday.AddHours(12), Rule(TimeRuleKind.OnlyThen, 0, 7, 11)).NotServed(combo));
    }

    [Fact]
    public void An_item_in_several_menus_is_served_in_any_of_them()
    {
        var breakfast = Rule(TimeRuleKind.OnlyThen, 0, 7, 11, name: "Breakfast");
        var late = Rule(TimeRuleKind.OnlyThen, 0, 22, 23, name: "Late menu");
        Assert.Null(At(Friday.AddHours(8), breakfast, late).NotServed(Beer));
        Assert.Null(At(Friday.AddHours(22), breakfast, late).NotServed(Beer));
        var why = At(Friday.AddHours(12), breakfast, late).NotServed(Beer);
        Assert.Contains("Breakfast", why);
        Assert.Contains("Late menu", why);
        Assert.Equal(new MenuPrice(5m), At(Friday.AddHours(8), breakfast).Price(Beer)); // the price doesn't change
        Assert.Null(At(Friday.AddHours(12)).NotServed(Beer)); // in no menu: always
    }

    [Fact]
    public void Prices_by_order_type_fall_back_to_the_normal_price_and_the_happy_hour_comes_on_top()
    {
        var beer = Beer;
        beer.DeliveryPrice = 6m;
        var rule = Rule(TimeRuleKind.PercentOff, 50, 17, 19);
        MenuPricing For(OrderType type, FeatureSet? on = null, params TimeRule[] rules) => new(on ?? FeatureSet.All, rules, type, Friday.AddHours(18));
        Assert.Equal(5m, For(OrderType.EatIn).Price(beer).Price);
        Assert.Equal(5m, For(OrderType.Takeaway).Price(beer).Price);
        Assert.Equal(6m, For(OrderType.Delivery).Price(beer).Price);
        Assert.Equal(new MenuPrice(3m, 6m, "Happy hour"), For(OrderType.Delivery, null, rule).Price(beer));
        // Switched off: neither counts.
        var off = new FeatureSet(FeatureCatalog.All.Except([Feature.OrderTypePrices, Feature.HappyHour]));
        Assert.Equal(new MenuPrice(5m), For(OrderType.Delivery, off, rule).Price(beer));
        Assert.Null(For(OrderType.EatIn, off, Rule(TimeRuleKind.OnlyThen, 0, 7, 11)).NotServed(beer));
    }

    [Fact]
    public void A_combo_needs_exactly_one_item_for_each_part()
    {
        var size = new ModifierGroup { Id = 1, Name = "Size", MinChoices = 1, MaxChoices = 1, Options = [new() { Id = 5, Name = "Small", ModifierGroupId = 1 }, new() { Id = 6, Name = "Large", Price = 1m, ModifierGroupId = 1 }] };
        var burger = new Product { Id = 1, Name = "Burger", Cost = 3m };
        var gone = new Product { Id = 4, Name = "Old burger", IsActive = false };
        var cola = new Product { Id = 2, Name = "Cola", Cost = 1m, ModifierGroups = [new() { ModifierGroup = size }] };
        var juice = new Product { Id = 3, Name = "Juice", SoldOut = true };
        var combo = new Product
        {
            Id = 9, Name = "Meal", IsCombo = true, Price = 10m,
            ComboParts =
            [
                new() { Id = 1, Name = "Main", SortOrder = 0, Choices = [new() { Id = 11, Product = burger }, new() { Id = 12, Product = gone }] },
                new() { Id = 2, Name = "Drink", SortOrder = 1, Choices = [new() { Id = 21, Product = cola, ExtraPrice = 0.50m }, new() { Id = 22, Product = juice }] },
            ],
        };
        ComboPick main = new(11, []), drink = new(21, [6]);

        Assert.Null(ComboRules.Problem(combo, [drink, main]));
        Assert.NotNull(ComboRules.Problem(combo, [main])); // no drink
        Assert.NotNull(ComboRules.Problem(combo, [main, main, drink])); // two mains
        Assert.NotNull(ComboRules.Problem(combo, [main, new(21, [])])); // the drink's size is missing
        Assert.NotNull(ComboRules.Problem(combo, [main, new(22, [])])); // sold out
        Assert.NotNull(ComboRules.Problem(combo, [new(12, []), drink])); // off the menu
        Assert.NotNull(ComboRules.Problem(combo, [main, drink, new(99, [])])); // from somewhere else
        Assert.NotNull(ComboRules.Problem(new Product { Name = "Empty", IsCombo = true }, []));

        var parts = ComboRules.Resolve(combo, [drink, main]);
        Assert.Equal("Burger · Cola (Large)", ComboRules.Describe(parts));
        Assert.Equal(11.50m, At(Friday).Price(combo, parts).Price); // 10 + 0.50 for the cola + 1 for large
        Assert.Equal(4m, parts.Sum(p => p.Cost));
    }

    [Fact]
    public void An_item_for_adults_is_marked_itself_by_its_category_or_by_what_is_in_the_combo()
    {
        Assert.False(AgeRules.IsRestricted(Beer));
        Assert.True(AgeRules.IsRestricted(new Product { AgeRestricted = true }));
        Assert.True(AgeRules.IsRestricted(new Product { Category = new Category { AgeRestricted = true } }));
        var choice = new ComboChoice { Product = new Product { AgeRestricted = true } };
        Assert.True(AgeRules.IsRestricted(new Product { IsCombo = true }, [new PickedPart(0, new ComboPart(), choice, [])]));
    }
}
