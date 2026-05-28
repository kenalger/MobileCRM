using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class OpportunityItem
{
    public Guid Id { get; set; }

    public Guid OpportunityId { get; set; }

    [Required, MaxLength(200)]
    public string ItemName { get; set; } = string.Empty;

    public decimal Quantity { get; set; }

    public decimal Price { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Opportunity Opportunity { get; set; } = null!;
}
