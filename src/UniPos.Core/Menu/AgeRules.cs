using UniPos.Core.Entities;

namespace UniPos.Core.Menu;

/// <summary>Which items are only for customers old enough.</summary>
public static class AgeRules
{
    /// <summary>Marked itself or through its category. The item must come with its category.</summary>
    public static bool IsRestricted(Product product) => product.AgeRestricted || product.Category is { AgeRestricted: true };

    /// <summary>The same, for a combo with any such item picked in it.</summary>
    public static bool IsRestricted(Product product, IEnumerable<PickedPart> parts) =>
        IsRestricted(product) || parts.Any(p => IsRestricted(p.Product));
}
