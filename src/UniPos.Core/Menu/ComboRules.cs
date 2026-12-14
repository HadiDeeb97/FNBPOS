using UniPos.Core.Entities;
using UniPos.Core.Localization;

namespace UniPos.Core.Menu;

/// <summary>What the cashier picked for one part of a combo, with the options of that item (modifier ids).</summary>
public sealed record ComboPick(int ChoiceId, IReadOnlyList<int> Options);

/// <summary>A pick with everything it stands for.</summary>
public sealed record PickedPart(int Number, ComboPart Part, ComboChoice Choice, IReadOnlyList<Modifier> Options)
{
    public Product Product => Choice.Product!;

    /// <summary>What it adds to the combo's price: its own extra, and its options'.</summary>
    public decimal Extra => Choice.ExtraPrice + Options.Sum(o => o.Price);
    public decimal Cost => ModifierRules.Cost(Product, Options);
}

/// <summary>Checks what was picked in a combo: at the till while the cashier picks, and again when it is sold or sent.</summary>
public static class ComboRules
{
    public static IEnumerable<ComboPart> Parts(Product combo) => combo.ComboParts.OrderBy(p => p.SortOrder).ThenBy(p => p.Id);

    /// <summary>The choices on the menu now; a sold-out one is still shown, but can't be picked.</summary>
    public static IEnumerable<ComboChoice> Choices(ComboPart part) =>
        part.Choices.Where(c => c.Product is { IsActive: true }).OrderBy(c => c.SortOrder).ThenBy(c => c.Id);

    /// <summary>Why this can't be ordered, or null when every part has one item that can.</summary>
    public static string? Problem(Product combo, IReadOnlyCollection<ComboPick> picks)
    {
        var parts = Parts(combo).ToList();
        if (parts.Count == 0) return Loc.T("Err.ComboEmpty", combo.Name);
        foreach (var part in parts)
        {
            var mine = picks.Where(p => part.Choices.Any(c => c.Id == p.ChoiceId)).ToList();
            if (mine.Count != 1) return Loc.T("Err.ChooseOne", part.Name);
            var choice = Choices(part).FirstOrDefault(c => c.Id == mine[0].ChoiceId);
            if (choice is null) return Loc.T("Err.OptionNotOffered", combo.Name);
            if (choice.Product!.SoldOut) return Loc.T("Err.ItemSoldOut", choice.Product.Name);
            if (ModifierRules.Problem(choice.Product, mine[0].Options) is { } problem) return problem;
        }
        // One for each part, and nothing that belongs to another combo (or to this one before it was changed).
        return picks.Count == parts.Count ? null : Loc.T("Err.OptionNotOffered", combo.Name);
    }

    /// <summary>The picks in the combo's order. Only for picks without a <see cref="Problem"/>.</summary>
    public static List<PickedPart> Resolve(Product combo, IReadOnlyCollection<ComboPick> picks) =>
        Parts(combo).Select((part, i) =>
        {
            var pick = picks.First(p => part.Choices.Any(c => c.Id == p.ChoiceId));
            var choice = part.Choices.First(c => c.Id == pick.ChoiceId);
            return new PickedPart(i, part, choice, ModifierRules.Ordered(choice.Product!, pick.Options));
        }).ToList();

    /// <summary>"Cheeseburger (No onions) · Fries · Cola": printed under the combo.</summary>
    public static string Describe(IEnumerable<PickedPart> parts) =>
        string.Join(" · ", parts.Select(p => ModifierRules.Describe(p.Options) is { Length: > 0 } options ? $"{p.Product.Name} ({options})" : p.Product.Name));
}
