namespace UniPos.Core.Pricing;

/// <summary>
/// What sale amounts are rounded to. Every amount is kept in dollars; a store that types its prices in pounds needs them
/// to whole pounds, and one cent is about 895 LBP, so its dollar amounts are kept with more decimals
/// (<see cref="Decimals"/>) and always stand for a whole number of pounds at <see cref="LbpRate"/>. Three items at
/// 100,000 LBP then come to exactly 300,000. The default rounds to the cent.
/// </summary>
public readonly record struct MoneyUnit
{
    /// <summary>Decimals kept of a dollar amount that stands for whole pounds: far finer than a pound at any real rate.</summary>
    public const int Decimals = 8;

    /// <summary>Dollars to the cent, for a store that types its prices in dollars.</summary>
    public static readonly MoneyUnit Cents = default;

    public MoneyUnit(decimal lbpRate) => LbpRate = Math.Max(0m, lbpRate);

    /// <summary>Pounds per dollar when amounts are whole pounds; 0 when they are cents.</summary>
    public decimal LbpRate { get; }

    public bool IsLbp => LbpRate > 0;

    /// <summary>The dollar amount rounded to the cent, or to what a whole number of pounds is worth.</summary>
    public decimal Round(decimal usd) => IsLbp ? FromLbp(ToLbp(usd)) : Money.Round(usd);

    /// <summary>The whole pounds a dollar amount stands for.</summary>
    public decimal ToLbp(decimal usd) => Lbp.Exact(usd, LbpRate);

    /// <summary>What whole pounds are worth in dollars.</summary>
    public decimal FromLbp(decimal lbp) =>
        Math.Round(Math.Round(lbp, 0, MidpointRounding.AwayFromZero) / LbpRate, Decimals, MidpointRounding.AwayFromZero);

    /// <summary>
    /// An amount worked out in <paramref name="from"/>, in this unit: whole pounds stay the same number of pounds when only
    /// the rate changed.
    /// </summary>
    public decimal Convert(decimal usd, MoneyUnit from) => IsLbp && from.IsLbp ? FromLbp(from.ToLbp(usd)) : Round(usd);

    /// <summary>
    /// Whether <paramref name="available"/> (store credit, points) pays <paramref name="amount"/>. An amount shown to the
    /// cent may stand for a few pounds more.
    /// </summary>
    public bool Covers(decimal available, decimal amount) => amount <= available + (IsLbp ? 0.005m : 0m);

    // Splitting and adding up is done in whole units (pounds, or dollars to the cent), where it is exact.

    internal decimal Smallest => IsLbp ? 1m : 0.01m;
    internal decimal Count(decimal usd) => IsLbp ? ToLbp(usd) : usd;
    internal decimal RoundCount(decimal count) => IsLbp ? Math.Round(count, 0, MidpointRounding.AwayFromZero) : Money.Round(count);
    internal decimal FromCount(decimal count) => IsLbp ? FromLbp(count) : count;
}
