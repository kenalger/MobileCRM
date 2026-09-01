using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// One row per background worker, upserted on every run.
///
/// Exists because the five IHostedService workers currently fail silently —
/// if one throws on startup or stops firing, nothing surfaces it until a user
/// asks where their report went.
/// </summary>
public class BackgroundJobHeartbeat
{
    public int Id { get; set; }

    /// <summary>Stable identifier, e.g. "WeeklyReport". Unique.</summary>
    [Required]
    [MaxLength(64)]
    public string JobName { get; set; } = string.Empty;

    public DateTime? LastStartedAtUtc { get; set; }
    public DateTime? LastCompletedAtUtc { get; set; }
    public int? LastDurationMs { get; set; }

    /// <summary>"Running", "Success", or "Failed".</summary>
    [MaxLength(20)]
    public string? LastStatus { get; set; }

    /// <summary>Truncated exception text from the most recent failure.</summary>
    [MaxLength(2000)]
    public string? LastError { get; set; }

    /// <summary>
    /// Resets to 0 on success. A climbing value is the signal worth alerting
    /// on — a single transient failure usually isn't.
    /// </summary>
    public int ConsecutiveFailures { get; set; }

    public int RunCount { get; set; }

    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}
