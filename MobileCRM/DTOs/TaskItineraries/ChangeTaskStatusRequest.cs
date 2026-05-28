using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.TaskItineraries;

public class ChangeTaskStatusRequest
{
    [Required, MaxLength(20)]
    public string Status { get; set; } = string.Empty;
}
