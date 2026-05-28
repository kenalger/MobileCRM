namespace MobileCRM.DTOs.Opportunities;

public class OpportunityResponse
{
    public Guid Id { get; set; }
    public int OrganizationId { get; set; }
    public int OwnerUserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>
    /// Legacy single-item field. Kept for backward compatibility — clients that have not
    /// migrated to <see cref="Items"/> can keep reading this.
    /// </summary>
    public string Item { get; set; } = string.Empty;

    /// <summary>
    /// Multiple line items. If the opportunity was created before the migration and only
    /// has a value in the legacy Item column, this list contains a single synthesized entry.
    /// </summary>
    public List<OpportunityItemDTO> Items { get; set; } = new();

    public decimal Amount { get; set; }
    public DateTime? ExpectedCloseDateUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Rating { get; set; } = string.Empty;
    public int? SalesStageId { get; set; }
    public string? SalesStageName { get; set; }
    public string? CloseReason { get; set; }
    public Guid? PersonId { get; set; }
    public string? PersonName { get; set; }
    public string? PersonCompanyName { get; set; }
    /// <summary>
    /// True when the deal has been released back to the org and is claimable
    /// by any member (drives the "Released" tab on the deals page and the
    /// Claim action on the row).
    /// </summary>
    public bool IsReleased { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
