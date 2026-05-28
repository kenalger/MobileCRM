using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Short-lived verification code issued when a disabled user asks to re-enable
/// their account. One UserId can only have one *active* (IsUsed=false,
/// non-expired) row at a time — the service marks all prior rows used before
/// inserting a fresh one. Code is stored hashed so a DB read alone cannot
/// reveal the digits.
/// </summary>
public class AccountEnableRequest
{
    public int Id { get; set; }

    public int UserId { get; set; }

    /// <summary>BCrypt hash of the 6-digit code. Plain code only lives in the email.</summary>
    [Required, MaxLength(200)]
    public string CodeHash { get; set; } = string.Empty;

    public DateTime ExpirationDate { get; set; }

    public bool IsUsed { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

    // Navigation
    public User? User { get; set; }
}
