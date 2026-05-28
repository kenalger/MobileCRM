namespace MobileCRM.DTOs.Activities;

public class ActivityResponse
{
    public int Id { get; set; }
    public int SalesPersonId { get; set; }
    public string Type { get; set; } = string.Empty;
    public int? ActivityTypeId { get; set; }
    public string? ActivityTypeName { get; set; }
    public string? ActivityTypeCategory { get; set; }
    public string? Subject { get; set; }
    public DateTime Timestamp { get; set; }
    public Guid OpportunityId { get; set; }
    public string? Location { get; set; }
    public List<ActivityAttachmentResponse> Attachments { get; set; } = new();
}
