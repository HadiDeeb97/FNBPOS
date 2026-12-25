using UniPos.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data;

public class PosDbContext(DbContextOptions<PosDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductPhoto> ProductPhotos => Set<ProductPhoto>();
    public DbSet<ModifierGroup> ModifierGroups => Set<ModifierGroup>();
    public DbSet<Modifier> Modifiers => Set<Modifier>();
    public DbSet<ProductModifierGroup> ProductModifierGroups => Set<ProductModifierGroup>();
    public DbSet<SaleLineModifier> SaleLineModifiers => Set<SaleLineModifier>();
    public DbSet<SaleLinePart> SaleLineParts => Set<SaleLinePart>();
    public DbSet<ComboPart> ComboParts => Set<ComboPart>();
    public DbSet<ComboChoice> ComboChoices => Set<ComboChoice>();
    public DbSet<TimeRule> TimeRules => Set<TimeRule>();
    public DbSet<TimeRuleTarget> TimeRuleTargets => Set<TimeRuleTarget>();
    public DbSet<Ingredient> Ingredients => Set<Ingredient>();
    public DbSet<RecipeLine> RecipeLines => Set<RecipeLine>();
    public DbSet<IngredientMovement> IngredientMovements => Set<IngredientMovement>();
    public DbSet<WasteEntry> WasteEntries => Set<WasteEntry>();
    public DbSet<Station> Stations => Set<Station>();
    public DbSet<KitchenTicket> KitchenTickets => Set<KitchenTicket>();
    public DbSet<KitchenTicketLine> KitchenTicketLines => Set<KitchenTicketLine>();
    public DbSet<DiningArea> DiningAreas => Set<DiningArea>();
    public DbSet<DiningTable> DiningTables => Set<DiningTable>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<OrderLineModifier> OrderLineModifiers => Set<OrderLineModifier>();
    public DbSet<OrderLinePart> OrderLineParts => Set<OrderLinePart>();
    public DbSet<OrderVoid> OrderVoids => Set<OrderVoid>();
    public DbSet<DailyOrderNumber> DailyOrderNumbers => Set<DailyOrderNumber>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<SaleReturn> Returns => Set<SaleReturn>();
    public DbSet<SaleReturnLine> ReturnLines => Set<SaleReturnLine>();
    public DbSet<SaleReturnRefund> ReturnRefunds => Set<SaleReturnRefund>();
    public DbSet<HeldSale> HeldSales => Set<HeldSale>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<ShiftHandover> ShiftHandovers => Set<ShiftHandover>();
    public DbSet<CashMovement> CashMovements => Set<CashMovement>();
    public DbSet<StoreSettings> Settings => Set<StoreSettings>();
    public DbSet<BackupRecord> BackupRecords => Set<BackupRecord>();
    public DbSet<ExchangeRateChange> ExchangeRateChanges => Set<ExchangeRateChange>();
    public DbSet<StoreLogo> StoreLogos => Set<StoreLogo>();
    public DbSet<AppState> AppState => Set<AppState>();
    public DbSet<DeliverySettlement> DeliverySettlements => Set<DeliverySettlement>();
    public DbSet<Region> Regions => Set<Region>();
    public DbSet<DeliveryPartner> DeliveryPartners => Set<DeliveryPartner>();
    public DbSet<FeatureSwitch> FeatureSwitches => Set<FeatureSwitch>();

    /// <summary>
    /// Usernames, SKUs and category/supplier names are unique regardless of case, even if the
    /// database was created with a case-sensitive default collation.
    /// </summary>
    private const string CaseInsensitive = "Latin1_General_100_CI_AS";

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Money (costs, cash, balances of the drawer) is stored to the cent; prices and sale amounts (SaleMoneyColumns) and
        // rates override this below.
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(x => x.Username).HasMaxLength(50).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.FullName).HasMaxLength(100).IsRequired();
            e.Property(x => x.PreferredLanguage).HasMaxLength(10);
            e.Property(x => x.PinHash).HasMaxLength(200);
            e.Ignore(x => x.HasPin);
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Color).HasMaxLength(7);
        });

        b.Entity<ProductPhoto>(e =>
        {
            e.HasKey(x => x.ProductId);
            e.Property(x => x.ProductId).ValueGeneratedNever();
            e.Property(x => x.Image).HasMaxLength(Services.ProductPhotoLimits.MaxBytes).IsRequired();
            e.HasOne<Product>().WithOne().HasForeignKey<ProductPhoto>(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Supplier>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
        });

        b.Entity<Product>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.Name);
            e.Property(x => x.Sku).HasMaxLength(64).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Sku).IsUnique();
            e.Property(x => x.Barcode).HasMaxLength(64);
            e.HasIndex(x => x.Barcode).IsUnique().HasFilter("[Barcode] IS NOT NULL");
            // Narrow copy of what searches and stock lists look at, so they read this instead of whole rows.
            e.HasIndex(x => x.IsActive).IncludeProperties(x => new
            {
                x.Name, x.Sku, x.Barcode, x.CategoryId, x.Price, x.SoldOut, x.TrackStock, x.StockQuantity, x.ReorderLevel,
            });
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne(x => x.Category).WithMany(c => c.Products).HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Station).WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.ModifierGroups).WithOne(g => g.Product).HasForeignKey(g => g.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.ComboParts).WithOne(c => c.Product).HasForeignKey(c => c.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.IsLowStock);
            e.Ignore(x => x.HasOptions);
        });

        b.Entity<ComboPart>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasMany(x => x.Choices).WithOne(c => c.ComboPart).HasForeignKey(c => c.ComboPartId).OnDelete(DeleteBehavior.Cascade);
        });

        // An item in a combo is switched off instead of deleted (ProductService).
        b.Entity<ComboChoice>(e => e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict));

        b.Entity<TimeRule>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(Services.TimeRuleService.MaxNameLength).IsRequired();
            e.HasMany(x => x.Targets).WithOne(t => t.TimeRule).HasForeignKey(t => t.TimeRuleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TimeRuleTarget>(e =>
        {
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ProductModifierGroup>(e =>
        {
            e.HasKey(x => new { x.ProductId, x.ModifierGroupId });
            e.HasOne(x => x.ModifierGroup).WithMany().HasForeignKey(x => x.ModifierGroupId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ModifierGroup>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.HasMany(x => x.Options).WithOne(o => o.ModifierGroup).HasForeignKey(o => o.ModifierGroupId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.IsRequired);
        });

        b.Entity<Modifier>(e => e.Property(x => x.Name).HasMaxLength(100).IsRequired());

        // Quantities go to a thousandth of a gram, millilitre or piece; a pack's price finer than a cent, as it may be worked
        // out from a pack of another size.
        b.Entity<Ingredient>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(Services.IngredientService.MaxNameLength).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.PackName).HasMaxLength(40);
            e.Property(x => x.PackSize).HasPrecision(18, 3);
            e.Property(x => x.PackCost).HasPrecision(18, 4);
            e.Property(x => x.Stock).HasPrecision(18, 3);
            e.Property(x => x.ReorderLevel).HasPrecision(18, 3);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.UnitCost);
            e.Ignore(x => x.IsLow);
            e.Ignore(x => x.StockValue);
        });

        b.Entity<RecipeLine>(e =>
        {
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Modifier).WithMany().HasForeignKey(x => x.ModifierId).OnDelete(DeleteBehavior.Cascade);
            // An ingredient can't be deleted while a recipe uses it (IngredientService).
            e.HasOne(x => x.Ingredient).WithMany().HasForeignKey(x => x.IngredientId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ProductId, x.IngredientId }).IsUnique().HasFilter("[ProductId] IS NOT NULL");
            e.HasIndex(x => new { x.ModifierId, x.IngredientId }).IsUnique().HasFilter("[ModifierId] IS NOT NULL");
        });

        b.Entity<IngredientMovement>(e =>
        {
            e.Property(x => x.QuantityChange).HasPrecision(18, 3);
            e.Property(x => x.QuantityAfter).HasPrecision(18, 3);
            e.Property(x => x.Reference).HasMaxLength(32);
            e.Property(x => x.Notes).HasMaxLength(500);
            e.Property(x => x.UnitCost).HasPrecision(18, 6);
            e.HasIndex(x => new { x.IngredientId, x.CreatedAt });
            // The food cost report adds up a period's movements of every ingredient.
            e.HasIndex(x => x.CreatedAt).IncludeProperties(x => new { x.IngredientId, x.Type, x.QuantityChange, x.UnitCost });
            // What a receipt or a waste entry took, to put it back.
            e.HasIndex(x => x.Reference);
            e.HasOne(x => x.Ingredient).WithMany().HasForeignKey(x => x.IngredientId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<WasteEntry>(e =>
        {
            e.Property(x => x.Number).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.At);
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Quantity).HasPrecision(18, 3);
            e.Property(x => x.Notes).HasMaxLength(Services.WasteService.MaxNotesLength);
            // Taken back at two tills at once: the stock is put back only once.
            e.Property(x => x.UndoneAt).IsConcurrencyToken();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UndoneByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Ingredient).WithMany().HasForeignKey(x => x.IngredientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Station>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.PrinterName).HasMaxLength(260);
        });

        b.Entity<KitchenTicket>(e =>
        {
            // The Kitchen page lists the day's tickets, and the ones still to print.
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.PrintedAt);
            e.Property(x => x.CallName).HasMaxLength(60);
            e.Property(x => x.PrintError).HasMaxLength(500);
            e.Property(x => x.Detail).HasMaxLength(200);
            e.Property(x => x.ServerName).HasMaxLength(100);
            e.HasOne(x => x.Order).WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            // A sale deleted for good takes its tickets with it.
            e.HasOne(x => x.Sale).WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Station).WithMany().HasForeignKey(x => x.StationId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(l => l.KitchenTicket).HasForeignKey(l => l.KitchenTicketId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.IsPrinted);
        });

        b.Entity<KitchenTicketLine>(e =>
        {
            e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Options).HasMaxLength(500).IsRequired();
            e.Property(x => x.Note).HasMaxLength(200);
        });

        b.Entity<SaleLineModifier>(e =>
        {
            e.Property(x => x.GroupName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.SaleLineId);
            // An option deleted from the menu stays on the sales that had it, by name.
            e.HasOne<Modifier>().WithMany().HasForeignKey(x => x.ModifierId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Order>(e =>
        {
            e.Property(x => x.Label).HasMaxLength(Services.OrderService.MaxLabelLength).IsRequired();
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.CancelReason).HasMaxLength(200);
            e.Property(x => x.ApprovedReductionPercent).HasPrecision(9, 4);
            // The list of open orders, which every till reads often, and the orders of a split bill.
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.SplitFromOrderId);
            // Two tills changing or paying the same order at once: the second save is refused.
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne(x => x.OpenedBy).WithMany().HasForeignKey(x => x.OpenedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Sale).WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(l => l.Order).HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Voids).WithOne(v => v.Order).HasForeignKey(v => v.OrderId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.ServiceChargeRemoved);
            e.Ignore(x => x.ItemCount);
            e.Ignore(x => x.NextHeldCourse);
            e.HasOne(x => x.Server).WithMany().HasForeignKey(x => x.ServerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Table).WithMany().HasForeignKey(x => x.TableId).OnDelete(DeleteBehavior.Restrict);
            // Two waiters seating the same table at once: the second is refused. Bills split from an order share its table.
            e.HasIndex(x => x.TableId).IsUnique().HasDatabaseName("IX_Orders_BusyTable")
                .HasFilter("[TableId] IS NOT NULL AND [Status] = 0 AND [SplitFromOrderId] IS NULL");
        });

        b.Entity<DiningArea>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();
            e.HasMany(x => x.Tables).WithOne(t => t.Area).HasForeignKey(t => t.AreaId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DiningTable>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(Services.FloorPlanService.MaxNameLength).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique().HasFilter("[IsActive] = 1");
            e.Ignore(x => x.Width);
            e.Ignore(x => x.Height);
        });

        b.Entity<OrderLine>(e =>
        {
            // The same lengths as a sale's lines, which they become.
            e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Options).HasMaxLength(500).IsRequired();
            e.Property(x => x.Note).HasMaxLength(200);
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Modifiers).WithOne(m => m.OrderLine).HasForeignKey(m => m.OrderLineId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Parts).WithOne(p => p.OrderLine).HasForeignKey(p => p.OrderLineId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.PriceRuleName).HasMaxLength(Services.TimeRuleService.MaxNameLength);
        });

        b.Entity<OrderLinePart>(LinePart);
        b.Entity<SaleLinePart>(LinePart);

        b.Entity<OrderLineModifier>(e =>
        {
            e.Property(x => x.GroupName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Name).HasMaxLength(100).IsRequired();
            e.HasOne<Modifier>().WithMany().HasForeignKey(x => x.ModifierId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<OrderVoid>(e =>
        {
            e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Options).HasMaxLength(500).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            e.HasIndex(x => x.At);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DailyOrderNumber>(e =>
        {
            e.HasKey(x => new { x.Day, x.Number });
            e.Property(x => x.Number).ValueGeneratedNever();
        });

        b.Entity<Customer>(e =>
        {
            e.Property(x => x.FirstName).HasMaxLength(100).IsRequired();
            e.Property(x => x.LastName).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(30);
            e.HasIndex(x => x.Phone).IsUnique().HasFilter("[Phone] IS NOT NULL");
            e.Property(x => x.Email).HasMaxLength(150);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Ignore(x => x.FullName);
            e.Property(x => x.Address).HasMaxLength(300);
            e.HasOne(x => x.Region).WithMany().HasForeignKey(x => x.RegionId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.TotalSpent);
            e.Ignore(x => x.Visits);
            e.Ignore(x => x.LastVisit);
            e.Ignore(x => x.FullAddress);
        });

        b.Entity<Sale>(e =>
        {
            e.Property(x => x.ReceiptNumber).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.ReceiptNumber).IsUnique();
            e.Ignore(x => x.RefundedTotal);
            e.Ignore(x => x.PriceUnit);
            // Sales history and reports pick sales by date; carrying the amounts, cashier and customer lets a report read
            // the index alone instead of looking up every sale.
            e.HasIndex(x => x.CreatedAt).IncludeProperties(x => new
            {
                x.Status, x.Channel, x.Total, x.Subtotal, x.DiscountTotal, x.TaxTotal, x.DeliveryFee, x.ServiceCharge, x.UserId, x.CustomerId,
            });
            // A customer's total spent, visits and last visit (the customers list).
            e.HasIndex(x => x.CustomerId).IncludeProperties(x => new { x.Status, x.Total, x.CreatedAt });
            e.Property(x => x.TaxRate).HasPrecision(9, 4);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Shift).WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(l => l.Sale).HasForeignKey(l => l.SaleId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Payments).WithOne(p => p.Sale).HasForeignKey(p => p.SaleId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Courier).HasMaxLength(100);
            e.HasIndex(x => x.Courier).IncludeProperties(x => new { x.CreatedAt, x.Status, x.DeliverySettlementId });
            // Each number once a day: two tills taking the same number at once, the second save fails and takes the next.
            e.HasIndex(x => new { x.OrderDay, x.OrderNumber }).IsUnique().HasFilter("[OrderNumber] IS NOT NULL");
            e.Property(x => x.CallName).HasMaxLength(60);
            e.Property(x => x.TableName).HasMaxLength(40);
            e.HasOne(x => x.Server).WithMany().HasForeignKey(x => x.ServerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.AgeCheckedBy).WithMany().HasForeignKey(x => x.AgeCheckedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.DeliveryReference).HasMaxLength(100).UseCollation(CaseInsensitive);
            e.HasIndex(x => x.DeliveryReference);
            e.HasOne(x => x.DeliverySettlement).WithMany(d => d.Sales).HasForeignKey(x => x.DeliverySettlementId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.ItemCount);
            e.Ignore(x => x.TipTotal);
            e.Ignore(x => x.ServiceChargePaid);
            e.Property(x => x.ServiceChargePercent).HasPrecision(9, 4);
            // Void, return and delivery settlement each check the sale wasn't voided or settled at another till meanwhile.
            e.Property(x => x.Status).IsConcurrencyToken();
            e.Property(x => x.DeliverySettlementId).IsConcurrencyToken();
        });

        b.Entity<SaleLine>(e =>
        {
            // Copies of the product's own fields at the time of sale, so the same lengths. Reports group by them, and
            // SQL Server groups text with no length limit about ten times slower.
            e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
            e.Property(x => x.CategoryName).HasMaxLength(100);
            e.Property(x => x.Options).HasMaxLength(500).IsRequired();
            e.Property(x => x.Note).HasMaxLength(200);
            e.Property(x => x.Sku).HasMaxLength(64).IsRequired();
            // Item counts in sales history, and everything a report reads from a line, so a report over months doesn't
            // look up each line on its own.
            e.HasIndex(x => x.SaleId).IncludeProperties(x => new
            {
                x.Quantity, x.ReturnedQuantity, x.ProductId, x.UnitPrice, x.UnitCost, x.LineTotal, x.TaxAmount, x.DiscountAmount,
                x.ProductName, x.CategoryName,
            });
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Modifiers).WithOne(m => m.SaleLine).HasForeignKey(m => m.SaleLineId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Parts).WithOne(p => p.SaleLine).HasForeignKey(p => p.SaleLineId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.PriceRuleName).HasMaxLength(Services.TimeRuleService.MaxNameLength);
            // Two tills returning the same item at once: the second save fails instead of refunding it twice.
            e.Property(x => x.ReturnedQuantity).IsConcurrencyToken();
            e.Ignore(x => x.ReturnableQuantity);
            e.Ignore(x => x.PriceChanged);
        });

        // Payment totals by method for a period.
        b.Entity<Payment>(e => e.HasIndex(x => x.SaleId).IncludeProperties(x => new { x.Method, x.Amount, x.Tip }));

        b.Entity<SaleReturn>(e =>
        {
            e.Property(x => x.ReturnNumber).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.ReturnNumber).IsUnique();
            e.HasIndex(x => x.CreatedAt);
            e.HasIndex(x => x.SaleId).IncludeProperties(x => x.TotalRefund); // returned amounts in sales history
            e.HasOne(x => x.Sale).WithMany().HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(l => l.SaleReturn).HasForeignKey(l => l.SaleReturnId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Refunds).WithOne(r => r.SaleReturn).HasForeignKey(r => r.SaleReturnId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SaleReturnLine>(e =>
            e.HasOne(x => x.SaleLine).WithMany().HasForeignKey(x => x.SaleLineId).OnDelete(DeleteBehavior.Restrict));

        b.Entity<StockMovement>(e =>
        {
            e.HasIndex(x => new { x.ProductId, x.CreatedAt });
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PurchaseOrder>(e =>
        {
            e.Property(x => x.OrderNumber).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.OrderNumber).IsUnique();
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne(l => l.PurchaseOrder).HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
            // Receiving and cancelling on two PCs at once: the second save is refused instead of overwriting the first.
            e.Property(x => x.Status).IsConcurrencyToken();
            e.Ignore(x => x.Total);
            e.Ignore(x => x.TotalUnits);
        });

        b.Entity<PurchaseOrderLine>(e =>
        {
            e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Ingredient).WithMany().HasForeignKey(x => x.IngredientId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.PackSize).HasPrecision(18, 3);
            e.Property(x => x.QuantityReceived).IsConcurrencyToken();
            e.Ignore(x => x.ItemName);
            e.Ignore(x => x.ItemDetail);
            e.Ignore(x => x.LineTotal);
            e.Ignore(x => x.QuantityOutstanding);
        });

        b.Entity<Shift>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.Status });
            e.HasIndex(x => new { x.TillId, x.Status });
            // Drawer history and the open-drawer list.
            e.HasIndex(x => new { x.Status, x.ClosedAt });
            e.HasIndex(x => x.OpenedAt);
            e.Property(x => x.TillId).HasMaxLength(40);
            e.Property(x => x.TillName).HasMaxLength(100);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.CurrentUser).WithMany().HasForeignKey(x => x.CurrentUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ClosedBy).WithMany().HasForeignKey(x => x.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Handovers).WithOne(h => h.Shift).HasForeignKey(h => h.ShiftId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.RunningUserId);
            // Closing and taking over the same drawer at the same moment: one of them is refused.
            e.Property(x => x.CurrentUserId).IsConcurrencyToken();
            e.Property(x => x.Status).IsConcurrencyToken();
            e.HasMany(x => x.CashMovements).WithOne(m => m.Shift).HasForeignKey(m => m.ShiftId).OnDelete(DeleteBehavior.Cascade);
            e.Ignore(x => x.Variance);
            e.Ignore(x => x.VarianceLbp);
        });

        b.Entity<ShiftHandover>(e =>
        {
            e.HasOne(x => x.FromUser).WithMany().HasForeignKey(x => x.FromUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ToUser).WithMany().HasForeignKey(x => x.ToUserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<HeldSale>(e => e.Property(x => x.Label).HasMaxLength(100));

        b.Entity<BackupRecord>(e =>
        {
            e.HasIndex(x => x.StartedAt);
            e.Property(x => x.FilePath).HasMaxLength(500);
            e.Property(x => x.Error).HasMaxLength(2000);
        });

        b.Entity<StoreSettings>(e =>
        {
            e.Property(x => x.TaxRate).HasPrecision(9, 4);
            e.Property(x => x.MaxCashierDiscountPercent).HasPrecision(9, 4);
            e.Property(x => x.ServiceChargePercent).HasPrecision(9, 4);
            e.Property(x => x.LoyaltyPointsPerUnit).HasPrecision(18, 4);
            e.Property(x => x.LoyaltyPointValue).HasPrecision(18, 4);
            e.Property(x => x.ReceiptLanguage).HasMaxLength(10);
            e.Property(x => x.CustomerDisplayMessage).HasMaxLength(200);
            e.Property(x => x.Venue).HasConversion<string>().HasMaxLength(30);
            e.Ignore(x => x.ActiveLbpRate);
            e.Ignore(x => x.PriceUnit);
            e.Ignore(x => x.ShowsLbp);
        });

        b.Entity<FeatureSwitch>(e =>
        {
            // By name, so features can be added anywhere in the list without changing what is stored.
            e.Property(x => x.Feature).HasConversion<string>().HasMaxLength(50);
            e.Property(x => x.TillId).HasMaxLength(40);
            e.Property(x => x.Value).HasMaxLength(30).IsRequired();
            // One row per feature for the store (no till) and per till: no filter, so the store's row is unique too.
            e.HasIndex(x => new { x.Feature, x.TillId }).IsUnique().HasFilter(null);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ChangedByUserId).OnDelete(DeleteBehavior.SetNull);
            e.Ignore(x => x.IsOn);
        });

        b.Entity<Region>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.NameAr).HasMaxLength(100);
            e.Ignore(x => x.DisplayName);
            // Lebanon's governorates to start with; stores can add more.
            e.HasData(
                new Region { Id = 1, Name = "Beirut", NameAr = "بيروت", SortOrder = 1 },
                new Region { Id = 2, Name = "Mount Lebanon", NameAr = "جبل لبنان", SortOrder = 2 },
                new Region { Id = 3, Name = "North", NameAr = "الشمال", SortOrder = 3 },
                new Region { Id = 4, Name = "Akkar", NameAr = "عكار", SortOrder = 4 },
                new Region { Id = 5, Name = "Bekaa", NameAr = "البقاع", SortOrder = 5 },
                new Region { Id = 6, Name = "Baalbek-Hermel", NameAr = "بعلبك الهرمل", SortOrder = 6 },
                new Region { Id = 7, Name = "South", NameAr = "الجنوب", SortOrder = 7 },
                new Region { Id = 8, Name = "Nabatieh", NameAr = "النبطية", SortOrder = 8 });
        });

        b.Entity<DeliveryPartner>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100).UseCollation(CaseInsensitive).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.ContactName).HasMaxLength(150);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Phone2).HasMaxLength(40);
            e.Property(x => x.Address).HasMaxLength(300);
            e.Property(x => x.Notes).HasMaxLength(1000);
        });

        b.Entity<DeliverySettlement>(e =>
        {
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.Courier).HasMaxLength(100);
            e.Property(x => x.Reference).HasMaxLength(300);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.Ignore(x => x.Difference);
        });

        b.Entity<AppState>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(2000);
        });

        b.Entity<StoreLogo>(e =>
        {
            e.Property(x => x.Image).HasMaxLength(Services.StoreLogoLimits.MaxBytes).IsRequired();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ExchangeRateChange>(e =>
        {
            e.HasIndex(x => x.ChangedAt);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        SaleMoneyColumns(b);
    }

    /// <summary>
    /// Prices and what is worked out from them. Typed in pounds they stand for whole pounds, which takes more decimals than
    /// the cent (see <see cref="Core.Pricing.MoneyUnit"/>); in a store that types dollars they are still whole cents.
    /// </summary>
    private static void SaleMoneyColumns(ModelBuilder b)
    {
        void Fine<T>(params string[] columns) where T : class
        {
            foreach (var column in columns) b.Entity<T>().Property(column).HasPrecision(18, Core.Pricing.MoneyUnit.Decimals);
        }

        Fine<Product>(nameof(Product.Price), nameof(Product.TakeawayPrice), nameof(Product.DeliveryPrice));
        Fine<Modifier>(nameof(Modifier.Price));
        Fine<ComboChoice>(nameof(ComboChoice.ExtraPrice));
        Fine<TimeRule>(nameof(TimeRule.Value));
        Fine<DeliveryPartner>(nameof(DeliveryPartner.DefaultFee));
        Fine<Customer>(nameof(Customer.StoreCredit));
        Fine<Order>(nameof(Order.CartDiscountValue));
        Fine<OrderLine>(nameof(OrderLine.MenuPrice), nameof(OrderLine.UnitPrice), nameof(OrderLine.RegularPrice), nameof(OrderLine.DiscountValue),
            nameof(OrderLine.BelowCostApprovedAt));
        Fine<OrderLineModifier>(nameof(OrderLineModifier.Price));
        Fine<OrderLinePart>(nameof(OrderLinePart.ExtraPrice));
        Fine<OrderVoid>(nameof(OrderVoid.UnitPrice));
        Fine<Sale>(nameof(Sale.Subtotal), nameof(Sale.DiscountTotal), nameof(Sale.TaxTotal), nameof(Sale.Total), nameof(Sale.ServiceCharge),
            nameof(Sale.ServiceChargeTax), nameof(Sale.CartDiscountValue), nameof(Sale.DeliveryFee));
        Fine<SaleLine>(nameof(SaleLine.UnitPrice), nameof(SaleLine.ListPrice), nameof(SaleLine.RegularPrice), nameof(SaleLine.DiscountAmount),
            nameof(SaleLine.TaxAmount), nameof(SaleLine.LineTotal));
        Fine<SaleLineModifier>(nameof(SaleLineModifier.Price));
        Fine<SaleLinePart>(nameof(SaleLinePart.ExtraPrice));
        Fine<Payment>(nameof(Payment.Amount), nameof(Payment.Tip));
        Fine<SaleReturn>(nameof(SaleReturn.TotalRefund), nameof(SaleReturn.ServiceChargeRefund), nameof(SaleReturn.TaxRefund));
        Fine<SaleReturnRefund>(nameof(SaleReturnRefund.Amount));
        Fine<SaleReturnLine>(nameof(SaleReturnLine.RefundAmount), nameof(SaleReturnLine.TaxAmount));
        Fine<DeliverySettlement>(nameof(DeliverySettlement.Expected), nameof(DeliverySettlement.Received));
    }

    /// <summary>The same lengths as the lines the parts belong to.</summary>
    private static void LinePart<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<T> e) where T : LinePart
    {
        e.Property(x => x.PartName).HasMaxLength(100).IsRequired();
        e.Property(x => x.ProductName).HasMaxLength(200).IsRequired();
        e.Property(x => x.Options).HasMaxLength(500).IsRequired();
        e.HasOne(x => x.Product).WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Restrict);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        BumpVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        BumpVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void BumpVersions()
    {
        foreach (var entry in ChangeTracker.Entries().Where(e => e.State == EntityState.Modified))
        {
            switch (entry.Entity)
            {
                case Product p: p.Version++; break;
                case Customer c: c.Version++; break;
                case Order o: o.Version++; break;
                case Ingredient i: i.Version++; break;
            }
        }
    }
}
