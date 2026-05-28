using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Itineraries;

public class CreateItineraryRequest
{
    [Required, MaxLength(200)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    public Guid? OpportunityId { get; set; }
}
