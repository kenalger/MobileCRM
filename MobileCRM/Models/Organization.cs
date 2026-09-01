using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Organization
{
    public int Id { get; set; }

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [MaxLength(8)]
    public string InviteCode { get; set; } = string.Empty;

    /// <summary>
    /// The single organization classification axis (the former
    /// <c>BusinessType</c> was folded into this on 2026-06-17). Values:
    /// "GENERAL" → standard CRM, multi-item opportunities;
    /// "REALTY" → property-focused, single-item opportunities, unlocks PDMS modules;
    /// "MANUFACTURING" → multi-item opportunities, unlocks Convert-to-Dispatch to Movere.
    /// Nullable on purpose: existing production orgs have no value yet and the
    /// admin must intentionally pick one via the setup popup before the org can
    /// be used normally. Validate/normalise via <c>DTOs.Organizations.OrganizationTypes</c>.
    /// </summary>
    [MaxLength(20)]
    public string? OrganizationType { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public ICollection<OrganizationMember> Members { get; set; } = new List<OrganizationMember>();
}
