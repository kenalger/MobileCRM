using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.ActivityKpis;

public class CreateActivityKpiRequest
{
    [Required]
    public string ActivityType { get; set; } = string.Empty; // Call | Message | Meeting

    [Range(1, int.MaxValue)]
    public int TargetActivityCount { get; set; }

    [Required]
    public int SalesUserId { get; set; }
}
