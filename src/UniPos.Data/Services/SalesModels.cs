using UniPos.Core;
using UniPos.Core.Menu;
using UniPos.Core.Pricing;

namespace UniPos.Data.Services;

/// <summary>
/// A cart line: an item with the options picked for it (<paramref name="Options"/>, modifier ids).
/// <paramref name="UnitPrice"/> is a price typed at the till instead of the menu price (options included).
/// <paramref name="Combo"/> is what was picked in a combo, which has no options of its own.
/// On an open order, <paramref name="Hold"/> keeps it from the kitchen until its <paramref name="Course"/> is fired.
/// </summary>
public sealed record CheckoutLine(
    int ProductId, int Quantity, DiscountType DiscountType = DiscountType.None, decimal DiscountValue = 0m, decimal? UnitPrice = null,
    IReadOnlyList<int>? Options = null, string? Note = null, Course Course = Course.None, bool Hold = false,
    IReadOnlyList<ComboPick>? Combo = null)
{
    public IReadOnlyList<int> PickedOptions => Options ?? [];
    public IReadOnlyList<ComboPick> PickedParts => Combo ?? [];
}

/// <param name="Tip">Added to a card payment on top of <paramref name="Amount"/>; not part of the sale.</param>
public sealed record PaymentInput(PaymentMethod Method, decimal Amount, string? Reference = null, decimal Tip = 0m);

/// <summary>
/// One person's part of a bill split evenly: its share of the total and how it was paid, each with their own change.
/// </summary>
public sealed record PaymentPart(decimal Amount, IReadOnlyList<PaymentInput> Payments)
{
    public ChangeCurrency ChangeIn { get; init; } = ChangeCurrency.Usd;
    public decimal? GiveChangeUsd { get; init; }
    public decimal? GiveChangeLbp { get; init; }
}

public sealed record CheckoutRequest
{
    public required int UserId { get; init; }
    public int? ShiftId { get; init; }

    /// <summary>The till (PC ID) selling, for the features switched on there; null: the store's.</summary>
    public string? TillId { get; init; }

    public int? CustomerId { get; init; }
    /// <summary>The items sold. Empty when paying an open order (<see cref="OrderId"/>), which has its own.</summary>
    public required IReadOnlyList<CheckoutLine> Lines { get; init; }

    /// <summary>
    /// The open order being paid. Its items, discounts, customer and service charge are taken from the order as saved;
    /// only the payments and the shift are read from this request.
    /// </summary>
    public int? OrderId { get; init; }

    /// <summary>The <see cref="Core.Entities.Order.Version"/> the till showed: refused when another till changed the order since.</summary>
    public int OrderVersion { get; init; }

    /// <summary>
    /// When the till worked out the prices it shows: the menu is priced as it was then, so a happy hour ending while the
    /// customer pays doesn't change what they were told. Null, or too long ago: priced now.
    /// </summary>
    public DateTime? PricedAt { get; init; }

    /// <summary>The cashier confirmed the customer is old enough. Asked for when the cart has items that need it.</summary>
    public bool AgeChecked { get; init; }

    /// <summary>The total the customer was shown; the sale is refused when it comes to something else. Null: not checked.</summary>
    public decimal? ExpectedTotal { get; init; }

    /// <summary>Leaves the service charge off this sale. Needs a manager: the user or <see cref="ServiceChargeApprovedByUserId"/>.</summary>
    public bool RemoveServiceCharge { get; init; }
    public int? ServiceChargeApprovedByUserId { get; init; }

    public DiscountType CartDiscountType { get; init; }
    public decimal CartDiscountValue { get; init; }

    /// <summary>
    /// Tenders. For cash, Amount is what the customer handed over (dollars for <see cref="PaymentMethod.Cash"/>,
    /// pounds for <see cref="PaymentMethod.CashLbp"/>); change is worked out here.
    /// For every other method Amount is the dollar amount charged.
    /// </summary>
    public required IReadOnlyList<PaymentInput> Payments { get; init; }

    /// <summary>
    /// A bill split evenly: each person's part, adding up to the total. Null for one payment of it all
    /// (<see cref="Payments"/> and the change fields below), which are ignored otherwise.
    /// </summary>
    public IReadOnlyList<PaymentPart>? Parts { get; init; }

    /// <summary>How change is handed back.</summary>
    public ChangeCurrency ChangeIn { get; init; } = ChangeCurrency.Usd;

    /// <summary>
    /// The cashier's own split of the change, overriding <see cref="ChangeIn"/>: dollars to give back (whole dollars,
    /// the rest in pounds) or pounds to give back (the rest in dollars). Set at most one; null when not used.
    /// </summary>
    public decimal? GiveChangeUsd { get; init; }
    public decimal? GiveChangeLbp { get; init; }

    /// <summary>
    /// LBP rate the till showed the customer. When pounds are involved and the rate has changed since,
    /// the sale is refused so nobody pays at an old rate.
    /// </summary>
    public decimal ExchangeRate { get; init; }

