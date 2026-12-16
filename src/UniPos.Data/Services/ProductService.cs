using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Features;
using UniPos.Core.Pricing;
using UniPos.Core.Text;
using Microsoft.EntityFrameworkCore;
using UniPos.Core.Localization;

namespace UniPos.Data.Services;

/// <summary>An item of the menu in a list to choose from.</summary>
public sealed record ItemChoice(int Id, string Name, bool IsCombo);

/// <summary>The menu: items, with the modifier groups each one offers.</summary>
public class ProductService(IDbContextFactory<PosDbContext> factory)
{
    /// <summary>Most items a list shows at once (alphabetical); a search or category narrows it.</summary>
    public const int ProductListLimit = 500;

    /// <summary>First code given to an item made without one.</summary>
    internal const int FirstCode = 101;

    public async Task<List<Product>> SearchAsync(string? text = null, int? categoryId = null, bool includeInactive = false,
        CancellationToken ct = default, int max = ProductListLimit)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Products.AsNoTracking().Where(p => includeInactive || p.IsActive);

        if (categoryId is not null) query = query.Where(p => p.CategoryId == categoryId);
        foreach (var term in SmartSearch.Terms(text))
        {
            var pattern = SmartSearch.LikePattern(term);
            query = query.Where(p =>
                EF.Functions.Like(p.Name, pattern, "\\") ||
                EF.Functions.Like(p.Sku, pattern, "\\") ||
                EF.Functions.Like(p.Category!.Name, pattern, "\\") ||
                EF.Functions.Like(p.Supplier!.Name, pattern, "\\") ||
                (p.Barcode != null && p.Barcode == term));
        }

