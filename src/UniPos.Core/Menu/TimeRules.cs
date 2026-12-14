using UniPos.Core.Entities;
using UniPos.Core.Localization;
using UniPos.Core.Text;

namespace UniPos.Core.Menu;

/// <summary>When a <see cref="TimeRule"/> runs and what it covers.</summary>
public static class TimeRules
{
    public static WeekDays Day(DateTime at) => at.DayOfWeek switch
    {
        DayOfWeek.Monday => WeekDays.Monday,
        DayOfWeek.Tuesday => WeekDays.Tuesday,
        DayOfWeek.Wednesday => WeekDays.Wednesday,
        DayOfWeek.Thursday => WeekDays.Thursday,
        DayOfWeek.Friday => WeekDays.Friday,
        DayOfWeek.Saturday => WeekDays.Saturday,
        _ => WeekDays.Sunday,
    };

    /// <summary>
    /// Whether the rule runs at <paramref name="at"/>: from its start, up to but not at its end. One that ends the next day
    /// belongs to the day it started on.
    /// </summary>
    public static bool IsRunning(TimeRule rule, DateTime at)
    {
        if (!rule.IsActive) return false;
        var minute = at.Hour * 60 + at.Minute;
        var today = rule.Days.HasFlag(Day(at));
        if (rule.StartMinute == rule.EndMinute) return today;
        if (rule.StartMinute < rule.EndMinute) return today && minute >= rule.StartMinute && minute < rule.EndMinute;
        return (today && minute >= rule.StartMinute) || (rule.Days.HasFlag(Day(at.AddDays(-1))) && minute < rule.EndMinute);
    }

    /// <summary>
    /// Whether the rule covers the item. A combo already has its own low price: a cheaper price for a category leaves it
    /// alone, and only one that names the combo itself changes it.
    /// </summary>
    public static bool Covers(TimeRule rule, Product product) => rule.Targets.Any(t =>
        t.ProductId is { } id ? id == product.Id
        : t.CategoryId == product.CategoryId && !(product.IsCombo && rule.Kind != TimeRuleKind.OnlyThen));

    /// <summary>
    /// Why the item isn't served at <paramref name="at"/> ("Breakfast: 07:00 to 11:00"), or null when it is. An item in
    /// several menus is served while any of them runs; one in none, always.
    /// </summary>
    public static string? NotServed(Product product, IEnumerable<TimeRule> rules, DateTime at)
    {
        var menus = rules.Where(r => r.IsActive && r.Kind == TimeRuleKind.OnlyThen && Covers(r, product)).ToList();
        if (menus.Count == 0 || menus.Any(r => IsRunning(r, at))) return null;
        return string.Join(", ", menus.Select(r => $"{r.Name}: {Hours(r)}"));
    }

    /// <summary>"17:00 – 19:00", or "All day".</summary>
    public static string Hours(TimeRule rule) => rule.StartMinute == rule.EndMinute
        ? Loc.T("TimeRules.AllDay")
        : $"{Clock(rule.StartMinute)} – {Clock(rule.EndMinute)}";

    public static string Clock(int minute) => DateText.Time(DateTime.Today.AddMinutes(minute % TimeRule.MinutesInDay));
}
