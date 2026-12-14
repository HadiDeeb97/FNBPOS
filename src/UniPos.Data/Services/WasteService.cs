using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>What was thrown away: an ingredient (in its own unit), or whole items of the menu.</summary>
public sealed record WasteRequest(int? IngredientId, int? ProductId, decimal Quantity, WasteReason Reason, string? Notes, int UserId);

/// <summary>The log of what was thrown away. Logging it takes it out of stock: the ingredient, the counted item, or what the item's recipe uses.</summary>
public class WasteService(IDbContextFactory<PosDbContext> factory)
{
    private const string Prefix = "W";
    public const int MaxNotesLength = 200;

    public async Task<List<WasteEntry>> GetAsync(DateTime from, DateTime to, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.WasteEntries.AsNoTracking()
            .Include(w => w.User)
            .Where(w => w.At >= from && w.At < to && w.UndoneAt == null)
            .OrderByDescending(w => w.At).ThenByDescending(w => w.Id)
            .ToListAsync(ct);
    }

    public Task<WasteEntry> RecordAsync(WasteRequest request, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(() => RecordOnceAsync(request, ct), ct);

    private async Task<WasteEntry> RecordOnceAsync(WasteRequest request, CancellationToken ct)
    {
        if (request.IngredientId is null == request.ProductId is null) throw new BusinessRuleException(Loc.T("Err.ChooseWhatWasted"));
        if (request.Quantity <= 0) throw new BusinessRuleException(Loc.T("Err.WasteQtyPositive"));
        if (!Enum.IsDefined(request.Reason)) throw new BusinessRuleException(Loc.T("Inventory.ChooseReason"));
        if (request.Notes?.Trim().Length > MaxNotesLength) throw new BusinessRuleException(Loc.T("Err.LineNoteLength"));

        await using var db = await factory.CreateDbContextAsync(ct);
        if (!(await FeatureService.ReadAsync(db, null, ct)).Recipes) throw new BusinessRuleException(Loc.T("Err.RecipesOff"));

        var now = DateTime.Now;
        var stem = QueryHelpers.DayStem(Prefix, now);
        var last = await QueryHelpers.Highest(db.WasteEntries.Where(w => w.Number.StartsWith(stem)).Select(w => w.Number)).FirstOrDefaultAsync(ct);
        var entry = new WasteEntry
        {
            Number = QueryHelpers.NextNumber(Prefix, now, last),
            At = now, UserId = request.UserId, Quantity = request.Quantity, Reason = request.Reason, Notes = QueryHelpers.Clean(request.Notes),
        };

        if (request.IngredientId is { } ingredientId)
        {
            var ingredient = await db.Ingredients.FirstOrDefaultAsync(i => i.Id == ingredientId, ct) ?? throw new BusinessRuleException(Loc.T("Err.IngredientNotFound"));
            (entry.IngredientId, entry.Name, entry.Unit) = (ingredient.Id, ingredient.Name, ingredient.Unit);
            entry.Cost = Money.Round(request.Quantity * ingredient.UnitCost);
            IngredientLedger.Apply(db, ingredient, -request.Quantity, StockMovementType.Waste, request.UserId, entry.Number, Loc.EnumText(request.Reason));
        }
        else
        {
            var product = await db.Products.FirstOrDefaultAsync(p => p.Id == request.ProductId, ct) ?? throw new BusinessRuleException(Loc.T("Err.ItemNotFound"));
            if (product.IsCombo) throw new BusinessRuleException(Loc.T("Err.WasteCombo"));
            if (request.Quantity != Math.Truncate(request.Quantity) || request.Quantity > 10_000) throw new BusinessRuleException(Loc.T("Err.WasteWholeItems"));
            var quantity = (int)request.Quantity;
            (entry.ProductId, entry.Name) = (product.Id, product.Name);
            entry.Cost = Money.Round(quantity * product.Cost);
            if (product.TrackStock) StockLedger.Apply(db, product, -quantity, StockMovementType.Waste, request.UserId, entry.Number, Loc.EnumText(request.Reason));
            else await IngredientLedger.TakeAsync(db, [(product.Id, [], quantity)], StockMovementType.Waste, entry.Number, request.UserId, $"{quantity} × {product.Name}", ct);
        }

        db.WasteEntries.Add(entry);
        await SaveAsync(db, ct);
        return entry;
    }

    /// <summary>Takes an entry made by mistake off the log and puts back what it took.</summary>
    public Task UndoAsync(int id, int userId, CancellationToken ct = default) =>
        QueryHelpers.RetryOnTillConflictAsync(async () =>
        {
            await using var db = await factory.CreateDbContextAsync(ct);
            var entry = await db.WasteEntries.Include(w => w.Product).FirstOrDefaultAsync(w => w.Id == id && w.UndoneAt == null, ct)
                        ?? throw new BusinessRuleException(Loc.T("Err.WasteNotFound"));
            var note = Loc.T("Waste.Undone");
            if (entry.Product is { } product && await db.StockMovements.AnyAsync(
                    m => m.ProductId == product.Id && m.Type == StockMovementType.Waste && m.Reference == entry.Number, ct))
                StockLedger.Apply(db, product, (int)entry.Quantity, StockMovementType.Waste, userId, entry.Number, note);
            await IngredientLedger.PutBackAsync(db, entry.Number, StockMovementType.Waste, StockMovementType.Waste, userId, note, ct);
            entry.UndoneAt = DateTime.Now;
            entry.UndoneByUserId = userId;
            await SaveAsync(db, ct);
            return true;
        }, ct);

    private static async Task SaveAsync(PosDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new TillConflictException(Loc.T("Err.StockChangedRefresh"));
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            throw new TillConflictException(Loc.T("Err.StockChangedRefresh")); // the same number at another till: the next one
        }
    }
}
