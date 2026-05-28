namespace MobileCRM.DTOs.Dashboard;

public class ActivityItemResponse
{
    public string Id { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string ActorInitials { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
