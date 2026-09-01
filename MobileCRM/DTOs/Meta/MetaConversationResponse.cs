namespace MobileCRM.DTOs.Meta;

public class MetaConversationResponse
{
    public Guid Id { get; set; }
    public string SenderPsid { get; set; } = string.Empty;
    public string? SenderName { get; set; }
    public Guid? PersonId { get; set; }
    public string? PersonName { get; set; }
    public Guid? OpportunityId { get; set; }
    public string? LastMessagePreview { get; set; }
    public DateTime LastMessageAtUtc { get; set; }
    public int UnreadCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
