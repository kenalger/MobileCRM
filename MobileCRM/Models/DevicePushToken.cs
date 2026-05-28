using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class DevicePushToken
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public int OrganizationId { get; set; }

    /// <summary>
    /// Expo push token, e.g. "ExponentPushToken[xxxxxx]"
    /// </summary>
    [Required, MaxLength(200)]
    public string Token { get; set; } = string.Empty;

    [MaxLength(20)]
    public string Platform { get; set; } = string.Empty; // android, ios

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public User User { get; set; } = null!;
    public Organization Organization { get; set; } = null!;
}
