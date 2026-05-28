namespace MobileCRM.DTOs.ActivityKpis;

public class ActivityKpiResponse
{
    public int Id { get; set; }
    public string ActivityType { get; set; } = string.Empty;
    public int? ActivityTypeId { get; set; }
    public int TargetActivityCount { get; set; }
    public int SalesUserId { get; set; }
    public string? SalesUserName { get; set; }
    public int OrganizationId { get; set; }
    public int AssignedByUserId { get; set; }
    public string? AssignedByUserName { get; set; }
    public bool IsDisabled { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
