namespace UniPos.Core;

public enum UserRole
{
    Cashier = 0,
    Manager = 1,
    Admin = 2,

    /// <summary>Takes orders and prints bills; someone else takes the payment.</summary>
    Waiter = 3,
}

public enum SaleStatus
{
    Completed = 0,
    Voided = 1,
}

public enum PaymentMethod
{
    Cash = 0,
    Card = 1,
    MobileWallet = 2,
    StoreCredit = 3,
    LoyaltyPoints = 4,

    /// <summary>Cash in Lebanese pounds. The payment amount is the dollar value applied to the sale.</summary>
    CashLbp = 5,

    /// <summary>
    /// Collected by the delivery company, which pays the store later (online orders only). Not cash in the drawer:
    /// it is owed until recorded as received on the Deliveries page.
    /// </summary>
    Delivery = 6,
}

/// <summary>Where one part of a refund was paid out.</summary>
public enum RefundMethod
{
    Cash = 0,
    Card = 1,
    StoreCredit = 2,
    MobileWallet = 3,
    LoyaltyPoints = 4,

    /// <summary>Paid out in Lebanese pounds at the day's rate. The refund amount is in dollars.</summary>
    CashLbp = 5,

    /// <summary>Taken off what the delivery company still owes for the sale (its money never reached the store).</summary>
    Delivery = 6,
}

/// <summary>
/// What the cashier chose for the cash, card and wallet parts of a refund. Parts paid with store credit or
/// loyalty points always go back as store credit or points.
/// </summary>
public enum RefundDestination
{
    /// <summary>Each part goes back the way it was paid: cash to cash, card to card, wallet to wallet.</summary>
    OriginalPayment = 0,

    /// <summary>Everything becomes store credit (e.g. for an exchange).</summary>
    StoreCredit = 1,

    /// <summary>Card and wallet parts are paid out in cash too. Needs manager approval.</summary>
    Cash = 2,
}

public enum DiscountType
{
    None = 0,
    Percent = 1,
    Amount = 2,
}

public enum StockMovementType
{
    InitialStock = 0,
    Sale = 1,
    Return = 2,
    PurchaseReceipt = 3,
    Adjustment = 4,
    Damaged = 5,
    Void = 6,
    StockCount = 7,

    // 8 and 9 were used by the old online-orders screen; kept so their history still reads correctly.
    /// <summary>Held for an order on the old online-orders screen.</summary>
    OnlineOrder = 8,

    /// <summary>Put back when an order on the old online-orders screen was cancelled or removed.</summary>
    OnlineOrderCancelled = 9,

    /// <summary>Put back when a sale was deleted for good.</summary>
    SaleDeleted = 10,

    /// <summary>Thrown away (<see cref="Entities.WasteEntry"/>), or put back when the entry was a mistake.</summary>
    Waste = 11,
}

/// <summary>What an ingredient is counted in. Larger amounts are shown and typed as kilograms and litres.</summary>
public enum IngredientUnit
{
    Gram = 0,
    Millilitre = 1,
    Piece = 2,
}

/// <summary>Why something was thrown away.</summary>
public enum WasteReason
{
    Expired = 0,

    /// <summary>Burnt, or made wrong.</summary>
    Mistake = 1,
    Dropped = 2,

    /// <summary>The guest sent it back.</summary>
    SentBack = 3,

    /// <summary>Eaten by the staff: not thrown away, but not sold either.</summary>
    StaffMeal = 4,
    Other = 5,
}

public enum PurchaseOrderStatus
{
    Draft = 0,
    Ordered = 1,
    PartiallyReceived = 2,
    Received = 3,
    Cancelled = 4,
}

public enum ShiftStatus
{
    Open = 0,
    Closed = 1,
}

public enum BackupKind
{
    Manual = 0,
    Scheduled = 1,
    ShiftClose = 2,

    /// <summary>Taken when the app starts, before the database is upgraded.</summary>
    Startup = 3,
}

public enum CashMovementType
{
    PayIn = 0,
    PayOut = 1,
}

/// <summary>A physical currency in the cash drawer.</summary>
public enum CashCurrency
{
    Usd = 0,
    Lbp = 1,
}

/// <summary>The currency the store types its prices in, or shows them in.</summary>
public enum PriceCurrency
{
    Usd = 0,
    Lbp = 1,
}

/// <summary>How change is handed back when the customer paid more than the cash due.</summary>
public enum ChangeCurrency
{
    Usd = 0,
    Lbp = 1,

    /// <summary>Whole dollars in USD and the rest in LBP (there are no dollar coins).</summary>
    Mixed = 2,
}

/// <summary>How the customer gets the order: printed on the kitchen tickets so it is served or packed.</summary>
public enum OrderType
{
    EatIn = 0,
    Takeaway = 1,

    /// <summary>An online order taken for delivery.</summary>
    Delivery = 2,
}

/// <summary>What a <see cref="Entities.TimeRule"/> does while it runs.</summary>
public enum TimeRuleKind
{
    PercentOff = 0,
    FixedPrice = 1,

    /// <summary>Its items are only on the menu at these times (breakfast); the price stays the same.</summary>
    OnlyThen = 2,
}

[Flags]
public enum WeekDays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64,
    All = 127,
}

public enum OrderStatus
{
    Open = 0,

    /// <summary>Paid: it became a sale.</summary>
    Paid = 1,
    Cancelled = 2,

    /// <summary>Joined to another table's order, which has its items now.</summary>
    Merged = 3,
}

/// <summary>When in the meal an item is served.</summary>
public enum Course
{
    /// <summary>Whenever it is ready (drinks, or a place that doesn't serve in courses).</summary>
    None = 0,
    Starter = 1,
    Main = 2,
    Dessert = 3,
}

public enum TableShape
{
    Square = 0,
    Round = 1,
}

/// <summary>What a kitchen ticket tells the station.</summary>
public enum TicketKind
{
    /// <summary>Make these items.</summary>
    Order = 0,

    /// <summary>Don't make these items: they were taken off the order.</summary>
    Void = 1,

    /// <summary>The order sits at another table now; what was sent before goes there.</summary>
    Moved = 2,

    /// <summary>Make these items now: they were on hold until the table was ready for them.</summary>
    Fire = 3,
}

/// <summary>Where a sale came from.</summary>
public enum SalesChannel
{
    InStore = 0,
    WhatsApp = 1,
    Instagram = 2,
    Facebook = 3,
    Phone = 4,
    Website = 5,
    Other = 6,
}


/// <summary>How a delivery company's payment reached the store.</summary>
public enum SettlementMethod
{
    /// <summary>Dollars, into the cash drawer.</summary>
    Cash = 0,

    /// <summary>Lebanese pounds, into the cash drawer.</summary>
    CashLbp = 1,

    /// <summary>Bank or wallet transfer (Whish, OMT...): not in the drawer.</summary>
    Transfer = 2,
}

/// <summary>Whether a delivery partner is a company or a single driver.</summary>
public enum DeliveryPartnerKind
{
    Company = 0,
    Driver = 1,
}
