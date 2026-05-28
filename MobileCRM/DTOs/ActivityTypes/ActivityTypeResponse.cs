namespace MobileCRM.DTOs.ActivityTypes;

public class ActivityTypeResponse
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }
    public string? Code { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Category { get; set; }
    public string? Description { get; set; }
    public int SequenceNo { get; set; }
    public bool IsSystemDefault { get; set; }
    public bool IsActive { get; set; }
    public int CreatedBy { get; set; }
    public DateTime CreatedDate { get; set; }
    public int? UpdatedBy { get; set; }
    public DateTime? UpdatedDate { get; set; }
}
