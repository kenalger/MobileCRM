using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Organizations;

public class JoinOrganizationRequest
{
    [Required]
    [MaxLength(20)]
    public string InviteCode { get; set; } = string.Empty;
}
