using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.People;

public class ChangeStatusRequest
{
    [Required, MaxLength(20)]
    public string Status { get; set; } = string.Empty;
}
