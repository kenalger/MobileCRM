using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.TaskItineraries;

public class UpdateTaskItineraryRequest
{
    [Required, MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    public Guid? OpportunityId { get; set; }

    [MaxLength(20)]
    public string Status { get; set; } = "Pending";

    [Required, MaxLength(20)]
    public string Priority { get; set; } = "Medium";

    public DateTime CompleteAt { get; set; }
}
