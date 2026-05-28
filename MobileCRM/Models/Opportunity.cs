using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Opportunity
{
    public Guid Id { get; set; }

    public int OrganizationId { get; set; }

    public int OwnerUserId { get; set; }

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Description { get; set; }

    [Required, MaxLength(200)]
    public string Item { get; set; } = string.Empty;

    public ICollection<OpportunityItem> OpportunityItems { get; set; } = new List<OpportunityItem>();

    public string Rating { get; set; } = "Cold";
    public decimal Amount { get; set; }

    public DateTime? ExpectedCloseDateUtc { get; set; }

    [MaxLength(10)]
    public string Status { get; set; } = "Open";

    public int? SalesStageId { get; set; }

    public Guid? PersonId { get; set; }

    [MaxLength(500)]
    public string? CloseReason { get; set; }

    /// <summary>
    /// When true, the deal has been "released" back to the organization — it is
    /// visible to every member and can be claimed by anyone (claim = reassign
    /// to self + flip this flag back to false). Used by:
    ///   • the manual Release action in the reassign flow, and
    ///   • the 30-day inactivity rule that auto-releases stale Open deals.
    /// The original OwnerUserId stays on the record for audit; the flag is the
    /// authoritative "is this up for grabs?" signal.
    /// </summary>
    public bool IsReleased { get; set; } = false;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Organization Organization { get; set; } = null!;
    public User OwnerUser { get; set; } = null!;
    public SalesStage? SalesStageNav { get; set; }
    public Person? Person { get; set; }
}
