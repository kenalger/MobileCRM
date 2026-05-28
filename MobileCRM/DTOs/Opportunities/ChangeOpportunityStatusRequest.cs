namespace MobileCRM.DTOs.Opportunities;

public class ChangeOpportunityStatusRequest
{
    public string Status { get; set; } = string.Empty;
    public string? CloseReason { get; set; }
}
