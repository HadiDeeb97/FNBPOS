namespace UniPos.Core.Entities;

/// <summary>A part of the place with its own floor plan: Inside, Terrace, Upstairs.</summary>
public class DiningArea : Entity
{
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    /// <summary>Off once it was removed while old orders still point at its tables.</summary>
    public bool IsActive { get; set; } = true;

    public List<DiningTable> Tables { get; set; } = [];
}

/// <summary>A table on the floor plan. It is busy while an open order sits at it (<see cref="Order.TableId"/>).</summary>
public class DiningTable : Entity
{
    /// <summary>The floor plan's own size: positions are in these units, whatever the screen's size.</summary>
    public const int PlanWidth = 1200, PlanHeight = 700;

    public int AreaId { get; set; }
    public DiningArea? Area { get; set; }

    /// <summary>"Table 4": what the staff call it, printed on its tickets and bill. No two tables share one.</summary>
    public string Name { get; set; } = "";
    public int Seats { get; set; } = 4;
    public TableShape Shape { get; set; }

    /// <summary>Its top left corner on the plan.</summary>
    public int X { get; set; }
    public int Y { get; set; }

    /// <summary>Off once it was removed while old orders still point at it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Drawn bigger the more people it seats.</summary>
    public int Width => Seats switch { <= 2 => 100, <= 4 => 124, <= 6 => 164, _ => 210 };
    public int Height => Shape == TableShape.Round ? Width : Seats <= 2 ? 100 : 124;
}
