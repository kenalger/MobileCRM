using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.ActivityTypes;

public class DisableActivityTypeRequest
{
    [Required]
    public int Id { get; set; }
}
