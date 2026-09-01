using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Snapshot of a PDMS project, cached on the CRM side so the deal form can
/// show a project picker without round-tripping to PDMS on every keystroke.
/// Owned by a single <see cref="OrganizationConnection"/> — the active CRM↔PDMS
/// pairing for the org. Replaced wholesale on each inbound
/// <c>inventory.snapshot</c> push.
/// </summary>
public class InventoryProject
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Local CRM organization that owns this snapshot row.</summary>
    public int OrganizationId { get; set; }

    /// <summary>The pairing this row was synced through. Scoping inventory by
    /// connection (rather than just org) lets us drop everything for a connection
    /// in one shot when it gets revoked.</summary>
    public int OrganizationConnectionId { get; set; }
    public OrganizationConnection? Connection { get; set; }

    /// <summary>PDMS project uuid (stored as text — matches the
    /// <see cref="OrganizationConnection.RemoteOrgId"/> pattern).</summary>
    [Required]
    [MaxLength(64)]
    public string RemoteProjectId { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>"Horizontal" or "Vertical" — drives which units to show in the
    /// deal form's item dropdown.</summary>
    [Required]
    [MaxLength(20)]
    public string ProjectType { get; set; } = "Horizontal";

    public bool IsActive { get; set; } = true;

    public DateTime SyncedAtUtc { get; set; } = DateTime.UtcNow;
}
