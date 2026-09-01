namespace MobileCRM.DTOs.Meta;

public class MetaMessageResponse
{
    public Guid Id { get; set; }
    public string Direction { get; set; } = "inbound";
    public string? Text { get; set; }
    public string? AttachmentsJson { get; set; }
    public DateTime SentAtUtc { get; set; }
}
