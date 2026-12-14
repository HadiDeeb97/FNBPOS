namespace UniPos.Core.Entities;

/// <summary>
/// Something the kitchen or bar uses up ("Flour", "Milk", "Burger bun"), counted in grams, millilitres or pieces. It is
/// bought by the pack and taken out of stock by the recipes of what is sold (<see cref="RecipeLine"/>).
/// </summary>
public class Ingredient : Entity
{
    public string Name { get; set; } = "";
    public IngredientUnit Unit { get; set; }

    /// <summary>How it is bought ("Bag", "Carton"); empty when it has no name of its own.</summary>
    public string? PackName { get; set; }

    /// <summary>What one pack holds, in <see cref="Unit"/> (a 25 kg bag: 25,000 g).</summary>
    public decimal PackSize { get; set; } = 1;

    /// <summary>What one pack costs.</summary>
    public decimal PackCost { get; set; }

    /// <summary>In stock now, in <see cref="Unit"/>. May be below zero: a count that ran out never stops a sale.</summary>
    public decimal Stock { get; set; }
    public decimal ReorderLevel { get; set; }

    public int? SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Optimistic concurrency token so two tills selling at once both count.</summary>
    public int Version { get; set; }

    /// <summary>What one gram, millilitre or piece costs.</summary>
    public decimal UnitCost => PackSize > 0 ? PackCost / PackSize : 0;

    public bool IsLow => Stock <= ReorderLevel;

    /// <summary>What the stock cost; nothing when the count is below zero.</summary>
    public decimal StockValue => Money.Round(Math.Max(0, Stock) * UnitCost);
}

/// <summary>
/// How much of an ingredient one item of the menu, or one option, uses. An option may also use less of it ("No onions":
/// −20 g).
/// </summary>
public class RecipeLine : Entity
{
    /// <summary>The item it belongs to; null when it belongs to an option.</summary>
    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    public int? ModifierId { get; set; }
    public Modifier? Modifier { get; set; }

    public int IngredientId { get; set; }
    public Ingredient? Ingredient { get; set; }

    /// <summary>In the ingredient's own unit.</summary>
    public decimal Quantity { get; set; }
}

/// <summary>A change of an ingredient's stock. Never edited: a mistake is put right by another one.</summary>
public class IngredientMovement : Entity
{
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public int IngredientId { get; set; }
    public Ingredient? Ingredient { get; set; }

    public int? UserId { get; set; }
    public User? User { get; set; }

    public StockMovementType Type { get; set; }
    public decimal QuantityChange { get; set; }
    public decimal QuantityAfter { get; set; }

    /// <summary>What one gram, millilitre or piece cost then, so the food cost of a past month doesn't change with the prices.</summary>
    public decimal UnitCost { get; set; }

    /// <summary>Receipt, purchase order or waste number the movement relates to.</summary>
    public string? Reference { get; set; }
    public string? Notes { get; set; }
}

/// <summary>An ingredient or an item that was thrown away, with the reason and what it had cost.</summary>
public class WasteEntry : Entity
{
    /// <summary>"W20261214-0001": the stock movements it made carry the same number.</summary>
    public string Number { get; set; } = "";
    public DateTime At { get; set; } = DateTime.Now;

    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>What was wasted: an ingredient, or an item of the menu.</summary>
    public int? IngredientId { get; set; }
    public Ingredient? Ingredient { get; set; }
    public int? ProductId { get; set; }
    public Product? Product { get; set; }

    /// <summary>Its name, unit and cost then, so the log stays right after they change.</summary>
    public string Name { get; set; } = "";

    /// <summary>Null for an item of the menu.</summary>
    public IngredientUnit? Unit { get; set; }
    public decimal Quantity { get; set; }
    public decimal Cost { get; set; }

    public WasteReason Reason { get; set; }
    public string? Notes { get; set; }

    /// <summary>When it was taken back as a mistake, and by whom: its stock was put back and it no longer counts.</summary>
    public DateTime? UndoneAt { get; set; }
    public int? UndoneByUserId { get; set; }
}
