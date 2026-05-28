using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Opportunities;

public class ReassignOpportunityRequest
{
    [Required]
    public int NewOwnerUserId { get; set; }

    [MaxLength(500)]
    public string? Reason { get; set; }
}