    /// <summary>Manager who approved a discount above the cashier limit (if any).</summary>
    public int? ApprovedByUserId { get; init; }

    public string? Notes { get; init; }

    /// <summary>In store, or the channel of an online order (WhatsApp, Instagram...).</summary>
    public SalesChannel Channel { get; init; } = SalesChannel.InStore;

    /// <summary>Eat in or takeaway (an online order is always delivery).</summary>
    public OrderType OrderType { get; init; }

    /// <summary>A name or pager number to call the order by.</summary>
    public string? CallName { get; init; }

    /// <summary>Delivery charge for an online order, added to the total (not taxed). Must be 0 in store.</summary>
    public decimal DeliveryFee { get; init; }

    /// <summary>Delivery company or driver of an online order.</summary>
    public string? Courier { get; init; }

    /// <summary>The delivery company's invoice / tracking number.</summary>
    public string? DeliveryReference { get; init; }
}

public sealed record HeldCartLine(int ProductId, int Quantity, DiscountType DiscountType, decimal DiscountValue, decimal? UnitPrice = null,
    IReadOnlyList<int>? Options = null, string? Note = null, Course? Course = null, IReadOnlyList<ComboPick>? Combo = null);

public sealed record HeldCart(
    IReadOnlyList<HeldCartLine> Lines,
    DiscountType CartDiscountType,
    decimal CartDiscountValue,
    int? CustomerId,
    SalesChannel Channel = SalesChannel.InStore,
    decimal DeliveryFee = 0,
    string? Notes = null,
    string? Courier = null,
    string? DeliveryReference = null,
    OrderType OrderType = OrderType.EatIn,
    string? CallName = null,
    int? ServiceChargeRemovedBy = null)
{
    /// <summary>LBP per dollar its amounts were whole pounds at, when the store typed its prices in pounds; 0 otherwise.</summary>
    public decimal PriceLbpRate { get; init; }
}

public sealed record ReturnLineRequest(int SaleLineId, int Quantity, bool Restock = true);

public sealed record ReturnRequest
{
    public required int SaleId { get; init; }
    public required int UserId { get; init; }
    public int? ShiftId { get; init; }
    public RefundDestination RefundTo { get; init; } = RefundDestination.OriginalPayment;
    public required IReadOnlyList<ReturnLineRequest> Lines { get; init; }
    public string? Reason { get; init; }

    /// <summary>Manager who approved a return outside the return window or a cash refund of a card payment (if any).</summary>
    public int? ApprovedByUserId { get; init; }

    /// <summary>Pay every cash part in this currency; null = the currency each part was paid in.</summary>
    public CashCurrency? CashCurrency { get; init; }

    /// <summary>LBP rate the till showed; checked like <see cref="CheckoutRequest.ExchangeRate"/>.</summary>
    public decimal ExchangeRate { get; init; }

    /// <summary>
    /// For an order paid through a delivery company that hasn't paid the store yet: the customer already paid the
    /// courier, so the customer is refunded at the counter and the courier still owes the full amount. False: the
    /// money never left the courier, so it is just owed less.
    /// </summary>
    public bool CustomerPaidCourier { get; init; }
}

/// <summary>What a return would refund and how, before it is processed.</summary>
public sealed record RefundPlan(decimal Total, IReadOnlyList<RefundShare> Shares, decimal Rate = 0, int Rounding = 1)
{
    /// <summary>The part of <see cref="Total"/> that is service charge given back with the items.</summary>
    public decimal ServiceCharge { get; init; }

    /// <summary>Dollars paid out of the drawer.</summary>
    public decimal CashOut => Shares.Where(s => s.Method == RefundMethod.Cash).Sum(s => Money.Round(s.Amount));

    /// <summary>Taken off what the delivery company owes (its money never reached the store).</summary>
    public decimal OffDelivery => Shares.Where(s => s.Method == RefundMethod.Delivery).Sum(s => s.Amount);

    /// <summary>Pounds paid out of the drawer.</summary>
    public decimal CashOutLbp => Shares.Where(s => s.Method == RefundMethod.CashLbp).Sum(s => Lbp.ToGive(s.Amount, Rate, Rounding));
    public bool NeedsCashOverride => Shares.Any(s => s.IsCashOverride);
    public bool AddsStoreCredit => Shares.Any(s => s.Method == RefundMethod.StoreCredit);
}

/// <summary>Which sales the history lists.</summary>
public enum SaleListFilter
{
    All,
    Completed,
    WithReturns,
    Voided,
}

/// <summary>
/// The history screen's summary: every sale in the dates (voided ones included), the voided ones, the sales items came
/// back from and what was refunded, and what is left after taking voided sales and refunds off.
/// </summary>
public sealed record SalesSummary(int Count, decimal Total, int VoidedCount, decimal VoidedTotal, int ReturnedCount, decimal Refunded)
{
    public decimal Net => Total - VoidedTotal - Refunded;
}
