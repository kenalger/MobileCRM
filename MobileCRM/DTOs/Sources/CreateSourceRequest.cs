using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Sources;

public class CreateSourceRequest
{
    [Required, MaxLength(100)]
    public string Name { get; set; } = string.Empty;
}
