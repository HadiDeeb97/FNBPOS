namespace UniPos.Core.Entities;

/// <summary>
/// An order kept open: items are added over time and sent to the kitchen in rounds, the bill is printed, and it is paid
/// at the end. Shared by every till. Not a sale until it is paid: paying it makes a <see cref="Sale"/> (the receipt), and
/// only then do stock and reports change.
/// </summary>
public class Order : Entity
{
    /// <summary>What the staff call it ("Rami", "Window seat"); printed on its tickets and bill.</summary>
    public string Label { get; set; } = "";

    /// <summary>Its number for the day, kept when it is paid; null when order numbers are off.</summary>
    public int? OrderNumber { get; set; }
    public DateTime? OrderDay { get; set; }

    /// <summary>The table it sits at; null for an order kept under a name.</summary>
    public int? TableId { get; set; }
    public DiningTable? Table { get; set; }

    /// <summary>How many people; null when nobody was asked.</summary>
    public int? Guests { get; set; }

    /// <summary>Who looks after it (its card tips are theirs): whoever opened it, until it is given to someone else.</summary>
    public int? ServerId { get; set; }
    public User? Server { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.Open;
    public OrderType OrderType { get; set; }

    public DateTime OpenedAt { get; set; } = DateTime.Now;
    public int OpenedByUserId { get; set; }
    public User? OpenedBy { get; set; }

    /// <summary>When it was last changed at any till.</summary>
    public DateTime ChangedAt { get; set; } = DateTime.Now;

    /// <summary>Counts every change, so a till holding an older copy is refused instead of overwriting another's.</summary>
    public int Version { get; set; }

    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string? Notes { get; set; }

    public DiscountType CartDiscountType { get; set; }
    public decimal CartDiscountValue { get; set; }

    /// <summary>The biggest reduction from the menu prices a manager approved on it, in percent; 0 when none was needed.</summary>
    public decimal ApprovedReductionPercent { get; set; }
    public int? ApprovedByUserId { get; set; }

    /// <summary>The manager who took the service charge off this order; null when it applies as usual.</summary>
    public int? ServiceChargeRemovedByUserId { get; set; }

    /// <summary>Who confirmed the customers are old enough for what they ordered, and when; null when nobody had to.</summary>
    public int? AgeCheckedByUserId { get; set; }
    public DateTime? AgeCheckedAt { get; set; }

    /// <summary>When the bill was last printed; null again once the order changes.</summary>
    public DateTime? BillPrintedAt { get; set; }

    /// <summary>How many times items were sent to the kitchen.</summary>
    public int Rounds { get; set; }

    /// <summary>The order this bill was split from; null for an order of its own.</summary>
    public int? SplitFromOrderId { get; set; }

    /// <summary>When it was paid or cancelled, and by whom.</summary>
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }
    public string? CancelReason { get; set; }

    /// <summary>The receipt it became once paid.</summary>
    public int? SaleId { get; set; }
    public Sale? Sale { get; set; }

    public List<OrderLine> Lines { get; set; } = [];
    public List<OrderVoid> Voids { get; set; } = [];

    public bool ServiceChargeRemoved => ServiceChargeRemovedByUserId is not null;
    public int ItemCount => Lines.Sum(l => l.Quantity);

    /// <summary>The next course on hold, to send to the kitchen when the guests are ready for it; null when nothing waits.</summary>
    public Course? NextHeldCourse => Lines.Where(l => l.IsHeld).Select(l => (Course?)l.Course).Min();
}

/// <summary>
/// An item on an open order: sent to the kitchen, or on hold for a later course (<see cref="IsHeld"/>). Its price is the menu's when it was ordered: a price changed
/// later only applies to what is ordered after it.
/// </summary>
public class OrderLine : Entity
{
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string ProductName { get; set; } = "";
    public string Options { get; set; } = "";
    public string? Note { get; set; }

    /// <summary>The menu price of one with its options, and the price charged (the same unless the cashier typed another).</summary>
    public decimal MenuPrice { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal UnitCost { get; set; }
    public int Quantity { get; set; }

    /// <summary>
    /// The normal price, and what made it cheaper ("Happy hour"), when it was sent during a happy hour; <see cref="MenuPrice"/>
    /// is then the happy hour's price. Null otherwise.
    /// </summary>
    public decimal? RegularPrice { get; set; }
    public string? PriceRuleName { get; set; }

    public DiscountType DiscountType { get; set; }
    public decimal DiscountValue { get; set; }

    /// <summary>What one brought in (after discounts, without tax) when a manager approved selling it below cost.</summary>
    public decimal? BelowCostApprovedAt { get; set; }

    public Course Course { get; set; }

    /// <summary>Waiting for its course: the kitchen doesn't have it yet, so it can still be taken off freely.</summary>
    public bool IsHeld { get; set; }

    public DateTime AddedAt { get; set; } = DateTime.Now;

    /// <summary>The round it was sent in (1 for the first).</summary>
    public int Round { get; set; } = 1;

    public List<OrderLineModifier> Modifiers { get; set; } = [];

    /// <summary>What was picked in a combo; empty for any other item.</summary>
    public List<OrderLinePart> Parts { get; set; } = [];
}

/// <summary>An option picked on an open order's item, copied to the sale when it is paid.</summary>
public class OrderLineModifier : Entity
{
    public int OrderLineId { get; set; }
    public OrderLine? OrderLine { get; set; }

    /// <summary>The option; null once it was deleted from the menu.</summary>
    public int? ModifierId { get; set; }
    public string GroupName { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Price { get; set; }
    public decimal Cost { get; set; }

    /// <summary>The part of the combo it was picked for (<see cref="LinePart.Number"/>); null for an option of the item itself.</summary>
    public int? PartNumber { get; set; }
}

/// <summary>Items taken off an open order after they were sent: what, why, who did it and which manager approved it.</summary>
public class OrderVoid : Entity
{
    public int OrderId { get; set; }
    public Order? Order { get; set; }

    public DateTime At { get; set; } = DateTime.Now;
    public string ProductName { get; set; } = "";
    public string Options { get; set; } = "";
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public string Reason { get; set; } = "";
    public int UserId { get; set; }
    public int ApprovedByUserId { get; set; }
}

/// <summary>
/// An order number given out, by a sale or an open order: both take their numbers here, so two tills never give the same
/// one on the same day.
/// </summary>
public class DailyOrderNumber
{
    public DateTime Day { get; set; }
    public int Number { get; set; }
}
