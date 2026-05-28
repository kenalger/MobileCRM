using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs;

public class ForgotPasswordRequest
{
    [Required]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;
}
