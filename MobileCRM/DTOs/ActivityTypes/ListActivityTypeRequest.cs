namespace MobileCRM.DTOs.ActivityTypes;

public class ListActivityTypeRequest
{
    public string? Search { get; set; }
    public string? Category { get; set; }
    public bool? IsActive { get; set; }
}
