namespace UniPos.Core.Entities;

public class Category : Entity
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The course its items are usually served in.</summary>
    public Course Course { get; set; }

    public List<Product> Products { get; set; } = [];

    public override string ToString() => Name;
}
