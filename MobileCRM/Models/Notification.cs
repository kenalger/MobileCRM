using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Notification
{
    public int Id { get; set; }

    public int UserId { get; set; }

    public int OrganizationId { get; set; }

    public Guid? ProspectId { get; set; }

    [Required, MaxLength(30)]
    public string Type { get; set; } = string.Empty; // NoActivity, PendingProspect

    [Required, MaxLength(500)]
    public string Message { get; set; } = string.Empty;

    public bool IsRead { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Date the notification condition was evaluated for.
    /// Used to prevent duplicate notifications on the same day.
    /// </summary>
    public DateTime NotificationDateUtc { get; set; }

    // Navigation
    public User User { get; set; } = null!;
    public Organization Organization { get; set; } = null!;
    public Opportunity? Prospect { get; set; }
}
