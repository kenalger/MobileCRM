namespace MobileCRM.DTOs.Notifications;

public class NotificationResponse
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public Guid? ProspectId { get; set; }
    public string? ProspectName { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
