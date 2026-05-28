namespace MobileCRM.DTOs.Activities;

public class ActivityAttachmentResponse
{
    public int Id { get; set; }
    public int ActivityId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public string? FileType { get; set; }
    public long FileSize { get; set; }
    public DateTime UploadedAt { get; set; }
    public int UploadedBy { get; set; }
}
