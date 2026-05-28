using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Organizations;

public class CreateOrganizationRequest
{
    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>"Realty" (single item per opportunity) or "Trading" (multiple items).</summary>
    [MaxLength(20)]
    public string BusinessType { get; set; } = "Trading";

    /// <summary>
    /// Top-level organization classification. Required at creation time so
    /// every new org enters the system with an intentional value. Accepted:
    /// "GENERAL" or "REALTY" (case-insensitive on the wire, persisted upper).
    /// </summary>
    [Required]
    [MaxLength(20)]
    public string OrganizationType { get; set; } = string.Empty;
}
