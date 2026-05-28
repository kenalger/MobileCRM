using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class ActivityType
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    /// <summary>
    /// Stable identity slug for seeded/system defaults (e.g. "message", "call",
    /// "meeting"). Used by SeedDefaultsAsync to upsert by slug so renaming the
    /// display Name never re-creates a duplicate default. Optional for
    /// user-created rows; required and unique within an organization when set.
    /// </summary>
    [MaxLength(50)]
    public string? Code { get; set; }

    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? Category { get; set; }

    [MaxLength(200)]
    public string? Description { get; set; }

    public int SequenceNo { get; set; }

    public bool IsSystemDefault { get; set; } = false;

    public bool IsActive { get; set; } = true;

    public int CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

    public int? UpdatedBy { get; set; }
    public DateTime? UpdatedDate { get; set; }

    // Navigation
    public Organization Organization { get; set; } = null!;
}
