using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class ProspectReassignmentHistory
{
    public int Id { get; set; }

    public Guid OpportunityId { get; set; }

    public int OrganizationId { get; set; }

    public int FromUserId { get; set; }

    public int ToUserId { get; set; }

    public int ReassignedByUserId { get; set; }

    [MaxLength(500)]
    public string? Reason { get; set; }

    public DateTime ReassignedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Opportunity Opportunity { get; set; } = null!;
    public User FromUser { get; set; } = null!;
    public User ToUser { get; set; } = null!;
    public User ReassignedByUser { get; set; } = null!;
}
