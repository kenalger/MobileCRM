using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Append-only history of changes to an Opportunity ("Deal").
/// Surfaced in the UI as "Movement of Sales Representative".
/// Captured types: "DealCreated", "DealUpdated", "StageChanged", "ActivityAdded".
/// </summary>
public class OpportunityHistory
{
    public Guid Id { get; set; }

    public Guid OpportunityId { get; set; }
    public int OrganizationId { get; set; }

    [Required, MaxLength(40)]
    public string Type { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? OldValue { get; set; }

    [MaxLength(500)]
    public string? NewValue { get; set; }

    public int? ChangedByUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Opportunity Opportunity { get; set; } = null!;
}
