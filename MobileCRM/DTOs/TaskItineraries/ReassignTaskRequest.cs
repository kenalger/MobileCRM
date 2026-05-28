using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.TaskItineraries;

public class ReassignTaskRequest
{
    [Required]
    public int NewOwnerUserId { get; set; }
}
