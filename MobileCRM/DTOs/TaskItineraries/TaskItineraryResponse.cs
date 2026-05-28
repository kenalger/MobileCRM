namespace MobileCRM.DTOs.TaskItineraries;

public class TaskItineraryResponse
{
    public int Id { get; set; }
    public string Description { get; set; } = string.Empty;
    public Guid? OpportunityId { get; set; }
    public DateTime Timestamp { get; set; }
    public int OrganizationId { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Priority { get; set; } = string.Empty;
    public DateTime CompleteAt { get; set; }
    public int OwnerUserId { get; set; }
    public string OwnerUserName { get; set; } = string.Empty;
    public int CreatedByUserId { get; set; }
}
