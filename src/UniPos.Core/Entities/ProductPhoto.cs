namespace UniPos.Core.Entities;

/// <summary>
/// An item's photo, shown on its card on the touch register. Kept out of <see cref="Product"/> so searching the menu and
/// taking payment never load pictures.
/// </summary>
public class ProductPhoto
{
    /// <summary>The item; one photo each.</summary>
    public int ProductId { get; set; }

    /// <summary>JPEG, already cropped and resized by the app.</summary>
    public byte[] Image { get; set; } = [];

    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
