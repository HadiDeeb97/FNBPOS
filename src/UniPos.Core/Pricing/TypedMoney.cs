using System.Globalization;
using System.Text.RegularExpressions;
using UniPos.Core.Entities;

namespace UniPos.Core.Pricing;

/// <summary>
/// Prices as they are typed, in the currency the store chose for that (Settings → Lebanese pounds): on the menu, in the
/// cart's price box, for a discount, a delivery fee or a card payment. What is kept is always the dollar amount.
/// </summary>
public sealed partial record TypedMoney(MoneyUnit Unit, string Symbol)
{
    public static TypedMoney For(StoreSettings s) => new(s.PriceUnit, s.CurrencySymbol);

    public bool IsLbp => Unit.IsLbp;

    /// <summary>The text of a box to type in: "3.50" or "315,000".</summary>
    public string Text(decimal usd) => IsLbp
        ? Unit.ToLbp(usd).ToString("#,0", CultureInfo.InvariantCulture)
        : Money.Round(usd).ToString("0.00", CultureInfo.InvariantCulture);

    /// <summary>"$3.50" or "315,000 LBP".</summary>
    public string Format(decimal usd) => IsLbp ? Lbp.Format(Unit.ToLbp(usd)) : Money.Format(usd, Symbol);

    /// <summary>Reads what was typed into dollars: "315000", "315,000", "315.000" in pounds, else as a dollar price.</summary>
    public bool TryParse(string? text, out decimal usd)
    {
        // A store can leave its currency symbol empty.
        var typed = string.IsNullOrEmpty(Symbol) ? text ?? "" : (text ?? "").Replace(Symbol, "");
        if (!IsLbp)
        {
            if (!PriceRules.TryParsePrice(typed, out usd)) return false;
            usd = Money.Round(usd);
            return true;
        }
        // Nobody types part of a pound: a point in front of three digits groups thousands, as the comma does.
        typed = new string(typed.Where(c => !char.IsWhiteSpace(c)).ToArray());
        if (PointGroups().IsMatch(typed)) typed = typed.Replace(".", "");
        if (!PriceRules.TryParsePrice(typed, out var lbp))
        {
            usd = 0;
            return false;
        }
        usd = Unit.FromLbp(lbp);
        return true;
    }

    [GeneratedRegex(@"^\d{1,3}(\.\d{3})+$")]
    private static partial Regex PointGroups();
}
