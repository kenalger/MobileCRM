using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.TaskItineraries;

public class AdminCreateTaskRequest
{
    [Required]
    public int AssignToUserId { get; set; }

    [Required, MaxLength(500)]
    public string Description { get; set; } = string.Empty;

    public Guid? OpportunityId { get; set; }

    [Required, MaxLength(20)]
    public string Priority { get; set; } = "Medium";

    public DateTime CompleteAt { get; set; }
}
