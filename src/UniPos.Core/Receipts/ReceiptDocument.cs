namespace UniPos.Core.Receipts;

public sealed record ReceiptLine(
    string Description,
    string? Detail,
    int Quantity,
    decimal UnitPrice,
    decimal Discount,
    decimal Total)
{
    /// <summary>What made it cheaper ("Happy hour") and its normal price, when something did.</summary>
    public string? DealName { get; init; }
    public decimal? RegularPrice { get; init; }
}

/// <param name="AmountText">Printed instead of <paramref name="Amount"/> when set (e.g. an amount in Lebanese pounds).</param>
public sealed record ReceiptPayment(string Label, decimal Amount, string? AmountText = null);

/// <summary>Printer-agnostic receipt content for sales, returns and reprints.</summary>
public sealed record ReceiptDocument
{
    public required string Title { get; init; }
    public required string StoreName { get; init; }

    /// <summary>The order's number for the day, printed big at the top so the customer knows what is called; null for none.</summary>
    public int? OrderNumber { get; init; }

    /// <summary>A line right under the title ("Not a receipt" on a bill); null for none.</summary>
    public string? Notice { get; init; }

    /// <summary>What an open order is called ("Rami"), on its bill; null for none.</summary>
    public string? OrderName { get; init; }

    /// <summary>Who served the table, and how many sat at it; null for none.</summary>
    public string? ServerName { get; init; }
    public int? Guests { get; init; }
    public string? StoreAddress { get; init; }
    public string? StorePhone { get; init; }
    public string? TaxNumber { get; init; }
    /// <summary>The receipt number; empty on a bill, which has none yet.</summary>
    public required string Number { get; init; }
    public required DateTime Date { get; init; }
    public required string Cashier { get; init; }
    public string? Customer { get; init; }
    public string? Reference { get; init; }
    public IReadOnlyList<ReceiptLine> Lines { get; init; } = [];
    public decimal Subtotal { get; init; }
    public decimal Discount { get; init; }
    public decimal Tax { get; init; }
    public decimal TaxRate { get; init; }
    public bool PricesIncludeTax { get; init; }
    /// <summary>Service charge (already in <see cref="Total"/>), and its rate in percent.</summary>
    public decimal ServiceCharge { get; init; }
    public decimal ServiceChargePercent { get; init; }

    /// <summary>Delivery charge for an online order (already in <see cref="Total"/>).</summary>
    public decimal DeliveryFee { get; init; }
    public decimal Total { get; init; }
    /// <summary>How amounts are written (dollars or pounds); null: in dollars, with <see cref="CurrencySymbol"/>.</summary>
    public Pricing.SaleMoney? Money { get; init; }

    /// <summary>The total as it is paid (pounds rounded to the notes there are); null: <see cref="Total"/> like any amount.</summary>
    public string? TotalText { get; init; }

    /// <summary>Label of the total line; null = "TOTAL" in the receipt language.</summary>
    public string? TotalLabel { get; init; }
    public IReadOnlyList<ReceiptPayment> Payments { get; init; } = [];
    public decimal Change { get; init; }

    /// <summary>Change handed back in Lebanese pounds, already formatted ("44,000 LBP").</summary>
    public string? ChangeLbp { get; init; }
    public IReadOnlyList<string> ExtraLines { get; init; } = [];
    public string? Footer { get; init; }
    public string CurrencySymbol { get; init; } = "$";
    public bool IsCopy { get; init; }

    /// <summary>Language of the printed labels ("en" or "ar").</summary>
    public string Language { get; init; } = "en";

    /// <summary>Optional second currency line under the total (e.g. the LBP amount at today's rate, or the dollars when the receipt is in LBP).</summary>
    public string? SecondaryTotal { get; init; }
}
