using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Organizations;

public class UpdateMemberRoleRequest
{
    [Required]
    public int MemberId { get; set; }

    [Required]
    [RegularExpression("^(CoAdmin|Member|Supervisor)$", ErrorMessage = "Role must be 'CoAdmin', 'Member', or 'Supervisor'.")]
    public string Role { get; set; } = string.Empty;
}
