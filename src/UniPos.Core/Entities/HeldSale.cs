namespace UniPos.Core.Entities;

/// <summary>A parked cart that can be resumed later (the customer went back for something, the next one is served meanwhile).</summary>
public class HeldSale : Entity
{
    public string Label { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public int UserId { get; set; }
    public int? CustomerId { get; set; }

    /// <summary>JSON serialized cart contents.</summary>
    public string Payload { get; set; } = "";
}
