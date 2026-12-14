using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Menu;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>Every change of an ingredient's stock goes through here, so its history always adds up.</summary>
internal static class IngredientLedger
{
    /// <summary>
    /// Stock may go below zero: a sale is never stopped because of a count. <paramref name="unitCost"/> is for putting back what
    /// was taken at another price; the ingredient's own otherwise.
    /// </summary>
    public static void Apply(PosDbContext db, Ingredient ingredient, decimal change, StockMovementType type, int? userId,
        string? reference = null, string? notes = null, decimal? unitCost = null)
    {
        ingredient.Stock += change;
        db.IngredientMovements.Add(new IngredientMovement
        {
            Ingredient = ingredient, IngredientId = ingredient.Id, Type = type, QuantityChange = change, QuantityAfter = ingredient.Stock,
            UnitCost = Math.Round(unitCost ?? ingredient.UnitCost, 6), UserId = userId, Reference = reference, Notes = notes, CreatedAt = DateTime.Now,
        });
    }

    /// <summary>Takes what the recipes of the items sold use, options and the items picked in combos included: one movement per ingredient.</summary>
    public static async Task TakeForSaleAsync(PosDbContext db, IReadOnlyList<PricedLine> lines, string receipt, int userId, CancellationToken ct)
    {
        // Each thing made, with the options picked for it.
        var made = lines.SelectMany(l => l.Parts.Count == 0
            ? [(ProductId: l.Product.Id, Options: OptionIds(l, null), l.Quantity)]
            : l.Parts.Select(p => (ProductId: p.Product.Id, Options: OptionIds(l, p.Number), l.Quantity))).ToList();
        await TakeAsync(db, made, StockMovementType.Sale, receipt, userId, notes: null, ct);
    }

    private static List<int> OptionIds(PricedLine line, int? part) =>
        line.Options.Where(o => o.Part == part && o.ModifierId is not null).Select(o => o.ModifierId!.Value).ToList();

    /// <summary>Takes what making these items uses.</summary>
    public static async Task TakeAsync(PosDbContext db, IReadOnlyList<(int ProductId, List<int> Options, int Quantity)> made,
        StockMovementType type, string reference, int userId, string? notes, CancellationToken ct)
    {
        var productIds = made.Select(m => m.ProductId).Distinct().ToList();
        var optionIds = made.SelectMany(m => m.Options).Distinct().ToList();
        var recipes = await db.RecipeLines.AsNoTracking()
            .Where(r => (r.ProductId != null && productIds.Contains(r.ProductId.Value)) || (r.ModifierId != null && optionIds.Contains(r.ModifierId.Value)))
            .ToListAsync(ct);
        if (recipes.Count == 0) return;
        var items = recipes.Where(r => r.ProductId is not null).ToLookup(r => r.ProductId!.Value);
        var options = recipes.Where(r => r.ModifierId is not null).ToLookup(r => r.ModifierId!.Value);

        var used = made
            .SelectMany(m => RecipeRules.UsedByOne(items[m.ProductId], m.Options.SelectMany(o => options[o]))
                .Select(u => (IngredientId: u.Key, Quantity: u.Value * m.Quantity)))
            .GroupBy(u => u.IngredientId)
            .ToDictionary(g => g.Key, g => g.Sum(u => u.Quantity));
        var ids = used.Keys.ToList();
        foreach (var ingredient in await db.Ingredients.Where(i => ids.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync(ct))
            Apply(db, ingredient, -used[ingredient.Id], type, userId, reference, notes);
    }

    /// <summary>
    /// Puts back exactly what <paramref name="reference"/> (a receipt, a waste entry) took, read from the history: the recipes
    /// may have changed since.
    /// </summary>
    public static async Task PutBackAsync(PosDbContext db, string reference, StockMovementType taken, StockMovementType type, int userId, string notes,
        CancellationToken ct)
    {
        var moved = await db.IngredientMovements.AsNoTracking()
            .Where(m => m.Reference == reference && m.Type == taken)
            .GroupBy(m => m.IngredientId)
            .Select(g => new { g.Key, Change = g.Sum(m => m.QuantityChange), Cost = g.Sum(m => m.QuantityChange * m.UnitCost) })
            .ToDictionaryAsync(x => x.Key, ct);
        if (moved.Count == 0) return;
        var ids = moved.Keys.ToList();
        foreach (var ingredient in await db.Ingredients.Where(i => ids.Contains(i.Id)).OrderBy(i => i.Id).ToListAsync(ct))
            if (moved[ingredient.Id] is { Change: not 0 } taking)
                Apply(db, ingredient, -taking.Change, type, userId, reference, notes, taking.Cost / taking.Change);
    }
}

/// <summary>
/// Keeps the cost of items and options that have a recipe equal to what their ingredients cost, so prices, margins and
/// reports read the cost where they always did.
/// </summary>
internal static class RecipeCosts
{
    /// <summary>Works out the cost again of everything that uses these ingredients; saved by the caller.</summary>
    public static async Task RefreshAsync(PosDbContext db, List<int> ingredientIds, CancellationToken ct)
    {
        if (ingredientIds.Count == 0) return;
        var affected = db.RecipeLines.AsNoTracking().Where(r => ingredientIds.Contains(r.IngredientId));
        var products = await affected.Where(r => r.ProductId != null).Select(r => r.ProductId!.Value).Distinct().ToListAsync(ct);
        var modifiers = await affected.Where(r => r.ModifierId != null).Select(r => r.ModifierId!.Value).Distinct().ToListAsync(ct);
        await SetAsync(db, products, modifiers, ct);
    }

    /// <summary>The same for every recipe: the recipes were just switched on.</summary>
    public static async Task RefreshAllAsync(PosDbContext db, CancellationToken ct) =>
        await RefreshAsync(db, await db.RecipeLines.Select(r => r.IngredientId).Distinct().ToListAsync(ct), ct);

    private static async Task SetAsync(PosDbContext db, List<int> productIds, List<int> modifierIds, CancellationToken ct)
    {
        // Tracked: an ingredient whose cost was just changed, but not saved yet, is read as changed.
        var lines = await db.RecipeLines.Include(r => r.Ingredient)
            .Where(r => (r.ProductId != null && productIds.Contains(r.ProductId.Value)) || (r.ModifierId != null && modifierIds.Contains(r.ModifierId.Value)))
            .ToListAsync(ct);
        foreach (var product in await db.Products.Where(p => productIds.Contains(p.Id)).ToListAsync(ct))
            product.Cost = Cost(lines.Where(l => l.ProductId == product.Id));
        foreach (var modifier in await db.Modifiers.Where(m => modifierIds.Contains(m.Id)).ToListAsync(ct))
            modifier.Cost = Cost(lines.Where(l => l.ModifierId == modifier.Id));
    }

    public static decimal Cost(IEnumerable<RecipeLine> lines) => RecipeRules.Cost(lines.Select(l => (l.Quantity, l.Ingredient!.UnitCost)));
}
