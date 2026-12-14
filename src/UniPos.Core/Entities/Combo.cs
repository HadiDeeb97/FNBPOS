namespace UniPos.Core.Entities;

/// <summary>
/// One thing to choose in a combo ("Burger", "Side", "Drink"): exactly one of its <see cref="Choices"/> is picked. A combo
/// is an item on the menu with its own price (<see cref="Product.IsCombo"/>).
/// </summary>
public class ComboPart : Entity
{
    /// <summary>The combo.</summary>
    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    public List<ComboChoice> Choices { get; set; } = [];
}

/// <summary>An item that can be picked for a part of a combo.</summary>
public class ComboChoice : Entity
{
    public int ComboPartId { get; set; }
    public ComboPart? ComboPart { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>Added to the combo's price when it is picked (0 for most).</summary>
    public decimal ExtraPrice { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>What was picked for one part of a combo, copied so it stays right after the menu changes.</summary>
public abstract class LinePart : Entity
{
    /// <summary>Its place in the combo, from 0; the options picked for it carry the same number.</summary>
    public int Number { get; set; }

    /// <summary>The part it was picked for ("Drink").</summary>
    public string PartName { get; set; } = "";

    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public string ProductName { get; set; } = "";

    /// <summary>Its own options ("No onions"), as printed on its ticket.</summary>
    public string Options { get; set; } = "";

    /// <summary>What this choice added to the combo's price, without its options.</summary>
    public decimal ExtraPrice { get; set; }

    /// <summary>The cost of one, options included.</summary>
    public decimal UnitCost { get; set; }
}

/// <summary>A part of a combo on an open order.</summary>
public class OrderLinePart : LinePart
{
    public int OrderLineId { get; set; }
    public OrderLine? OrderLine { get; set; }
}

/// <summary>A part of a combo that was sold.</summary>
public class SaleLinePart : LinePart
{
    public int SaleLineId { get; set; }
    public SaleLine? SaleLine { get; set; }
}
