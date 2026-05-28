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
    /// "Realty" → only one item per opportunity. "Trading" → multiple items allowed.
    /// Defaults to "Trading" so existing orgs keep current multi-item-friendly behavior.
    /// </summary>
    [MaxLength(20)]
    public string BusinessType { get; set; } = "Trading";

    /// <summary>
    /// Top-level organization classification used to gate feature modules.
    /// "GENERAL" → standard CRM/dispatch. "REALTY" → property/deal-focused.
    /// Nullable on purpose: existing production orgs have no value yet and
    /// the admin must intentionally pick one via the setup popup before the
    /// org can be used normally.
    /// </summary>
    [MaxLength(20)]
    public string? OrganizationType { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public ICollection<OrganizationMember> Members { get; set; } = new List<OrganizationMember>();
}
