using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>
/// The floor plan: areas and their tables. Who sits where is on the open orders (<see cref="OrderService"/>). A table that
/// was used is switched off rather than deleted, so old orders keep theirs.
/// </summary>
public class FloorPlanService(IDbContextFactory<PosDbContext> factory)
{
    public const int MaxNameLength = 40;

    public async Task<List<DiningArea>> GetAreasAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.DiningAreas.AsNoTracking()
            .Where(a => a.IsActive)
            .Include(a => a.Tables.Where(t => t.IsActive).OrderBy(t => t.Id))
            .OrderBy(a => a.SortOrder).ThenBy(a => a.Id)
            .ToListAsync(ct);
    }

    /// <summary>Saves the whole plan as the manager left it: areas and tables not in <paramref name="plan"/> any more are removed.</summary>
    public async Task SaveAsync(IReadOnlyList<DiningArea> plan, int userId, CancellationToken ct = default)
    {
        foreach (var area in plan)
        {
            area.Name = area.Name.Trim();
            if (area.Name.Length is 0 or > 60) throw new BusinessRuleException(Loc.T("Err.AreaName"));
            foreach (var table in area.Tables)
            {
                table.Name = table.Name.Trim();
                if (table.Name.Length is 0 or > MaxNameLength) throw new BusinessRuleException(Loc.T("Err.TableName", MaxNameLength));
                if (table.Seats is < 1 or > 100) throw new BusinessRuleException(Loc.T("Err.TableSeats", table.Name));
            }
        }
        // One name, one table, in every area: "Table 4" on a ticket must say where to go.
        if (plan.SelectMany(a => a.Tables).GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new BusinessRuleException(Loc.T("Err.TableNameTwice", twice.Key));

        await using var db = await factory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null || !Permissions.Has(user.Role, Permission.ManageTables)) throw new BusinessRuleException(Loc.T("Err.TablesNotAllowed"));

        var areas = await db.DiningAreas.Include(a => a.Tables).Where(a => a.IsActive).ToListAsync(ct);
        var tables = areas.SelectMany(a => a.Tables).Where(t => t.IsActive).ToDictionary(t => t.Id);
        var kept = plan.SelectMany(a => a.Tables).Select(t => t.Id).ToHashSet();

        var gone = tables.Values.Where(t => !kept.Contains(t.Id)).ToList();
        var goneIds = gone.Select(t => t.Id).ToList();
        var used = await db.Orders.Where(o => o.TableId != null && goneIds.Contains(o.TableId.Value))
            .Select(o => new { TableId = o.TableId!.Value, o.Status }).Distinct().ToListAsync(ct);
        foreach (var table in gone)
        {
            if (used.Any(u => u.TableId == table.Id && u.Status == OrderStatus.Open)) throw new BusinessRuleException(Loc.T("Err.TableHasOrder", table.Name));
            if (used.Any(u => u.TableId == table.Id)) table.IsActive = false;
            else db.DiningTables.Remove(table);
        }
        // Names are unique: removed ones are free again, and changed ones out of the way (two tables may swap theirs), before
        // the new ones are given.
        foreach (var t in plan.SelectMany(a => a.Tables))
            if (tables.TryGetValue(t.Id, out var existing) && existing.Name != t.Name) existing.Name = $"~{existing.Id}";
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);

        for (var i = 0; i < plan.Count; i++)
        {
            var area = plan[i].Id == 0 ? null : areas.FirstOrDefault(a => a.Id == plan[i].Id);
            if (area is null) db.DiningAreas.Add(area = new DiningArea());
            area.Name = plan[i].Name;
            area.SortOrder = i;
            foreach (var t in plan[i].Tables)
            {
                if (t.Id == 0 || !tables.TryGetValue(t.Id, out var table)) db.DiningTables.Add(table = new DiningTable());
                table.Area = area;
                table.Name = t.Name;
                table.Seats = t.Seats;
                table.Shape = t.Shape;
                table.X = Math.Clamp(t.X, 0, DiningTable.PlanWidth - table.Width);
                table.Y = Math.Clamp(t.Y, 0, DiningTable.PlanHeight - table.Height);
            }
        }
        var keptAreas = plan.Select(a => a.Id).ToHashSet();
        foreach (var area in areas.Where(a => !keptAreas.Contains(a.Id)))
        {
            if (await db.DiningTables.AnyAsync(t => t.AreaId == area.Id, ct)) area.IsActive = false; // tables old orders sat at
            else db.DiningAreas.Remove(area);
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (QueryHelpers.IsUniqueViolation(ex))
        {
            throw new BusinessRuleException(Loc.T("Err.TableNameTaken")); // added at another till meanwhile
        }
        await transaction.CommitAsync(ct);
    }
}
