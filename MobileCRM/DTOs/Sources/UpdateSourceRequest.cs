using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Sources;

public class UpdateSourceRequest
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;
}
