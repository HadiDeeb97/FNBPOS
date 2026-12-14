using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Menu;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>What a recipe is for: an item of the menu, or an option.</summary>
public sealed record RecipeTarget(int Id, bool IsOption);

/// <param name="Group">The item's category, or the option's group.</param>
/// <param name="Cost">What one costs: from its recipe, or as typed when it has none.</param>
/// <param name="FoodCostPercent">The cost as a share of the price without tax; null when it has no price.</param>
public sealed record RecipeRow(RecipeTarget Target, string Name, string Group, decimal Price, decimal Cost, bool HasRecipe, decimal? FoodCostPercent);

/// <summary>What each item and option uses of the ingredients, and what that makes it cost.</summary>
public class RecipeService(IDbContextFactory<PosDbContext> factory)
{
    /// <summary>
    /// The items and options that can have a recipe. Not combos (each item picked has its own) nor items counted in stock
    /// (they are bought ready).
    /// </summary>
    public async Task<List<RecipeRow>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var settings = await db.Settings.AsNoTracking().OrderBy(s => s.Id).FirstOrDefaultAsync(ct) ?? new StoreSettings();
        decimal? Percent(decimal cost, decimal price) => RecipeRules.FoodCostPercent(cost, price, settings.TaxRate, settings.PricesIncludeTax);

        var items = await db.Products.AsNoTracking()
            .Where(p => p.IsActive && !p.IsCombo && !p.TrackStock)
            .OrderBy(p => p.Category!.Name).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name, Group = p.Category!.Name, p.Price, p.Cost, HasRecipe = db.RecipeLines.Any(r => r.ProductId == p.Id) })
            .ToListAsync(ct);
        var options = await db.Modifiers.AsNoTracking()
            .Where(m => m.IsActive && m.ModifierGroup!.IsActive)
            .OrderBy(m => m.ModifierGroup!.Name).ThenBy(m => m.SortOrder).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.Name, Group = m.ModifierGroup!.Name, m.Price, m.Cost, HasRecipe = db.RecipeLines.Any(r => r.ModifierId == m.Id) })
            .ToListAsync(ct);
        return
        [
            .. items.Select(p => new RecipeRow(new RecipeTarget(p.Id, false), p.Name, p.Group, p.Price, p.Cost, p.HasRecipe, Percent(p.Cost, p.Price))),
            .. options.Select(m => new RecipeRow(new RecipeTarget(m.Id, true), m.Name, m.Group, m.Price, m.Cost, m.HasRecipe, Percent(m.Cost, m.Price))),
        ];
    }

    /// <summary>The recipe, with its ingredients.</summary>
    public async Task<List<RecipeLine>> GetLinesAsync(RecipeTarget target, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await Of(db.RecipeLines.AsNoTracking(), target).Include(r => r.Ingredient).OrderBy(r => r.Id).ToListAsync(ct);
    }

    /// <summary>The items and options whose cost comes from their recipe, so it isn't typed; none while recipes are off.</summary>
    public async Task<HashSet<RecipeTarget>> GetCostedAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        if (!(await FeatureService.ReadAsync(db, null, ct)).Recipes) return [];
        var owners = await db.RecipeLines.AsNoTracking().Select(r => new { r.ProductId, r.ModifierId }).Distinct().ToListAsync(ct);
        return owners.Select(o => o.ProductId is { } p ? new RecipeTarget(p, false) : new RecipeTarget(o.ModifierId!.Value, true)).ToHashSet();
    }

    /// <summary>
    /// Replaces the recipe with these ingredients and amounts, and works out the cost. With none, the item has no recipe any
    /// more and keeps the cost it had, to be typed from then on.
    /// </summary>
    public async Task SaveAsync(RecipeTarget target, IReadOnlyList<(int IngredientId, decimal Quantity)> lines, CancellationToken ct = default)
    {
        if (lines.Any(l => l.Quantity == 0)) throw new BusinessRuleException(Loc.T("Err.RecipeAmountZero"));
        if (!target.IsOption && lines.Any(l => l.Quantity < 0)) throw new BusinessRuleException(Loc.T("Err.RecipeAmountNegative"));
        if (lines.GroupBy(l => l.IngredientId).Any(g => g.Count() > 1)) throw new BusinessRuleException(Loc.T("Err.IngredientTwice"));

        await using var db = await factory.CreateDbContextAsync(ct);
        if (!(await FeatureService.ReadAsync(db, null, ct)).Recipes) throw new BusinessRuleException(Loc.T("Err.RecipesOff"));
        var product = target.IsOption ? null : await db.Products.FirstOrDefaultAsync(p => p.Id == target.Id, ct) ?? throw new BusinessRuleException(Loc.T("Err.ItemNotFound"));
        var modifier = target.IsOption ? await db.Modifiers.FirstOrDefaultAsync(m => m.Id == target.Id, ct) ?? throw new BusinessRuleException(Loc.T("Err.ItemNotFound")) : null;
        if (product is { IsCombo: true }) throw new BusinessRuleException(Loc.T("Err.ComboHasNoRecipe"));
        if (product is { TrackStock: true } && lines.Count > 0) throw new BusinessRuleException(Loc.T("Err.CountedHasRecipe", product.Name));

        var ids = lines.Select(l => l.IngredientId).ToList();
        var ingredients = await db.Ingredients.Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var old = await Of(db.RecipeLines, target).ToListAsync(ct);
        // One switched off stays where it already is, but isn't added.
        if (ids.Any(id => !ingredients.TryGetValue(id, out var i) || (!i.IsActive && old.All(o => o.IngredientId != id))))
            throw new BusinessRuleException(Loc.T("Err.IngredientNotFound"));

        db.RecipeLines.RemoveRange(old.Where(o => !ids.Contains(o.IngredientId)));
        foreach (var (ingredientId, quantity) in lines)
        {
            var line = old.FirstOrDefault(o => o.IngredientId == ingredientId);
            if (line is null) db.RecipeLines.Add(line = new RecipeLine { ProductId = product?.Id, ModifierId = modifier?.Id, IngredientId = ingredientId });
            line.Quantity = Math.Round(quantity, 3, MidpointRounding.AwayFromZero);
        }

        if (lines.Count > 0)
        {
            var cost = RecipeRules.Cost(lines.Select(l => (l.Quantity, ingredients[l.IngredientId].UnitCost)));
            if (product is not null) product.Cost = cost;
            if (modifier is not null) modifier.Cost = cost;
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || QueryHelpers.IsUniqueViolation(ex))
        {
            throw new BusinessRuleException(Loc.T("Err.RecipeChanged"));
        }
    }

    private static IQueryable<RecipeLine> Of(IQueryable<RecipeLine> lines, RecipeTarget target) =>
        target.IsOption ? lines.Where(r => r.ModifierId == target.Id) : lines.Where(r => r.ProductId == target.Id);
}
