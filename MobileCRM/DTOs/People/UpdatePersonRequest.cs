using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.People;

public class UpdatePersonRequest
{
    [MaxLength(20)]
    public string? Status { get; set; }

    [Required, MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string LastName { get; set; } = string.Empty;

    [MaxLength(256)]
    public string? Email { get; set; }

    [MaxLength(30)]
    public string? Phone { get; set; }

    [MaxLength(200)]
    public string? CompanyName { get; set; }

    public int? SourceId { get; set; }

    [MaxLength(4000)]
    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;
}
