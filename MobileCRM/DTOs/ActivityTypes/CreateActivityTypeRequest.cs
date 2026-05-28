using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.ActivityTypes;

public class CreateActivityTypeRequest
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(100)]
    public string? Category { get; set; }

    [MaxLength(200)]
    public string? Description { get; set; }

    public int SequenceNo { get; set; }
}
