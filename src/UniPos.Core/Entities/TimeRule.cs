namespace UniPos.Core.Entities;

/// <summary>
/// Something that goes by the clock: cheaper drinks from 5 to 7 (happy hour), or a breakfast menu that is only served
/// until 11. It covers whole categories, single items, or both.
/// </summary>
public class TimeRule : Entity
{
    public const int MinutesInDay = 24 * 60;

    /// <summary>"Happy hour": printed on the receipt next to the saving.</summary>
    public string Name { get; set; } = "";
    public TimeRuleKind Kind { get; set; }

    /// <summary>The percentage off, or the fixed price; not used for <see cref="TimeRuleKind.OnlyThen"/>.</summary>
    public decimal Value { get; set; }

    /// <summary>The days it starts on: Friday 22:00 to 02:00 runs into Saturday morning, and is ticked for Friday only.</summary>
    public WeekDays Days { get; set; } = WeekDays.All;

    /// <summary>Minutes after midnight. An end before the start is the next day; the same time is the whole day.</summary>
    public int StartMinute { get; set; }
    public int EndMinute { get; set; }

    public bool IsActive { get; set; } = true;

    public List<TimeRuleTarget> Targets { get; set; } = [];
}

/// <summary>A category or an item a <see cref="TimeRule"/> covers: exactly one of the two is set.</summary>
public class TimeRuleTarget : Entity
{
    public int TimeRuleId { get; set; }
    public TimeRule? TimeRule { get; set; }

    public int? CategoryId { get; set; }
    public Category? Category { get; set; }

    public int? ProductId { get; set; }
    public Product? Product { get; set; }
}
