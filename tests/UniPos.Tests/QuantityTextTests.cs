using System.Globalization;
using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Menu;
using UniPos.Core.Text;

namespace UniPos.Tests;

/// <summary>Quantities of ingredients as they are typed and shown, and what recipes add up to.</summary>
public class QuantityTextTests : IDisposable
{
    private readonly CultureInfo _before = CultureInfo.CurrentCulture;

    public QuantityTextTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
    public void Dispose() => CultureInfo.CurrentCulture = _before;

    [Theory]
    [InlineData("250", IngredientUnit.Gram, "250")]
    [InlineData("250 g", IngredientUnit.Gram, "250")]
    [InlineData("2.5kg", IngredientUnit.Gram, "2500")]
    [InlineData("2.5 KG", IngredientUnit.Gram, "2500")]
    [InlineData("1,200", IngredientUnit.Gram, "1200")]     // grouped, as it is shown
    [InlineData("1,5 kg", IngredientUnit.Gram, "1500")]    // one and a half, never fifteen
    [InlineData("1,200.5", IngredientUnit.Gram, "1200.5")]
    [InlineData("-20 g", IngredientUnit.Gram, "-20")]
    [InlineData("−20", IngredientUnit.Gram, "-20")]
    [InlineData("1.5 l", IngredientUnit.Millilitre, "1500")]
    [InlineData("33 cl", IngredientUnit.Millilitre, "330")]
    [InlineData("12 pcs", IngredientUnit.Piece, "12")]
    [InlineData("٢٫٥ كغ", IngredientUnit.Gram, "2500")]
    public void A_quantity_is_read_however_it_is_typed(string text, IngredientUnit unit, string expected)
    {
        Assert.True(QuantityText.TryParse(text, unit, out var quantity));
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), quantity);
    }

    [Theory]
    [InlineData("", IngredientUnit.Gram)]
    [InlineData("kg", IngredientUnit.Gram)]
    [InlineData("some", IngredientUnit.Gram)]
    [InlineData("2 l", IngredientUnit.Gram)]
    [InlineData("2 kg", IngredientUnit.Piece)]
    [InlineData("2 boxes", IngredientUnit.Piece)]
    public void Anything_else_is_refused(string text, IngredientUnit unit) => Assert.False(QuantityText.TryParse(text, unit, out _));

    [Theory]
    [InlineData("250", IngredientUnit.Gram, "250 g")]
    [InlineData("2500", IngredientUnit.Gram, "2.5 kg")]
    [InlineData("-1500", IngredientUnit.Millilitre, "-1.5 l")]
    [InlineData("1200", IngredientUnit.Piece, "1,200 pcs")]
    public void Large_amounts_are_shown_in_kilograms_and_litres(string quantity, IngredientUnit unit, string expected) =>
        Assert.Equal(expected, QuantityText.Format(decimal.Parse(quantity, CultureInfo.InvariantCulture), unit));

    [Theory]
    [InlineData("25000.125", IngredientUnit.Gram)]
    [InlineData("0.005", IngredientUnit.Millilitre)]
    [InlineData("1200", IngredientUnit.Piece)]
    public void What_an_edit_box_shows_reads_back_as_the_same_amount(string text, IngredientUnit unit)
    {
        var quantity = decimal.Parse(text, CultureInfo.InvariantCulture);
        Assert.True(QuantityText.TryParse(QuantityText.FormatExact(quantity, unit), unit, out var read));
        Assert.Equal(quantity, read);
    }

    [Fact]
    public void Options_add_to_a_recipe_and_never_take_out_more_than_is_in_it()
    {
        RecipeLine Line(int ingredient, decimal quantity) => new() { IngredientId = ingredient, Quantity = quantity };
        var used = RecipeRules.UsedByOne([Line(1, 100m), Line(2, 20m)], [Line(1, 50m), Line(2, -30m), Line(3, 5m)]);
        Assert.Equal(new Dictionary<int, decimal> { [1] = 150m, [3] = 5m }, used);
    }

    [Fact]
    public void Food_cost_is_a_share_of_the_price_without_tax()
    {
        Assert.Equal(30m, RecipeRules.FoodCostPercent(3m, 11m, taxRate: 10m, pricesIncludeTax: true));
        Assert.Equal(30m, RecipeRules.FoodCostPercent(3m, 10m, taxRate: 10m, pricesIncludeTax: false));
        Assert.Null(RecipeRules.FoodCostPercent(3m, 0m, 10m, true));
    }
}
