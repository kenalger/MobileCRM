using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Opportunities;

public class UpdateOpportunityRequest
{
    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Description { get; set; }

    /// <summary>
    /// Legacy single-item field. Kept for backward compatibility.
    /// New clients should send <see cref="Items"/> instead. When both are sent, Items wins.
    /// </summary>
    [MaxLength(200)]
    public string? Item { get; set; }

    /// <summary>
    /// Multiple line items. Trading orgs may send any number; Realty orgs are limited to 1.
    /// </summary>
    public List<OpportunityItemDTO>? Items { get; set; }

    public decimal Amount { get; set; }

    public DateTime? ExpectedCloseDateUtc { get; set; }

    [MaxLength(10)]
    public string Status { get; set; } = "Open";

    public int? SalesStageId { get; set; }

    [MaxLength(500)]
    public string? CloseReason { get; set; }

    public Guid? PersonId { get; set; }
}
