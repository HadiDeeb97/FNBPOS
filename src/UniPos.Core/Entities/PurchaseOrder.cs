namespace UniPos.Core.Entities;

public class PurchaseOrder : Entity
{
    public string OrderNumber { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? ExpectedDate { get; set; }
    public DateTime? OrderedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;

    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public int CreatedByUserId { get; set; }
    public string? Notes { get; set; }

    public List<PurchaseOrderLine> Lines { get; set; } = [];

    public decimal Total => Lines.Sum(l => l.LineTotal);
    public int TotalUnits => Lines.Sum(l => l.QuantityOrdered);
}

public class PurchaseOrderLine : Entity
{
    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }

    /// <summary>What is ordered: a counted item, or packs of an ingredient.</summary>
    public int? ProductId { get; set; }
    public Product? Product { get; set; }
    public int? IngredientId { get; set; }
    public Ingredient? Ingredient { get; set; }

    /// <summary>What one pack of the ingredient held when it was ordered, in its own unit; 1 for an item.</summary>
    public decimal PackSize { get; set; } = 1;

    /// <summary>Items, or packs of an ingredient.</summary>
    public int QuantityOrdered { get; set; }
    public int QuantityReceived { get; set; }
    public decimal UnitCost { get; set; }

    public string ItemName => Ingredient?.Name ?? Product?.Name ?? "";

    /// <summary>The item's code, or what a pack of the ingredient holds ("Bag, 25 kg").</summary>
    public string ItemDetail => Ingredient is { } i ? Text.PackText.Describe(i.PackName, PackSize, i.Unit) : Product?.Sku ?? "";

    public decimal LineTotal => QuantityOrdered * UnitCost;
    public int QuantityOutstanding => Math.Max(0, QuantityOrdered - QuantityReceived);
}
