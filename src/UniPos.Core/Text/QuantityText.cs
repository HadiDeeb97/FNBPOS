using System.Globalization;
using System.Text.RegularExpressions;
using UniPos.Core.Localization;

namespace UniPos.Core.Text;

/// <summary>
/// Quantities of ingredients as people write them: "250 g", "2.5 kg", "1.5 l", "12". They are kept in grams, millilitres
/// and pieces; a bare number is in that unit.
/// </summary>
public static partial class QuantityText
{
    /// <summary>"2.5 kg", "250 g", "12 pcs", to the gram when it is in kilograms.</summary>
    public static string Format(decimal quantity, IngredientUnit unit) => Format(quantity, unit, "#,0.###");

    /// <summary>The same with nothing rounded off, for a box it is changed in.</summary>
    public static string FormatExact(decimal quantity, IngredientUnit unit) => Format(quantity, unit, "#,0.######");

    private static string Format(decimal quantity, IngredientUnit unit, string format)
    {
        var big = unit != IngredientUnit.Piece && Math.Abs(quantity) >= 1000;
        var number = (big ? quantity / 1000 : quantity).ToString(format, CultureInfo.CurrentCulture);
        return Loc.T((unit, big) switch
        {
            (IngredientUnit.Gram, false) => "Quantity.Gram",
            (IngredientUnit.Gram, true) => "Quantity.Kilogram",
            (IngredientUnit.Millilitre, false) => "Quantity.Millilitre",
            (IngredientUnit.Millilitre, true) => "Quantity.Litre",
            _ => "Quantity.Piece",
        }, number);
    }

    /// <summary>Like <see cref="Format"/>, with a plus for what came in ("+2.5 kg").</summary>
    public static string FormatChange(decimal quantity, IngredientUnit unit) => (quantity > 0 ? "+" : "") + Format(quantity, unit);

    /// <summary>Reads a quantity in grams, millilitres or pieces; false for anything else ("2 kg" of something counted in pieces).</summary>
    public static bool TryParse(string? text, IngredientUnit unit, out decimal quantity)
    {
        quantity = 0;
        if (Shape().Match(WesternDigits(text ?? "").Trim()) is not { Success: true } match) return false;
        if (!decimal.TryParse(Plain(match.Groups["number"].Value), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var value))
            return false;
        if (Factor(match.Groups["unit"].Value.ToLowerInvariant(), unit) is not { } factor || Math.Abs(value) > 1_000_000_000m) return false;
        quantity = Math.Round(value * factor, 3, MidpointRounding.AwayFromZero);
        return true;
    }

    private static decimal? Factor(string suffix, IngredientUnit unit) => (unit, suffix) switch
    {
        (_, "") => 1,
        (IngredientUnit.Gram, "g" or "gr" or "gram" or "grams" or "غ" or "غم" or "غرام") => 1,
        (IngredientUnit.Gram, "kg" or "kgs" or "kilo" or "kilos" or "كغ" or "كغم" or "كيلو") => 1000,
        (IngredientUnit.Millilitre, "ml" or "مل") => 1,
        (IngredientUnit.Millilitre, "cl") => 10,
        (IngredientUnit.Millilitre, "l" or "lt" or "ltr" or "liter" or "litre" or "liters" or "litres" or "ل" or "لتر" or "ليتر") => 1000,
        (IngredientUnit.Piece, "pc" or "pcs" or "piece" or "pieces" or "قطعة" or "قطع") => 1,
        _ => null,
    };

    /// <summary>
    /// The number with a point and no grouping. "1,5" is one and a half wherever it is typed: ten times too much flour in a
    /// recipe would go unnoticed. "1,200" is twelve hundred where a comma groups thousands.
    /// </summary>
    private static string Plain(string number)
    {
        var text = string.Concat(number.Where(c => !char.IsWhiteSpace(c)));
        var at = text.LastIndexOfAny(['.', ',']);
        if (at < 0) return text;
        var last = text[at];
        var mixed = text.Contains('.') && text.Contains(',');
        var groups = !mixed && (text.Count(c => c == last) > 1
            || (text.Length - at - 1 == 3 && CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator == last.ToString()));
        var whole = (groups ? text : text[..at]).Replace(".", "").Replace(",", "");
        return groups ? whole : $"{whole}.{text[(at + 1)..]}";
    }

    /// <summary>"٢٫٥" as "2.5": digits typed on an Arabic keyboard.</summary>
    private static string WesternDigits(string text) => string.Concat(text.Where(c => c != '٬').Select(c => c switch
    {
        >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
        '٫' => '.',
        '−' => '-',
        _ => c,
    }));

    [GeneratedRegex(@"^(?<number>[+\-]?\s*[0-9.,][0-9.,\s]*?)\s*(?<unit>\p{L}*)\.?$")]
    private static partial Regex Shape();
}
