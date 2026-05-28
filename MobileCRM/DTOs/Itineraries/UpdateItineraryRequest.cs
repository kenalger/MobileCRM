using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Itineraries;

public class UpdateItineraryRequest
{
    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Status { get; set; } = "Planned";

    public Guid? OpportunityId { get; set; }
}
