namespace MobileCRM.DTOs.Itineraries;

public class ItineraryResponse
{
    public Guid Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedDate { get; set; }
    public int OwnerUserId { get; set; }
    public string Status { get; set; } = string.Empty;
    public Guid? OpportunityId { get; set; }
    public int OrganizationId { get; set; }
}
