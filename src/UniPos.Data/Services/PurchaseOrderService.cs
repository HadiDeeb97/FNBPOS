using UniPos.Core;
using UniPos.Core.Entities;
using Microsoft.EntityFrameworkCore;
using UniPos.Core.Localization;

namespace UniPos.Data.Services;

public class PurchaseOrderService(IDbContextFactory<PosDbContext> factory)
{
    public async Task<List<PurchaseOrder>> GetAllAsync(PurchaseOrderStatus? status = null, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var query = db.PurchaseOrders.AsNoTracking()
            .Include(p => p.Supplier)
            .Include(p => p.Lines)
            .AsSplitQuery()
            .AsQueryable();
        if (status is not null) query = query.Where(p => p.Status == status);
        return await query.OrderByDescending(p => p.CreatedAt).ToListAsync(ct);
    }

    public async Task<PurchaseOrder?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.PurchaseOrders.AsNoTracking()
            .Include(p => p.Supplier)
            .Include(p => p.Lines).ThenInclude(l => l.Product)
            .Include(p => p.Lines).ThenInclude(l => l.Ingredient)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    /// <summary>Creates or updates a draft/ordered PO. Lines are replaced wholesale.</summary>
    public async Task<PurchaseOrder> SaveAsync(PurchaseOrder order, int userId, CancellationToken ct = default)
    {
        if (order.SupplierId == 0) throw new BusinessRuleException(Loc.T("Err.ChooseSupplier"));
        var lines = order.Lines.Where(l => l.QuantityOrdered > 0).ToList();
        if (lines.Count == 0) throw new BusinessRuleException(Loc.T("Err.OrderNeedsItem"));
        if (lines.Any(l => l.UnitCost < 0)) throw new BusinessRuleException(Loc.T("Err.UnitCostNegative"));
        if (lines.Any(l => l.ProductId is null == l.IngredientId is null)) throw new BusinessRuleException(Loc.T("Err.ItemNotFound"));
        if (lines.GroupBy(l => (l.ProductId, l.IngredientId)).Any(g => g.Count() > 1))
            throw new BusinessRuleException(Loc.T("Err.ItemOnceOnOrder"));

        await using var db = await factory.CreateDbContextAsync(ct);
        // Only counted items come into stock from a supplier.
        var ids = lines.Where(l => l.ProductId is not null).Select(l => l.ProductId!.Value).ToList();
        if (await db.Products.Where(p => ids.Contains(p.Id) && !p.TrackStock).Select(p => p.Name).FirstOrDefaultAsync(ct) is { } untracked)
            throw new BusinessRuleException(Loc.T("Err.StockNotTracked", untracked));
        var ingredientIds = lines.Where(l => l.IngredientId is not null).Select(l => l.IngredientId!.Value).ToList();
        var packs = ingredientIds.Count == 0 ? [] : await db.Ingredients.Where(i => ingredientIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.PackSize, ct);
        if (packs.Count != ingredientIds.Count) throw new BusinessRuleException(Loc.T("Err.IngredientNotFound"));

        PurchaseOrder entity;
        if (order.Id == 0)
        {
            await EnsurePurchasingOnAsync(db, ct);
            if (packs.Count > 0 && !(await FeatureService.ReadAsync(db, null, ct)).Recipes) throw new BusinessRuleException(Loc.T("Err.RecipesOff"));
            var now = DateTime.Now;
            var stem = QueryHelpers.DayStem("PO", now);
            var last = await QueryHelpers.Highest(db.PurchaseOrders.Where(p => p.OrderNumber.StartsWith(stem)).Select(p => p.OrderNumber))
                .FirstOrDefaultAsync(ct);
            entity = new PurchaseOrder
            {
                OrderNumber = QueryHelpers.NextNumber("PO", now, last),
                CreatedAt = now,
                CreatedByUserId = userId,
                Status = PurchaseOrderStatus.Draft,
            };
            db.PurchaseOrders.Add(entity);
        }
        else
        {
            entity = await db.PurchaseOrders.Include(p => p.Lines).FirstOrDefaultAsync(p => p.Id == order.Id, ct)
                     ?? throw new BusinessRuleException(Loc.T("Err.PoNotFound"));
            if (entity.Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Ordered))
                throw new BusinessRuleException(Loc.T("Err.PoNotEditable"));
            db.PurchaseOrderLines.RemoveRange(entity.Lines);
            entity.Lines.Clear();
        }

