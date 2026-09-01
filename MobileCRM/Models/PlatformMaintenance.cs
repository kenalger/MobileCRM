using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Single-row table holding the platform maintenance state.
///
/// A table rather than config so the toggle takes effect without a redeploy —
/// the whole point is to lock the platform during a deploy.
///
/// Scope is platform-wide, not per-organization: this space is the platform
/// operator's, and a partial lockout would leave cross-org features (the
/// connections/trading integrations) in an inconsistent half-live state.
/// </summary>
public class PlatformMaintenance
{
    public int Id { get; set; }

    public bool IsEnabled { get; set; }

    /// <summary>Shown to locked-out users on the login screen.</summary>
    [MaxLength(500)]
    public string? Message { get; set; }

    public DateTime? StartedAtUtc { get; set; }

    /// <summary>
    /// Advisory only — displayed to users so they know when to come back.
    /// Nothing auto-disables at this time; a super admin must turn it off.
    /// An automatic flip-off would risk unlocking mid-deploy.
    /// </summary>
    public DateTime? ScheduledEndUtc { get; set; }

    public int? EnabledByUserId { get; set; }

    [MaxLength(256)]
    public string? EnabledByEmail { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
