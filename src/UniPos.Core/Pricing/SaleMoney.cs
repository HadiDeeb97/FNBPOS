using UniPos.Core.Entities;

namespace UniPos.Core.Pricing;

/// <summary>
/// How sale amounts are written for the cashier and the customer: in dollars or in pounds, as the store chose (Settings →
/// Lebanese pounds). Used by the register, the payment window, the customer display and the receipt, so they all agree.
/// </summary>
/// <param name="InLbp">Pounds are the main currency shown.</param>
/// <param name="Symbol">The dollar sign, or what the store uses instead.</param>
/// <param name="Rate">Pounds per dollar; 0 when pounds are not in use.</param>
/// <param name="Rounding">Totals in pounds are rounded up to this step.</param>
public sealed record SaleMoney(bool InLbp, string Symbol, decimal Rate, int Rounding)
{
    public static SaleMoney For(StoreSettings s) => new(s.ShowsLbp, s.CurrencySymbol, s.ActiveLbpRate, s.LbpRounding);

    /// <summary>For a sale already made: at the rate it was made at, and in dollars when pounds weren't in use then.</summary>
    public static SaleMoney For(StoreSettings s, decimal saleRate) =>
        new(s.DisplayCurrency == PriceCurrency.Lbp && saleRate > 0, s.CurrencySymbol, saleRate, s.LbpRounding);

    /// <summary>The price of an item, a line, a discount: "$1.12" or "100,000 LBP".</summary>
    public string Format(decimal usd, string? language = null) =>
        InLbp ? Lbp.Format(Lbp.Exact(usd, Rate), language) : Money.Format(usd, Symbol);

    /// <summary>An amount to pay: in pounds it is rounded up to the notes there are.</summary>
    public string Total(decimal usd, string? language = null) =>
        InLbp ? Lbp.Format(Lbp.ToPay(usd, Rate, Rounding), language) : Money.Format(usd, Symbol);

    /// <summary>The same amount to pay in the other currency; null when pounds are not in use.</summary>
    public string? OtherTotal(decimal usd, string? language = null) =>
        Rate <= 0 ? null : InLbp ? Money.Format(usd, Symbol) : Lbp.Format(Lbp.ToPay(usd, Rate, Rounding), language);
}
