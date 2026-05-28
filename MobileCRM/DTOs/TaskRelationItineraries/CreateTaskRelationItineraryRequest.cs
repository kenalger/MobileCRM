using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.TaskRelationItineraries;

public class CreateTaskRelationItineraryRequest
{
    [Required]
    public Guid ItineraryId { get; set; }

    [Required]
    public int TaskId { get; set; }
}
