using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Account;

public class RequestEnableAccountRequest
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;
}
