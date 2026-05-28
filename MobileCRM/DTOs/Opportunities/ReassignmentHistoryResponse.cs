namespace MobileCRM.DTOs.Opportunities;

public class ReassignmentHistoryResponse
{
    public int Id { get; set; }
    public Guid OpportunityId { get; set; }
    public int FromUserId { get; set; }
    public string FromUserName { get; set; } = string.Empty;
    public int ToUserId { get; set; }
    public string ToUserName { get; set; } = string.Empty;
    public int ReassignedByUserId { get; set; }
    public string ReassignedByUserName { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime ReassignedAtUtc { get; set; }
}
