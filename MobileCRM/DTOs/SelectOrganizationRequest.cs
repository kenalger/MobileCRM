using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs;

public class SelectOrganizationRequest
{
    [Required]
    public int OrganizationId { get; set; }
}
