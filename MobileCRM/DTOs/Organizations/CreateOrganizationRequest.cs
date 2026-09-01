using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Organizations;

public class CreateOrganizationRequest
{
    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Top-level organization classification. Required at creation time so
    /// every new org enters the system with an intentional value. Accepted:
    /// "GENERAL", "REALTY", or "MANUFACTURING" (case-insensitive on the wire,
    /// persisted upper). Drives feature modules + the per-opportunity item rule.
    /// </summary>
    [Required]
    [MaxLength(20)]
    public string OrganizationType { get; set; } = string.Empty;
}
