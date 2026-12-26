namespace UniPos.Core.Entities;

public class Category : Entity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The course its items are usually served in.</summary>
    public Course Course { get; set; }

    /// <summary>Everything in it asks the customer's age (beer, spirits).</summary>
    public bool AgeRestricted { get; set; }

    /// <summary>Its colour on the touch register ("#0F766E"); null for one picked automatically (<see cref="Menu.CategoryColors"/>).</summary>
    public string? Color { get; set; }

    public List<Product> Products { get; set; } = [];

    public override string ToString() => Name;
}
