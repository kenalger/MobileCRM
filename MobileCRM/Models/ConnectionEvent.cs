using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Audit log of cross-project connection activity. One row per inbound or
/// outbound call made under an OrganizationConnection. Powers the "Activity
/// logs" panel and lets ops trace failed pairings.
/// </summary>
public class ConnectionEvent
{
    public long Id { get; set; }

    public int OrganizationConnectionId { get; set; }
    public OrganizationConnection? Connection { get; set; }

    /// <summary>"inbound" or "outbound" relative to this CRM instance.</summary>
    [Required]
    [MaxLength(10)]
    public string Direction { get; set; } = "outbound";

    /// <summary>
    /// Short event kind — e.g. "create", "accept", "confirm", "ingest",
    /// "revoke", "rotate", "auth_failed", "locked". Used to filter the UI.
    /// </summary>
    [Required]
    [MaxLength(40)]
    public string EventType { get; set; } = string.Empty;

    /// <summary>HTTP status returned to / received from the remote.</summary>
    public int? StatusCode { get; set; }

    [MaxLength(2000)]
    public string? Message { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
