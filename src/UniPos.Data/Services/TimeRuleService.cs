using UniPos.Core;
using UniPos.Core.Entities;
using UniPos.Core.Localization;
using Microsoft.EntityFrameworkCore;

namespace UniPos.Data.Services;

/// <summary>Happy hours and time menus: what is cheaper, or only served, at certain hours.</summary>
public class TimeRuleService(IDbContextFactory<PosDbContext> factory)
{
    public const int MaxNameLength = 60;

    /// <summary>Every rule with what it covers, by name.</summary>
    public async Task<List<TimeRule>> GetAllAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.TimeRules.AsNoTracking()
            .Include(r => r.Targets).ThenInclude(t => t.Category)
            .Include(r => r.Targets).ThenInclude(t => t.Product)
            .OrderBy(r => r.Name).ThenBy(r => r.Id)
            .AsSplitQuery()
            .ToListAsync(ct);
    }

    /// <summary>The rules switched on, for pricing (what they cover by id only).</summary>
    public async Task<List<TimeRule>> GetActiveAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        return await ReadActiveAsync(db, ct);
    }

    internal static Task<List<TimeRule>> ReadActiveAsync(PosDbContext db, CancellationToken ct) =>
        db.TimeRules.AsNoTracking().Include(r => r.Targets).Where(r => r.IsActive).OrderBy(r => r.Id).ToListAsync(ct);

    /// <summary>Creates or updates a rule with what it covers (replaced as given).</summary>
    public async Task<TimeRule> SaveAsync(TimeRule rule, CancellationToken ct = default)
    {
        var name = rule.Name.Trim();
        if (name.Length == 0) throw new BusinessRuleException(Loc.T("Err.RuleNameRequired"));
        if (name.Length > MaxNameLength) throw new BusinessRuleException(Loc.T("Err.RuleNameLength", MaxNameLength));
        if ((rule.Days & WeekDays.All) == WeekDays.None) throw new BusinessRuleException(Loc.T("Err.RuleNeedsDay"));
        if (rule.StartMinute is < 0 or >= TimeRule.MinutesInDay || rule.EndMinute is < 0 or >= TimeRule.MinutesInDay)
            throw new BusinessRuleException(Loc.T("Err.RuleTimes"));
        if (rule.Kind == TimeRuleKind.PercentOff && rule.Value is <= 0 or > 100) throw new BusinessRuleException(Loc.T("Err.RulePercent"));
        if (rule.Kind == TimeRuleKind.FixedPrice && rule.Value < 0) throw new BusinessRuleException(Loc.T("Err.PriceCostNegative"));

        var categories = rule.Targets.Select(t => t.CategoryId).OfType<int>().Distinct().ToList();
        var products = rule.Targets.Where(t => t.CategoryId is null).Select(t => t.ProductId).OfType<int>().Distinct().ToList();
        if (categories.Count + products.Count == 0) throw new BusinessRuleException(Loc.T("Err.RuleNeedsTarget"));

        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Categories.CountAsync(c => categories.Contains(c.Id), ct) != categories.Count) throw new BusinessRuleException(Loc.T("Err.CategoryNotFound"));
        if (await db.Products.CountAsync(p => products.Contains(p.Id), ct) != products.Count) throw new BusinessRuleException(Loc.T("Err.ProductNotFound"));

        TimeRule entity;
        if (rule.Id == 0)
        {
            entity = new TimeRule();
            db.TimeRules.Add(entity);
        }
        else
        {
            entity = await db.TimeRules.Include(r => r.Targets).FirstOrDefaultAsync(r => r.Id == rule.Id, ct)
                     ?? throw new BusinessRuleException(Loc.T("Err.RuleNotFound"));
        }
        entity.Name = name;
        entity.Kind = rule.Kind;
        entity.Value = rule.Kind switch
        {
            TimeRuleKind.OnlyThen => 0,
            TimeRuleKind.FixedPrice => (await SettingsService.ReadPriceUnitAsync(db, ct)).Round(rule.Value),
            _ => Money.Round(rule.Value),
        };
        entity.Days = rule.Days & WeekDays.All;
        entity.StartMinute = rule.StartMinute;
        entity.EndMinute = rule.EndMinute;
        entity.IsActive = rule.IsActive;
        entity.Targets.Clear();
        entity.Targets.AddRange(categories.Select(id => new TimeRuleTarget { CategoryId = id }));
        entity.Targets.AddRange(products.Select(id => new TimeRuleTarget { ProductId = id }));
        await db.SaveChangesAsync(ct);
        return (await GetAllAsync(ct)).First(r => r.Id == entity.Id);
    }

    /// <summary>Deletes a rule; what was sold with it keeps its name and the saving.</summary>
    public async Task DeleteAsync(int ruleId, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.TimeRules.Where(r => r.Id == ruleId).ExecuteDeleteAsync(ct);
    }
}
