using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Records one user's acceptance of a specific Terms &amp; Conditions version.
/// A new row is inserted every time the user accepts a new version — the
/// service treats the most recent row per user as authoritative.
/// </summary>
public class UserTermsAcceptance
{
    public int Id { get; set; }

    public int UserId { get; set; }

    [Required, MaxLength(20)]
    public string AcceptedVersion { get; set; } = string.Empty;

    public DateTime AcceptedDate { get; set; } = DateTime.UtcNow;

    // Navigation
    public User? User { get; set; }
}
