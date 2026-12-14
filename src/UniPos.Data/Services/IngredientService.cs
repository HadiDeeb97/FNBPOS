using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Text;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <param name="Count">Ingredients in use.</param>
/// <param name="Value">What the stock cost.</param>
/// <param name="Low">At or below the level to buy more at, and not below zero.</param>
/// <param name="BelowZero">More was used than the stock said there was: count them.</param>
public sealed record IngredientSummary(int Count, decimal Value, int Low, int BelowZero);

/// <summary>The ingredients and their stock. What each item uses of them is in <see cref="RecipeService"/>.</summary>
public class IngredientService(IDbContextFactory<PosDbContext> factory)
{
    public const int MaxNameLength = 100;

    public async Task<List<Ingredient>> GetAsync(string? search = null, bool lowOnly = false, bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.Ingredients.AsNoTracking().Include(i => i.Supplier).Where(i => includeInactive || i.IsActive);
        if (lowOnly) query = query.Where(i => i.Stock <= i.ReorderLevel);
        foreach (var term in SmartSearch.Terms(search))
        {
            var pattern = SmartSearch.LikePattern(term);
            query = query.Where(i => EF.Functions.Like(i.Name, pattern, "\\") || EF.Functions.Like(i.Supplier!.Name, pattern, "\\"));
        }
        return await query.OrderBy(i => i.Name).ToListAsync(ct);
    }

    public async Task<IngredientSummary> GetSummaryAsync(CancellationToken ct = default)
    {
        var all = await GetAsync(ct: ct);
        return new IngredientSummary(all.Count, all.Sum(i => i.StockValue), all.Count(i => i.IsLow && i.Stock >= 0), all.Count(i => i.Stock < 0));
    }

    /// <summary>
    /// Creates or changes an ingredient. Stock of an existing one is not touched here; <paramref name="openingStock"/> is for
    /// a new one. Another price changes the cost of everything made with it.
    /// </summary>
    public Task<Ingredient> SaveAsync(Ingredient ingredient, decimal openingStock, int userId, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(() => SaveOnceAsync(ingredient, openingStock, userId, ct), ct);

    private async Task<Ingredient> SaveOnceAsync(Ingredient ingredient, decimal openingStock, int userId, CancellationToken ct)
    {
        var name = ingredient.Name.Trim();
        if (name.Length == 0) throw new BusinessRuleException(Loc.T("Err.IngredientNameRequired"));
        if (name.Length > MaxNameLength) throw new BusinessRuleException(Loc.T("Err.IngredientNameLength", MaxNameLength));
        if (!Enum.IsDefined(ingredient.Unit)) throw new BusinessRuleException(Loc.T("Err.ChooseUnit"));
        if (ingredient.PackSize <= 0) throw new BusinessRuleException(Loc.T("Err.PackSizePositive"));
        if (ingredient.PackCost < 0) throw new BusinessRuleException(Loc.T("Err.PriceCostNegative"));
        if (ingredient.ReorderLevel < 0) throw new BusinessRuleException(Loc.T("Err.ReorderNegative"));
        if (openingStock < 0) throw new BusinessRuleException(Loc.T("Err.OpeningStockNegative"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var recipesOn = (await FeatureService.ReadAsync(db, null, ct)).Recipes;
        if (await db.Ingredients.AnyAsync(i => i.Id != ingredient.Id && i.Name == name, ct))
            throw new BusinessRuleException(Loc.T("Err.IngredientNameTaken", name));

        Ingredient entity;
        if (ingredient.Id == 0)
        {
            if (!recipesOn) throw new BusinessRuleException(Loc.T("Err.RecipesOff"));
            entity = db.Ingredients.Add(new Ingredient { Unit = ingredient.Unit }).Entity;
        }
        else
        {
            entity = await FindAsync(db, ingredient.Id, ct);
            // "20" in every recipe and in the history would mean something else.
            if (entity.Unit != ingredient.Unit && await IsUsedAsync(db, entity.Id, ct)) throw new BusinessRuleException(Loc.T("Err.UnitInUse", entity.Name));
            entity.Unit = ingredient.Unit;
            if (!ingredient.IsActive && entity.IsActive) await EnsureNotInRecipesAsync(db, entity, ct);
        }
        entity.Name = name;
        entity.PackName = QueryHelpers.Clean(ingredient.PackName);
        entity.PackSize = ingredient.PackSize;
        entity.PackCost = ingredient.PackCost;
        entity.ReorderLevel = ingredient.ReorderLevel;
        entity.SupplierId = ingredient.SupplierId;
        entity.IsActive = ingredient.IsActive;
        if (ingredient.Id == 0 && openingStock > 0)
            IngredientLedger.Apply(db, entity, openingStock, StockMovementType.InitialStock, userId);
        if (ingredient.Id != 0 && recipesOn) await RecipeCosts.RefreshAsync(db, [entity.Id], ct);

        await SaveAsync(db, name, ct);
        return entity;
    }

    /// <summary>Deletes an ingredient never used; one with a history is switched off instead (false). Refused while a recipe uses it.</summary>
    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var entity = await FindAsync(db, id, ct);
        await EnsureNotInRecipesAsync(db, entity, ct);
        var used = await IsUsedAsync(db, id, ct) || entity.Stock != 0;
        if (used) entity.IsActive = false;
        else db.Ingredients.Remove(entity);
        await SaveAsync(db, entity.Name, ct);
        return !used;
    }

    /// <summary>Adds or takes stock (received without an order, lost, returned, corrected). What is thrown away goes in the waste log.</summary>
    public Task<Ingredient> AdjustAsync(int id, decimal change, StockMovementType type, string? notes, int userId, CancellationToken ct = default)
    {
        if (change == 0) throw new BusinessRuleException(Loc.T("Err.QtyChangeZero"));
        if (type is not (StockMovementType.PurchaseReceipt or StockMovementType.Adjustment))
            throw new BusinessRuleException(Loc.T("Err.SalesAdjustAutomatically"));
        return ChangeAsync(id, _ => change, type, notes, userId, ct);
    }

    /// <summary>Records what was counted; the difference goes in the history.</summary>
    public Task<Ingredient> CountAsync(int id, decimal counted, string? notes, int userId, CancellationToken ct = default)
    {
        if (counted < 0) throw new BusinessRuleException(Loc.T("Err.CountedNegative"));
        return ChangeAsync(id, stock => counted - stock, StockMovementType.StockCount, notes, userId, ct);
    }

    private Task<Ingredient> ChangeAsync(int id, Func<decimal, decimal> change, StockMovementType type, string? notes, int userId, CancellationToken ct) =>
        QueryHelpers.RetryOnTillConflictAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var entity = await FindAsync(db, id, ct);
            var by = change(entity.Stock);
            if (by == 0) return entity;
            IngredientLedger.Apply(db, entity, by, type, userId, notes: QueryHelpers.Clean(notes));
            await SaveAsync(db, entity.Name, ct);
            return entity;
        }, ct);

