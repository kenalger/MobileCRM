namespace MobileCRM.DTOs.Meta;

/// <summary>Summary returned by a manual Graph conversations sync.</summary>
public class MetaSyncResultResponse
{
    public int ConversationsScanned { get; set; }
    public int MessagesIngested { get; set; }
    public DateTime SyncedAtUtc { get; set; }
}
