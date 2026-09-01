using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Inventory;

// ──────────── read shapes (CRM → frontend) ────────────

public class InventoryStatusResponse
{
    /// <summary>True only when org type = REALTY AND an active PDMS connection exists.</summary>
    public bool IsEnabled { get; set; }

    /// <summary>True once at least one snapshot has been received. The UI can
    /// fall back to free-text inputs until this is true.</summary>
    public bool HasSnapshot { get; set; }

    /// <summary>UTC timestamp of the most recent snapshot push. Null if none.</summary>
    public DateTime? LastSyncedAtUtc { get; set; }

    /// <summary>Human-readable reason when <see cref="IsEnabled"/> is false.
    /// "not_realty" | "no_active_connection". Null when enabled.</summary>
    public string? DisabledReason { get; set; }
}

public class InventoryProjectResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ProjectType { get; set; } = string.Empty; // Horizontal | Vertical
    public bool IsActive { get; set; }
    public DateTime SyncedAtUtc { get; set; }
}

public class InventoryUnitResponse
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public string UnitType { get; set; } = string.Empty; // horizontal | vertical
    public string UnitNumber { get; set; } = string.Empty;
    public string? UnitTypeCodeName { get; set; }
    public string? UnitStatus { get; set; }
    public decimal ListPrice { get; set; }
    public decimal FloorAreaSqm { get; set; }
    public decimal? LotAreaSqm { get; set; }
    public bool IsActive { get; set; }
}

// ──────────── inbound snapshot payload (PDMS → /api/connections/ingest) ────────────

/// <summary>
/// Wire shape PDMS POSTs when pushing a full inventory snapshot through the
/// connection bridge. Body of an <c>/ingest</c> call with <c>kind</c>:
/// <c>"inventory.snapshot"</c>.
/// </summary>
public class InventorySnapshotPayload
{
    [Required]
    public string Kind { get; set; } = "inventory.snapshot";

    public DateTime SnapshotAtUtc { get; set; } = DateTime.UtcNow;

    public List<InventorySnapshotProject> Projects { get; set; } = new();
    public List<InventorySnapshotUnit> Units { get; set; } = new();
}

public class InventorySnapshotProject
{
    [Required]
    [MaxLength(64)]
    public string RemoteProjectId { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    /// <summary>"Horizontal" | "Vertical".</summary>
    [Required]
    [MaxLength(20)]
    public string ProjectType { get; set; } = "Horizontal";

    public bool IsActive { get; set; } = true;
}

public class InventorySnapshotUnit
{
    [Required]
    [MaxLength(64)]
    public string RemoteUnitId { get; set; } = string.Empty;

    [Required]
    [MaxLength(64)]
    public string RemoteProjectId { get; set; } = string.Empty;

    /// <summary>"horizontal" | "vertical".</summary>
    [Required]
    [MaxLength(20)]
    public string UnitType { get; set; } = "horizontal";

    [Required]
    [MaxLength(100)]
    public string UnitNumber { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? UnitTypeCodeName { get; set; }

    [MaxLength(20)]
    public string? UnitStatus { get; set; }

    public decimal ListPrice { get; set; }
    public decimal FloorAreaSqm { get; set; }
    public decimal? LotAreaSqm { get; set; }
    public bool IsActive { get; set; } = true;
}