    public async Task<List<IngredientMovement>> GetMovementsAsync(int ingredientId, int max = 200, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.IngredientMovements.AsNoTracking()
            .Include(m => m.User)
            .Where(m => m.IngredientId == ingredientId)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Take(max).ToListAsync(ct);
    }

    private static async Task<Ingredient> FindAsync(PosDbContext db, int id, CancellationToken ct) =>
        await db.Ingredients.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new BusinessRuleException(Loc.T("Err.IngredientNotFound"));

    private static async Task<bool> IsUsedAsync(PosDbContext db, int id, CancellationToken ct) =>
        await db.RecipeLines.AnyAsync(r => r.IngredientId == id, ct)
        || await db.IngredientMovements.AnyAsync(m => m.IngredientId == id, ct)
        || await db.WasteEntries.AnyAsync(w => w.IngredientId == id, ct)
        || await db.PurchaseOrderLines.AnyAsync(l => l.IngredientId == id, ct);

    private static async Task EnsureNotInRecipesAsync(PosDbContext db, Ingredient ingredient, CancellationToken ct)
    {
        var users = await db.RecipeLines.Where(r => r.IngredientId == ingredient.Id)
            .Select(r => r.Product != null ? r.Product.Name : r.Modifier!.Name).OrderBy(n => n).Take(5).ToListAsync(ct);
        if (users.Count > 0) throw new BusinessRuleException(Loc.T("Err.IngredientInRecipes", ingredient.Name, string.Join(", ", users)));
    }

    private static async Task SaveAsync(PosDbContext db, string name, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new TillConflictException(Loc.T("Err.StockChangedRefresh")); // sold at another till meanwhile: tried again
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            throw new BusinessRuleException(Loc.T("Err.IngredientNameTaken", name));
        }
    }
}
