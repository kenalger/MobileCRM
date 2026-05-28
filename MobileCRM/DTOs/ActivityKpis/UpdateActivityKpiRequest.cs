using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.ActivityKpis;

public class UpdateActivityKpiRequest
{
    [Range(1, int.MaxValue)]
    public int TargetActivityCount { get; set; }

    public bool IsDisabled { get; set; }
}
