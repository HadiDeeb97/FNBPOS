namespace UniPos.Core.Text;

/// <summary>How an ingredient is bought, in words.</summary>
public static class PackText
{
    /// <summary>"Bag, 25 kg"; just "25 kg" when the pack has no name.</summary>
    public static string Describe(string? packName, decimal packSize, IngredientUnit unit)
    {
        var size = QuantityText.Format(packSize, unit);
        return string.IsNullOrWhiteSpace(packName) ? size : $"{packName}, {size}";
    }
}
