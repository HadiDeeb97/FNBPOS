namespace UniPos.Core.Pricing;

public sealed record CartLineInput(
    decimal UnitPrice,
    int Quantity,
    DiscountType DiscountType = DiscountType.None,
    decimal DiscountValue = 0m);

public sealed record CartLineResult(
    decimal Gross,
    decimal LineDiscount,
    decimal CartDiscountShare,
    decimal Tax,
    decimal Total)
{
    public decimal Discount => LineDiscount + CartDiscountShare;

    /// <summary>Amount after discounts, before tax is added/extracted.</summary>
    public decimal Taxable => Gross - Discount;
}

public sealed record CartTotals(
    IReadOnlyList<CartLineResult> Lines,
    decimal Subtotal,
    decimal LineDiscounts,
    decimal CartDiscount,
    decimal TaxTotal,
    decimal Total,
    decimal ServiceCharge = 0m,
    decimal ServiceChargeTax = 0m)
{
    public decimal DiscountTotal => LineDiscounts + CartDiscount;
    public decimal TotalExcludingTax => Total - TaxTotal;

    public static readonly CartTotals Empty = new([], 0, 0, 0, 0, 0);
}

/// <summary>
/// Pure pricing engine used by the register and re-run by the sales service at checkout,
/// so the totals the cashier sees are exactly what is persisted.
/// </summary>
public static class CartCalculator
{
    public static decimal ResolveDiscount(decimal baseAmount, DiscountType type, decimal value, MoneyUnit unit = default) =>
        unit.FromCount(DiscountCount(unit.Count(baseAmount), type, value, unit));

    /// <summary>The discount on <paramref name="baseCount"/>, both in the unit's own count (pounds, or dollars to the cent).</summary>
    private static decimal DiscountCount(decimal baseCount, DiscountType type, decimal value, MoneyUnit unit)
    {
        if (baseCount <= 0) return 0m;
        return type switch
        {
            DiscountType.Percent => unit.RoundCount(baseCount * Math.Clamp(value, 0m, 100m) / 100m),
            DiscountType.Amount => Math.Min(unit.RoundCount(unit.Count(Math.Max(value, 0m))), baseCount),
            _ => 0m,
        };
    }

    /// <summary>Effective discount percentage, used to enforce cashier discount limits.</summary>
    public static decimal DiscountPercent(decimal gross, decimal discount) =>
        gross <= 0 ? 0m : Math.Round(discount / gross * 100m, 2);

    /// <param name="serviceChargePercent">
    /// Added on the items after their discounts, and taxed like them (so with prices that include tax, the charge does too).
    /// </param>
    /// <param name="unit">
    /// What amounts are rounded to. With prices in pounds everything is worked out in whole pounds and only the results are
    /// turned into dollars, so the lines add up to the total in pounds.
    /// </param>
    public static CartTotals Calculate(
        IReadOnlyList<CartLineInput> lines,
        DiscountType cartDiscountType,
        decimal cartDiscountValue,
        decimal taxRatePercent,
        bool pricesIncludeTax,
        decimal serviceChargePercent = 0m,
        MoneyUnit unit = default)
    {
        if (lines.Count == 0) return CartTotals.Empty;

        var gross = new decimal[lines.Count];
        var lineDiscount = new decimal[lines.Count];
        var afterLine = new decimal[lines.Count];

        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Quantity <= 0) throw new ArgumentException("Quantity must be positive.", nameof(lines));
            if (l.UnitPrice < 0) throw new ArgumentException("Unit price cannot be negative.", nameof(lines));

            gross[i] = unit.RoundCount(unit.Count(l.UnitPrice) * l.Quantity);
            lineDiscount[i] = DiscountCount(gross[i], l.DiscountType, l.DiscountValue, unit);
            afterLine[i] = gross[i] - lineDiscount[i];
        }

        var afterLineTotal = afterLine.Sum();
        var cartDiscount = DiscountCount(afterLineTotal, cartDiscountType, cartDiscountValue, unit);
        var shares = AllocateCount(cartDiscount, afterLine, unit);

        var rate = Math.Max(taxRatePercent, 0m) / 100m;
        var counts = new CartLineResult[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            var taxable = afterLine[i] - shares[i];
            var (tax, total) = WithTax(taxable, rate, pricesIncludeTax, unit);
            counts[i] = new CartLineResult(gross[i], lineDiscount[i], shares[i], tax, total);
        }

        var service = unit.RoundCount(counts.Sum(r => r.Taxable) * Math.Max(serviceChargePercent, 0m) / 100m);
        var (serviceTax, serviceTotal) = WithTax(service, rate, pricesIncludeTax, unit);

        return new CartTotals(
            counts.Select(r => new CartLineResult(unit.FromCount(r.Gross), unit.FromCount(r.LineDiscount), unit.FromCount(r.CartDiscountShare),
                unit.FromCount(r.Tax), unit.FromCount(r.Total))).ToList(),
            Subtotal: unit.FromCount(gross.Sum()),
            LineDiscounts: unit.FromCount(lineDiscount.Sum()),
            CartDiscount: unit.FromCount(cartDiscount),
            TaxTotal: unit.FromCount(counts.Sum(r => r.Tax) + serviceTax),
            Total: unit.FromCount(counts.Sum(r => r.Total) + serviceTotal),
            ServiceCharge: unit.FromCount(service),
            ServiceChargeTax: unit.FromCount(serviceTax));
    }

    /// <summary>The tax on an amount, and what the customer pays for it.</summary>
    private static (decimal Tax, decimal Total) WithTax(decimal amount, decimal rate, bool pricesIncludeTax, MoneyUnit unit)
    {
        if (pricesIncludeTax) return (unit.RoundCount(amount - amount / (1m + rate)), amount);
        var tax = unit.RoundCount(amount * rate);
        return (tax, amount + tax);
    }

    /// <summary>
    /// Splits <paramref name="amount"/> across lines proportionally to <paramref name="weights"/>,
    /// to the cent (or the pound), never giving a line more than its weight and always summing exactly.
    /// </summary>
    public static decimal[] Allocate(decimal amount, IReadOnlyList<decimal> weights, MoneyUnit unit = default) =>
        AllocateCount(unit.Count(amount), weights.Select(unit.Count).ToList(), unit).Select(unit.FromCount).ToArray();

    private static decimal[] AllocateCount(decimal amount, IReadOnlyList<decimal> weights, MoneyUnit unit)
    {
        var shares = new decimal[weights.Count];
        var totalWeight = weights.Sum();
        if (amount <= 0 || totalWeight <= 0) return shares;

        for (var i = 0; i < weights.Count; i++)
            shares[i] = Math.Min(weights[i], unit.RoundCount(amount * weights[i] / totalWeight));

        var diff = amount - shares.Sum();
        var cent = diff > 0 ? unit.Smallest : -unit.Smallest;
        // Distribute rounding remainder one cent (or pound) at a time, starting with the largest lines.
        var order = Enumerable.Range(0, weights.Count).OrderByDescending(i => weights[i]).ToArray();
        var guard = 0;
        while (diff != 0 && guard++ < 100_000)
        {
            var moved = false;
            foreach (var i in order)
            {
                if (diff == 0) break;
                var next = shares[i] + cent;
                if (next < 0 || next > weights[i]) continue;
                shares[i] = next;
                diff -= cent;
                moved = true;
            }
            if (!moved) break;
        }
        return shares;
    }
}
