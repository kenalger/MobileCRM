using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Notifications;

public class RegisterPushTokenRequest
{
    [Required, MaxLength(200)]
    public string Token { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Platform { get; set; } = string.Empty;
}
