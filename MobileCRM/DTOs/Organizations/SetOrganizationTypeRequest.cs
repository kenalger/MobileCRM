using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Organizations;

public class SetOrganizationTypeRequest
{
    /// <summary>"GENERAL" or "REALTY". Required.</summary>
    [Required]
    [MaxLength(20)]
    public string OrganizationType { get; set; } = string.Empty;
}