        entity.SupplierId = order.SupplierId;
        entity.ExpectedDate = order.ExpectedDate;
        entity.Notes = QueryHelpers.Clean(order.Notes);
        foreach (var l in lines)
        {
            entity.Lines.Add(new PurchaseOrderLine
            {
                ProductId = l.ProductId,
                IngredientId = l.IngredientId,
                PackSize = l.IngredientId is { } ingredientId ? packs[ingredientId] : 1,
                QuantityOrdered = l.QuantityOrdered,
                UnitCost = Money.Round(l.UnitCost),
            });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(Loc.T("Err.PoChangedMeanwhile"));
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            // Another PC created an order with the same number a moment earlier; saving again takes the next one.
            throw new BusinessRuleException(Loc.T("Err.CodeTakenMeanwhile"));
        }
        return (await GetAsync(entity.Id, ct))!;
    }

    /// <summary>
    /// New orders need purchasing switched on; orders already placed can still be received or cancelled, so switching it
    /// off never strands goods on the way.
    /// </summary>
    private static async Task EnsurePurchasingOnAsync(PosDbContext db, CancellationToken ct)
    {
        if (!(await FeatureService.ReadAsync(db, null, ct)).Purchasing) throw new BusinessRuleException(Loc.T("Err.PurchasingOff"));
    }

    public async Task MarkOrderedAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var po = await db.PurchaseOrders.FindAsync([id], ct) ?? throw new BusinessRuleException(Loc.T("Err.PoNotFound"));
        if (po.Status != PurchaseOrderStatus.Draft) throw new BusinessRuleException(Loc.T("Err.PoOnlyDraftOrdered"));
        await EnsurePurchasingOnAsync(db, ct);
        po.Status = PurchaseOrderStatus.Ordered;
        po.OrderedAt = DateTime.Now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(Loc.T("Err.PoChangedMeanwhile"));
        }
    }

    /// <summary>
    /// Books received quantities into stock. <paramref name="receivedByLineId"/> maps PO line id to items, or packs of an
    /// ingredient, received now. When <paramref name="updateCosts"/> is set, the cost of the item or the ingredient (and of
    /// what is made with it) is updated to the order's. More than still outstanding on a line is refused unless
    /// <paramref name="allowOverReceipt"/> (the supplier really sent extra): it catches typos, and a second PC receiving
    /// the same delivery from a screen opened before the first PC saved.
    /// </summary>
    public async Task<PurchaseOrder> ReceiveAsync(int id, IReadOnlyDictionary<int, int> receivedByLineId, int userId, bool updateCosts = true,
        bool allowOverReceipt = false, CancellationToken ct = default)
    {
        if (receivedByLineId.Values.Any(q => q < 0)) throw new BusinessRuleException(Loc.T("Err.ReceivedNegative"));
        if (receivedByLineId.Values.All(q => q == 0)) throw new BusinessRuleException(Loc.T("Err.EnterReceived"));

        await using var db = await factory.CreateDbContextAsync(ct);
        var po = await db.PurchaseOrders
            .Include(p => p.Lines).ThenInclude(l => l.Product)
            .Include(p => p.Lines).ThenInclude(l => l.Ingredient)
            .FirstOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new BusinessRuleException(Loc.T("Err.PoNotFound"));

        if (po.Status is PurchaseOrderStatus.Cancelled or PurchaseOrderStatus.Received)
            throw new BusinessRuleException(Loc.T("Err.PoClosed"));

        List<int> repriced = [];
        foreach (var (lineId, qty) in receivedByLineId.Where(kv => kv.Value > 0))
        {
            var line = po.Lines.FirstOrDefault(l => l.Id == lineId) ?? throw new BusinessRuleException(Loc.T("Err.PoLineNotFound"));
            if (qty > line.QuantityOutstanding && !allowOverReceipt)
                throw new BusinessRuleException(Loc.T("Err.ReceiveMoreThanOutstanding",
                    line.ItemName, line.QuantityOutstanding, qty));
            line.QuantityReceived += qty;
            if (line.Ingredient is { } ingredient)
            {
                IngredientLedger.Apply(db, ingredient, qty * line.PackSize, StockMovementType.PurchaseReceipt, userId, po.OrderNumber);
                if (!updateCosts) continue;
                // The price of a pack as it is bought now, should it have changed size since the order.
                ingredient.PackCost = Math.Round(line.UnitCost / line.PackSize * ingredient.PackSize, 4, MidpointRounding.AwayFromZero);
                repriced.Add(ingredient.Id);
                continue;
            }
            var product = line.Product!;
            StockLedger.Apply(db, product, qty, StockMovementType.PurchaseReceipt, userId, po.OrderNumber);
            if (updateCosts) product.Cost = line.UnitCost;
        }
        if (repriced.Count > 0 && (await FeatureService.ReadAsync(db, null, ct)).Recipes) await RecipeCosts.RefreshAsync(db, repriced, ct);

        po.Status = po.Lines.All(l => l.QuantityReceived >= l.QuantityOrdered)
            ? PurchaseOrderStatus.Received
            : PurchaseOrderStatus.PartiallyReceived;
        if (po.Status == PurchaseOrderStatus.Received) po.ReceivedAt = DateTime.Now;
        po.OrderedAt ??= DateTime.Now;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(Loc.T("Err.StockChangedReceiving"));
        }
        return (await GetAsync(id, ct))!;
    }

    /// <summary>Cancels an order. Partially received orders are closed (received stock stays).</summary>
    public async Task CancelAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var po = await db.PurchaseOrders.FindAsync([id], ct) ?? throw new BusinessRuleException(Loc.T("Err.PoNotFound"));
        if (po.Status is PurchaseOrderStatus.Received or PurchaseOrderStatus.Cancelled)
            throw new BusinessRuleException(Loc.T("Err.PoClosed"));
        po.Status = po.Status == PurchaseOrderStatus.PartiallyReceived ? PurchaseOrderStatus.Received : PurchaseOrderStatus.Cancelled;
        if (po.Status == PurchaseOrderStatus.Received) po.ReceivedAt = DateTime.Now;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessRuleException(Loc.T("Err.PoChangedMeanwhile"));
        }
    }

    public async Task DeleteDraftAsync(int id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var po = await db.PurchaseOrders.FindAsync([id], ct) ?? throw new BusinessRuleException(Loc.T("Err.PoNotFound"));
        if (po.Status != PurchaseOrderStatus.Draft) throw new BusinessRuleException(Loc.T("Err.PoOnlyDraftDelete"));
        db.PurchaseOrders.Remove(po);
        await db.SaveChangesAsync(ct);
    }
}
