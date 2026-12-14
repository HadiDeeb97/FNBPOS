using UniPos.Core.Entities;

namespace UniPos.Core.Menu;

/// <summary>What recipes use and cost: the same sums for taking stock, the cost of an item and the waste log.</summary>
public static class RecipeRules
{
    /// <summary>
    /// What one item uses with its options, by ingredient. Options that use less ("No onions") never bring an ingredient
    /// below nothing.
    /// </summary>
    public static Dictionary<int, decimal> UsedByOne(IEnumerable<RecipeLine> item, IEnumerable<RecipeLine> options) =>
        item.Concat(options)
            .GroupBy(l => l.IngredientId)
            .Select(g => (g.Key, Quantity: g.Sum(l => l.Quantity)))
            .Where(x => x.Quantity > 0)
            .ToDictionary(x => x.Key, x => x.Quantity);

    /// <summary>
    /// What a recipe costs, to the cent. An option that only leaves things out costs nothing: the item keeps its full cost.
    /// </summary>
    public static decimal Cost(IEnumerable<(decimal Quantity, decimal UnitCost)> lines) =>
        Money.Round(Math.Max(0, lines.Sum(l => l.Quantity * l.UnitCost)));

    /// <summary>The cost as a share of the price without tax; null when it has no price.</summary>
    public static decimal? FoodCostPercent(decimal cost, decimal price, decimal taxRate, bool pricesIncludeTax)
    {
        var net = pricesIncludeTax ? price / (1 + taxRate / 100m) : price;
        return net > 0 ? Math.Round(cost / net * 100m, 1, MidpointRounding.AwayFromZero) : null;
    }
}