        // Ids first, then the details of just those (see SearchItemsAsync).
        var ids = await query.OrderBy(p => p.Name).ThenBy(p => p.Id).Select(p => p.Id).Take(max).ToListAsync(ct);
        return await LoadAsync(db, ids, ct);
    }

    /// <summary>Every item on the menu by name, for choosing what goes in a combo or has a happy hour.</summary>
    public async Task<List<ItemChoice>> GetChoicesAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Products.AsNoTracking().Where(p => p.IsActive).OrderBy(p => p.Name)
            .Select(p => new ItemChoice(p.Id, p.Name, p.IsCombo)).ToListAsync(ct);
    }

    public async Task<Product?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return (await LoadAsync(db, [id], ct)).FirstOrDefault();
    }

    /// <summary>Items with everything the register needs: category, supplier, and their groups with every option.</summary>
    public async Task<List<Product>> GetItemsAsync(IEnumerable<int> ids, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await LoadAsync(db, ids.Distinct().ToList(), ct);
    }

    /// <summary>The items with these ids, in this order.</summary>
    internal static async Task<List<Product>> LoadAsync(PosDbContext db, List<int> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var found = await WithOptions(db.Products.AsNoTracking())
            .Include(p => p.Supplier)
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);
        var combos = found.Values.Where(p => p.IsCombo).Select(p => p.Id).ToList();
        if (combos.Count > 0)
        {
            var parts = (await PartsOf(db, combos).AsNoTracking().ToListAsync(ct)).ToLookup(p => p.ProductId);
            foreach (var id in combos) found[id].ComboParts = parts[id].ToList();
        }
        return ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    /// <summary>The parts of these combos, with every item that can be picked and its own options.</summary>
    internal static IQueryable<ComboPart> PartsOf(PosDbContext db, List<int> comboIds) =>
        db.ComboParts
            .Include(p => p.Choices).ThenInclude(c => c.Product).ThenInclude(p => p!.Category)
            .Include(p => p.Choices).ThenInclude(c => c.Product).ThenInclude(p => p!.Station)
            .Include(p => p.Choices).ThenInclude(c => c.Product).ThenInclude(p => p!.ModifierGroups).ThenInclude(g => g.ModifierGroup).ThenInclude(g => g!.Options)
            .Where(p => comboIds.Contains(p.ProductId))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .AsSplitQuery();

    /// <summary>An item with its category and its groups with all their options (switched-off ones too: the caller filters).</summary>
    internal static IQueryable<Product> WithOptions(IQueryable<Product> query) =>
        query.Include(p => p.Category)
            .Include(p => p.Station)
            .Include(p => p.ModifierGroups).ThenInclude(g => g.ModifierGroup).ThenInclude(g => g!.Options)
            .AsSplitQuery();

    /// <summary>Exact match on barcode or code: what a scanner or a quick code sends.</summary>
    public async Task<Product?> FindByCodeAsync(string code, CancellationToken ct = default)
    {
        code = code.Trim();
        if (code.Length == 0) return null;

        // A 12-digit UPC is the same code as the 13-digit EAN with a leading 0, and scanners send either form.
        var other = SameCodeOtherForm(code) ?? code;

        await using var db = await factory.CreateDbContextAsync(ct);
        // "Barcode != null" lets SQL Server use the barcode index (it only holds rows that have one).
        var id = await db.Products.AsNoTracking()
            .Where(p => p.IsActive && ((p.Barcode != null && (p.Barcode == code || p.Barcode == other)) || p.Sku == code))
            .OrderByDescending(p => p.Barcode == code || p.Sku == code) // the code exactly as scanned first
            .Select(p => (int?)p.Id)
            .FirstOrDefaultAsync(ct);
        return id is null ? null : (await LoadAsync(db, [id.Value], ct)).FirstOrDefault();
    }

    /// <summary>"0012345678905" ↔ "012345678905": a UPC-A as EAN-13 and back; null for any other code.</summary>
    internal static string? SameCodeOtherForm(string code) => code switch
    {
        { Length: 13 } when code[0] == '0' && code.All(char.IsAsciiDigit) => code[1..],
        { Length: 12 } when code.All(char.IsAsciiDigit) => "0" + code,
        _ => null,
    };

    /// <summary>A trivial round trip to the database, to tell a slow server/PC apart from a slow search.</summary>
    public async Task<TimeSpan> PingAsync(CancellationToken ct = default)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
        return watch.Elapsed;
    }

    /// <summary>Free-text lookup for the register (name, code, category, barcode): items on the menu now.</summary>
    public async Task<List<Product>> SearchItemsAsync(string text, int max = 100, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Products.AsNoTracking().Where(p => p.IsActive);

        // Every word must match something, in any order, so "nutella banana" narrows nicely.
        var terms = SmartSearch.Terms(text);
        if (terms.Count == 0) return [];
        foreach (var term in terms)
        {
            var pattern = SmartSearch.LikePattern(term);
            query = query.Where(p =>
                EF.Functions.Like(p.Name, pattern, "\\") ||
                EF.Functions.Like(p.Category!.Name, pattern, "\\") ||
                EF.Functions.Like(p.Sku, pattern, "\\") ||
                (p.Barcode != null && p.Barcode == term));
        }

        // Best matches first: an exact code, then names starting with the first word. Ids first (sorting narrow rows
        // is quick), then the full details of just those.
        var whole = text.Trim();
        var startsWith = SmartSearch.LikePattern(terms[0])[1..];
        var ids = await query
            .OrderByDescending(p => p.Barcode == whole || p.Sku == whole)
            .ThenByDescending(p => EF.Functions.Like(p.Name, startsWith, "\\"))
            .ThenBy(p => p.Name).ThenBy(p => p.Id)
            .Select(p => p.Id)
            .Take(max)
            .ToListAsync(ct);
        return await LoadAsync(db, ids, ct);
    }

    /// <summary>
    /// Creates or updates an item and the groups it offers (replaced as given). Stock of an existing item is not touched
    /// here (use the stock screen); a new counted item may carry its opening stock in <see cref="Product.StockQuantity"/>.
    /// </summary>
    public async Task<Product> SaveAsync(Product product, int userId, CancellationToken ct = default)
    {
        Validate(product);

        await using var db = await factory.CreateDbContextAsync(ct);
        if (!await db.Categories.AnyAsync(c => c.Id == product.CategoryId, ct))
            throw new BusinessRuleException(Loc.T("Err.ChooseValidCategory"));

        // A name already used by another item (any case, extra spaces ignored; deactivated ones too) is refused.
        var name = product.Name.Trim();
        if (await db.Products.AnyAsync(p => p.Id != product.Id && EF.Functions.Collate(p.Name, "Latin1_General_100_CI_AS") == name, ct))
            throw new BusinessRuleException(Loc.T("Err.ProductNameTaken", name));

        var groupIds = product.ModifierGroups.Select(g => g.ModifierGroupId).ToList();
        if (groupIds.Count != groupIds.Distinct().Count()) throw new BusinessRuleException(Loc.T("Err.GroupTwice"));
        if (await db.ModifierGroups.CountAsync(g => groupIds.Contains(g.Id), ct) != groupIds.Count)
            throw new BusinessRuleException(Loc.T("Err.GroupNotFound"));
        if (product.StationId is { } stationId && !await db.Stations.AnyAsync(s => s.Id == stationId, ct))
            throw new BusinessRuleException(Loc.T("Err.StationNotFound"));
        if (product.IsCombo) await CheckComboAsync(db, product, ct);

        Product entity;
        var isNew = product.Id == 0;
        if (isNew)
        {
            entity = new Product { CreatedAt = DateTime.Now };
            db.Products.Add(entity);
        }
        else
        {
            entity = await db.Products.Include(p => p.ModifierGroups).Include(p => p.ComboParts).ThenInclude(c => c.Choices).AsSplitQuery().FirstOrDefaultAsync(p => p.Id == product.Id, ct)
                     ?? throw new BusinessRuleException(Loc.T("Err.ProductNotFound"));
        }

        var unit = await SettingsService.ReadPriceUnitAsync(db, ct);
        entity.Name = name;
        entity.Description = QueryHelpers.Clean(product.Description);
        entity.CategoryId = product.CategoryId;
        entity.SupplierId = product.SupplierId;
        entity.Price = unit.Round(product.Price);
        entity.TakeawayPrice = product.TakeawayPrice is { } takeaway ? unit.Round(takeaway) : null;
        entity.DeliveryPrice = product.DeliveryPrice is { } delivery ? unit.Round(delivery) : null;
        entity.SoldOut = product.SoldOut;
        entity.AgeRestricted = product.AgeRestricted;
        // A combo is made, costed and counted as the items picked in it.
        if (product.IsCombo && !isNew && entity is { TrackStock: true, StockQuantity: not 0 }) throw new BusinessRuleException(Loc.T("Err.ComboHasStock"));
        entity.IsCombo = product.IsCombo;
        entity.StationId = product.IsCombo ? null : product.StationId;
        entity.Cost = product.IsCombo ? 0 : Money.Round(product.Cost);
        var recipe = isNew ? [] : await db.RecipeLines.AsNoTracking().Include(r => r.Ingredient).Where(r => r.ProductId == product.Id).ToListAsync(ct);
        if (recipe.Count > 0)
        {
            // What it is made of is either counted itself, or its ingredients are: never both.
            if (product.IsCombo || product.TrackStock) throw new BusinessRuleException(Loc.T("Err.ItemHasRecipe", name));
            if ((await FeatureService.ReadAsync(db, null, ct)).Recipes) entity.Cost = RecipeCosts.Cost(recipe);
        }
        entity.TrackStock = product is { IsCombo: false, TrackStock: true };
        entity.ReorderLevel = Math.Max(0, product.ReorderLevel);
        entity.IsActive = product.IsActive;

        var sku = QueryHelpers.Clean(product.Sku)?.ToUpperInvariant() ?? await NextCodeAsync(db, ct);
        if (await db.Products.AnyAsync(p => p.Id != product.Id && p.Sku == sku, ct))
            throw new BusinessRuleException(Loc.T("Err.SkuUsed", sku));
        entity.Sku = sku;

        var barcode = QueryHelpers.Clean(product.Barcode);
        if (barcode is not null && await db.Products.AnyAsync(p => p.Id != product.Id && p.Barcode == barcode, ct))
            throw new BusinessRuleException(Loc.T("Err.BarcodeUsed", barcode));
        entity.Barcode = barcode;

        SetParts(db, entity, product.IsCombo ? product.ComboParts : [], unit);

        entity.ModifierGroups.Clear();
        foreach (var (link, order) in (product.IsCombo ? [] : product.ModifierGroups).Select((g, i) => (g, i)))
            entity.ModifierGroups.Add(new ProductModifierGroup { ModifierGroupId = link.ModifierGroupId, SortOrder = order });

        if (isNew && entity.TrackStock)
        {
            if (product.StockQuantity < 0) throw new BusinessRuleException(Loc.T("Err.OpeningStockNegative"));
            if (product.StockQuantity > 0)
                StockLedger.Apply(db, entity, product.StockQuantity, StockMovementType.InitialStock, userId, notes: "Opening stock");
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(Loc.T("Err.ProductChanged"));
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            // Another PC saved the same new code or barcode a moment earlier; saving again picks a fresh one.
            throw new BusinessRuleException(Loc.T("Err.CodeTakenMeanwhile"));
        }

        return (await GetAsync(entity.Id, ct))!;
    }

    private static async Task CheckComboAsync(PosDbContext db, Product combo, CancellationToken ct)
    {
        if (combo.ComboParts.Count == 0) throw new BusinessRuleException(Loc.T("Err.ComboNeedsPart"));
        if (combo.ComboParts.Any(p => string.IsNullOrWhiteSpace(p.Name))) throw new BusinessRuleException(Loc.T("Err.ComboPartName"));
        foreach (var part in combo.ComboParts)
        {
            if (part.Choices.Count == 0) throw new BusinessRuleException(Loc.T("Err.ComboPartEmpty", part.Name.Trim()));
            if (part.Choices.Any(c => c.ExtraPrice < 0)) throw new BusinessRuleException(Loc.T("Err.PriceCostNegative"));
            if (part.Choices.GroupBy(c => c.ProductId).Any(g => g.Count() > 1)) throw new BusinessRuleException(Loc.T("Err.ComboChoiceTwice", part.Name.Trim()));
        }
        var ids = combo.ComboParts.SelectMany(p => p.Choices).Select(c => c.ProductId).Distinct().ToList();
        if (await db.Products.CountAsync(p => ids.Contains(p.Id) && !p.IsCombo && p.Id != combo.Id, ct) != ids.Count)
            throw new BusinessRuleException(Loc.T("Err.ComboInCombo"));
        if (combo.Id != 0 && await db.ComboChoices.AnyAsync(c => c.ProductId == combo.Id, ct))
            throw new BusinessRuleException(Loc.T("Err.ComboInCombo"));
    }

    /// <summary>
    /// The parts as given. Parts and choices that stay keep their ids, so a combo waiting in a cart at another till still
    /// fits after its price or name was changed.
    /// </summary>
    private static void SetParts(PosDbContext db, Product entity, IReadOnlyList<ComboPart> parts, MoneyUnit unit)
    {
        var keep = parts.Where(p => p.Id != 0).Select(p => p.Id).ToHashSet();
        foreach (var gone in entity.ComboParts.Where(p => !keep.Contains(p.Id)).ToList())
        {
            entity.ComboParts.Remove(gone);
            db.ComboParts.Remove(gone);
        }
        foreach (var (incoming, order) in parts.Select((p, i) => (p, i)))
        {
            var part = incoming.Id == 0 ? null : entity.ComboParts.FirstOrDefault(p => p.Id == incoming.Id);
            if (part is null) entity.ComboParts.Add(part = new ComboPart());
            part.Name = incoming.Name.Trim();
            part.SortOrder = order;

            var products = incoming.Choices.Select(c => c.ProductId).ToHashSet();
            foreach (var gone in part.Choices.Where(c => !products.Contains(c.ProductId)).ToList())
            {
                part.Choices.Remove(gone);
                db.ComboChoices.Remove(gone);
            }
            foreach (var (wanted, at) in incoming.Choices.Select((c, i) => (c, i)))
            {
                var choice = part.Choices.FirstOrDefault(c => c.ProductId == wanted.ProductId);
                if (choice is null) part.Choices.Add(choice = new ComboChoice { ProductId = wanted.ProductId });
                choice.ExtraPrice = unit.Round(wanted.ExtraPrice);
                choice.SortOrder = at;
            }
        }
    }

    /// <summary>True while the store has no menu yet (no item, no category): a sample menu can be added.</summary>
    public async Task<bool> IsMenuEmptyAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return !await db.Products.AnyAsync(ct) && !await db.Categories.AnyAsync(ct);
    }

    /// <summary>Adds the starter menu for the kind of place (categories, stations, options, items) to an empty store.</summary>
    public async Task AddSampleMenuAsync(Venue venue, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Products.AnyAsync(ct) || await db.Categories.AnyAsync(ct)) throw new BusinessRuleException(Loc.T("Err.MenuNotEmpty"));
        Seeding.SampleMenus.Add(db, venue);
        // Its prices are in dollars: round ones in pounds where the store types pounds.
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new StoreSettings();
        if (settings.PriceUnit.IsLbp) StorePrices.ChangeMenu(db, StorePrices.ToLbp(settings.PriceUnit, settings.LbpRounding));
        if (venue == Venue.Restaurant && !await db.DiningTables.AnyAsync(ct)) Seeding.SampleMenus.AddFloorPlan(db);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Marks an item sold out (or back) at once, from the register or the menu list.</summary>
    public async Task SetSoldOutAsync(int productId, bool soldOut, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var product = await db.Products.FindAsync([productId], ct) ?? throw new BusinessRuleException(Loc.T("Err.ProductNotFound"));
        product.SoldOut = soldOut;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The next free numeric code: one more than the highest numeric code in use, from 101.</summary>
    internal static async Task<string> NextCodeAsync(PosDbContext db, CancellationToken ct)
    {
        var codes = await db.Products.Select(p => p.Sku).ToListAsync(ct);
        var highest = codes.Select(c => int.TryParse(c, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return Math.Max(highest + 1, FirstCode).ToString();
    }

    /// <summary>Deletes an item that was never sold or ordered; otherwise deactivates it.</summary>
    public async Task<bool> DeleteAsync(int productId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == productId, ct);
        if (product is null) return false;

        if (await HasHistoryAsync(db, productId, ct) || (product.TrackStock && product.StockQuantity != 0))
        {
            product.IsActive = false;
            await db.SaveChangesAsync(ct);
            return false;
        }

        db.Products.Remove(product);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Sold, ordered, or stock moved other than the opening stock (adjustments, write-offs, counts): deleting would
    /// erase that history, so such items are deactivated instead. So are items offered in a combo.
    /// </summary>
    private static async Task<bool> HasHistoryAsync(PosDbContext db, int productId, CancellationToken ct) =>
        await db.SaleLines.AnyAsync(l => l.ProductId == productId, ct)
        || await db.OrderLines.AnyAsync(l => l.ProductId == productId, ct)
        || await db.ComboChoices.AnyAsync(c => c.ProductId == productId, ct)
        || await db.SaleLineParts.AnyAsync(p => p.ProductId == productId, ct)
        || await db.OrderLineParts.AnyAsync(p => p.ProductId == productId, ct)
        || await db.PurchaseOrderLines.AnyAsync(l => l.ProductId == productId, ct)
        || await db.WasteEntries.AnyAsync(w => w.ProductId == productId, ct)
        || await db.StockMovements.AnyAsync(m => m.ProductId == productId && m.Type != StockMovementType.InitialStock, ct);

    private static void Validate(Product product)
    {
        if (string.IsNullOrWhiteSpace(product.Name)) throw new BusinessRuleException(Loc.T("Err.ProductNameRequired"));
        if (product.CategoryId == 0) throw new BusinessRuleException(Loc.T("Err.ChooseCategory"));
        if (product.Price < 0 || product.Cost < 0 || product.TakeawayPrice < 0 || product.DeliveryPrice < 0) throw new BusinessRuleException(Loc.T("Err.PriceCostNegative"));
    }
}
