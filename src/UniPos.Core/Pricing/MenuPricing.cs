using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Menu;

namespace UniPos.Core.Pricing;

/// <summary>What the menu charges for one, options included.</summary>
/// <param name="RegularPrice">The normal price when a happy hour made it cheaper, else null.</param>
/// <param name="RuleName">That happy hour.</param>
public sealed record MenuPrice(decimal Price, decimal? RegularPrice = null, string? RuleName = null);

/// <summary>
/// The menu's prices at one moment, for one way of serving: takeaway and delivery prices, happy hours, and what is served
/// then. The register shows these prices and checkout works them out again with the same code, so they always agree.
/// </summary>
/// <param name="unit">What the store's prices are rounded to (see <see cref="StoreSettings.PriceUnit"/>).</param>
public sealed class MenuPricing(FeatureSet features, IReadOnlyList<TimeRule> rules, OrderType orderType, DateTime at, MoneyUnit unit = default)
{
    private readonly IReadOnlyList<TimeRule> _rules = features.HappyHour ? rules : [];

    /// <summary>The price of the item by itself for this way of serving, before any happy hour.</summary>
    public decimal BasePrice(Product product) => features.OrderTypePrices
        ? orderType switch
        {
            OrderType.Takeaway => product.TakeawayPrice ?? product.Price,
            OrderType.Delivery => product.DeliveryPrice ?? product.Price,
            _ => product.Price,
        }
        : product.Price;

    /// <summary>
    /// The price with <paramref name="extras"/> (options, or what was picked in a combo). When several happy hours run at
    /// once the customer gets the lowest price; they never add up. A percentage comes off everything, a fixed price
    /// replaces the item's own price and the extras are added to it.
    /// </summary>
    public MenuPrice Price(Product product, decimal extras)
    {
        var regular = unit.Round(BasePrice(product) + extras);
        var best = new MenuPrice(regular);
        foreach (var rule in _rules)
        {
            if (rule.Kind == TimeRuleKind.OnlyThen || !TimeRules.Covers(rule, product) || !TimeRules.IsRunning(rule, at)) continue;
            var price = rule.Kind == TimeRuleKind.PercentOff
                ? unit.Round(regular * (100m - Math.Clamp(rule.Value, 0m, 100m)) / 100m)
                : unit.Round(rule.Value + extras);
            if (price < best.Price) best = new MenuPrice(price, regular, rule.Name);
        }
        return best;
    }

    public MenuPrice Price(Product product) => Price(product, 0m);

    public MenuPrice Price(Product product, IEnumerable<Modifier> options) => Price(product, options.Sum(o => o.Price));

    public MenuPrice Price(Product combo, IEnumerable<PickedPart> parts) => Price(combo, parts.Sum(p => p.Extra));

    /// <summary>Why the item isn't served now ("Breakfast: 07:00 – 11:00"), or null when it is.</summary>
    public string? NotServed(Product product) => TimeRules.NotServed(product, _rules, at);
}
