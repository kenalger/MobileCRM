using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Account;

public class VerifyEnableAccountRequest
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    [RegularExpression("^\\d{6}$", ErrorMessage = "Code must be 6 digits.")]
    public string Code { get; set; } = string.Empty;
}
