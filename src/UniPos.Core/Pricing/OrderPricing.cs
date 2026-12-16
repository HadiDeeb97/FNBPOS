using UniPos.Core.Entities;
using UniPos.Core.Features;

namespace UniPos.Core.Pricing;

/// <summary>When the service charge applies, and what an open order comes to: the same at every till, on the bill and at checkout.</summary>
public static class OrderPricing
{
    /// <summary>
    /// The service charge for an order, in percent: only where the feature is on, only for eating in, and not once a manager
    /// took it off. 0 when none applies.
    /// </summary>
    public static decimal ServiceChargePercent(StoreSettings settings, FeatureSet features, SalesChannel channel, OrderType type, bool removed) =>
        features.ServiceCharge && channel == SalesChannel.InStore && type == OrderType.EatIn && !removed
            ? Math.Max(0m, settings.ServiceChargePercent)
            : 0m;

    public static decimal ServiceChargePercent(Order order, StoreSettings settings, FeatureSet features) =>
        ServiceChargePercent(settings, features, SalesChannel.InStore, order.OrderType, order.ServiceChargeRemoved);

    /// <summary>The order's totals at today's tax and service charge; its items keep the prices they were ordered at.</summary>
    public static CartTotals Totals(Order order, StoreSettings settings, FeatureSet features) =>
        CartCalculator.Calculate(
            order.Lines.Select(l => new CartLineInput(l.UnitPrice, l.Quantity, l.DiscountType, l.DiscountValue)).ToList(),
            order.CartDiscountType, order.CartDiscountValue, settings.TaxRate, settings.PricesIncludeTax,
            ServiceChargePercent(order, settings, features), settings.PriceUnit);

    /// <summary>
    /// <paramref name="total"/> in <paramref name="parts"/> equal parts, to the cent: the first ones carry the cents that
    /// don't divide, so they always add up to the total. Where prices are in pounds the parts are in steps of
    /// <paramref name="lbpStep"/> (the smallest note), so people aren't each asked for a bit more than their share.
    /// </summary>
    public static decimal[] SplitEvenly(decimal total, int parts, MoneyUnit unit = default, int lbpStep = 1)
    {
        if (parts < 1) throw new ArgumentOutOfRangeException(nameof(parts));
        if (unit.IsLbp)
        {
            var lbp = unit.ToLbp(total);
            // Too little for a note each: to the pound then, rather than nothing for some.
            var step = lbp >= (decimal)parts * lbpStep ? Math.Max(1, lbpStep) : 1;
            var notes = Math.Floor(lbp / step);
            var share = Math.Floor(notes / parts);
            var more = notes - share * parts;
            return Enumerable.Range(0, parts)
                .Select(i => unit.FromLbp((share + (i < more ? 1 : 0)) * step + (i == parts - 1 ? lbp - notes * step : 0)))
                .ToArray();
        }
        var cents = (long)(Money.Round(total) * 100m);
        var each = cents / parts;
        var extra = cents % parts;
        return Enumerable.Range(0, parts).Select(i => (each + (i < extra ? 1 : 0)) / 100m).ToArray();
    }

    /// <summary>
    /// The service charge to give back with a refund: the share of <paramref name="charged"/> for the items refunded so far
    /// (<paramref name="refundedItems"/>, this refund included, out of <paramref name="allItems"/>), less what earlier
    /// refunds gave back. Refunding everything gives all of it back, to the cent.
    /// </summary>
    public static decimal ServiceRefund(decimal charged, decimal allItems, decimal refundedItems, decimal givenBack, MoneyUnit unit = default)
    {
        if (charged <= 0 || allItems <= 0) return 0m;
        var due = unit.Round(refundedItems - allItems) >= 0 ? charged : unit.Round(charged * refundedItems / allItems);
        return Math.Max(0m, unit.Round(due - givenBack));
    }
}
