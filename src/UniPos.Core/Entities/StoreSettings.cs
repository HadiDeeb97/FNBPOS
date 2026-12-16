namespace UniPos.Core.Entities;

/// <summary>Single-row table holding store-wide configuration.</summary>
public class StoreSettings : Entity
{
    public string StoreName { get; set; } = "My Store";

    /// <summary>
    /// The kind of place, chosen on the first-run setup screen; null until then. It decides which features are on until a
    /// admin changes them. Changed only through <c>FeatureService</c>, never by saving this screen.
    /// </summary>
    public Features.Venue? Venue { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? TaxNumber { get; set; }

    /// <summary>Sales tax / VAT rate in percent (e.g. 15 = 15%).</summary>
    public decimal TaxRate { get; set; } = 15m;

    /// <summary>When true, shelf prices already include tax (typical for VAT regions).</summary>
    public bool PricesIncludeTax { get; set; } = true;

    /// <summary>
    /// Service charge added to eat-in orders where that feature is on, in percent of the items after discounts. Taxed like
    /// the items.
    /// </summary>
    public decimal ServiceChargePercent { get; set; } = 10m;

    /// <summary>The age the till asks about before selling restricted items, where the age check is on.</summary>
    public int MinimumAge { get; set; } = 18;

    public string CurrencySymbol { get; set; } = "$";
    public string ReceiptFooter { get; set; } = "Thank you for your visit!";
    public int ReceiptWidth { get; set; } = 42;

    /// <summary>Print the store logo at the top of sale and return receipts.</summary>
    public bool PrintLogoOnReceipt { get; set; }

    /// <summary>Print the sale's note (address, Instagram name...) on its receipt.</summary>
    public bool PrintNoteOnReceipt { get; set; } = true;

    /// <summary>Line shown under the logo on the customer display while no sale is going on (null = "Welcome").</summary>
    public string? CustomerDisplayMessage { get; set; }

    /// <summary>Points earned per 1 currency unit paid (cash/card/wallet).</summary>
    public decimal LoyaltyPointsPerUnit { get; set; } = 1m;

    /// <summary>Currency value of a single loyalty point when redeemed.</summary>
    public decimal LoyaltyPointValue { get; set; } = 0.01m;

    /// <summary>Maximum discount a cashier may give without manager approval.</summary>
    public decimal MaxCashierDiscountPercent { get; set; } = 10m;

    public int ReturnWindowDays { get; set; } = 30;

    public string ReceiptPrefix { get; set; } = "R";

    /// <summary>Language printed on customer receipts ("en" or "ar"), independent of each cashier's screen language.</summary>
    public string ReceiptLanguage { get; set; } = "en";

    /// <summary>Allow selling an item the system thinks is out of stock (count was wrong).</summary>
    public bool AllowNegativeStock { get; set; }

    /// <summary>Folder on the SQL Server machine for backups; empty = the server's default backup folder.</summary>
    public string? BackupFolder { get; set; }

    /// <summary>Back up when a shift closes and whenever the last backup is older than <see cref="AutoBackupIntervalHours"/>.</summary>
    public bool AutoBackupEnabled { get; set; } = true;

    public int AutoBackupIntervalHours { get; set; } = 24;

    /// <summary>Accept Lebanese pounds as a second cash currency.</summary>
    public bool LbpEnabled { get; set; } = true;

    /// <summary>Lebanese pounds per dollar. Changed with its own permission and logged in <see cref="ExchangeRateChange"/>.</summary>
    public decimal LbpRate { get; set; } = 89_500m;

    /// <summary>LBP amounts are rounded to this step (e.g. 1,000 or 5,000): up when collecting, to the nearest when paying out.</summary>
    public int LbpRounding { get; set; } = 1_000;

    /// <summary>
    /// The currency prices are typed in (menu, options, deals, a price typed at the till). Amounts are kept in dollars either
    /// way; typed in pounds they stand for whole pounds, which stay the same when the rate changes.
    /// </summary>
    public PriceCurrency PriceCurrency { get; set; }

    /// <summary>The currency prices and totals are shown in: register, payment, customer display, receipt and bill.</summary>
    public PriceCurrency DisplayCurrency { get; set; }

    /// <summary>A copy for an edit screen, so unsaved changes don't leak into the rest of the app.</summary>
    public StoreSettings Clone() => (StoreSettings)MemberwiseClone();

    /// <summary>Rate to use for LBP right now, or 0 when LBP is off.</summary>
    public decimal ActiveLbpRate => LbpEnabled && LbpRate > 0 ? LbpRate : 0;

    /// <summary>What prices and sale amounts are rounded to: whole pounds where prices are typed in pounds, else cents.</summary>
    public Pricing.MoneyUnit PriceUnit => new(PriceCurrency == PriceCurrency.Lbp ? ActiveLbpRate : 0);

    /// <summary>Pounds are the main currency shown to the cashier and the customer.</summary>
    public bool ShowsLbp => DisplayCurrency == PriceCurrency.Lbp && ActiveLbpRate > 0;
}

/// <summary>History of exchange-rate changes: who changed it, when, from what to what.</summary>
public class ExchangeRateChange : Entity
{
    public DateTime ChangedAt { get; set; } = DateTime.Now;
    public decimal OldRate { get; set; }
    public decimal NewRate { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
}
