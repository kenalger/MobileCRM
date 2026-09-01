using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Snapshot of a single PDMS unit (lot for horizontal projects, unit for vertical).
/// Belongs to one <see cref="InventoryProject"/>; the deal form filters by
/// project + unit_type so the user only sees units that match the selected
/// project's hierarchy.
/// </summary>
public class InventoryUnit
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public int OrganizationId { get; set; }

    public int OrganizationConnectionId { get; set; }
    public OrganizationConnection? Connection { get; set; }

    public Guid InventoryProjectId { get; set; }
    public InventoryProject? Project { get; set; }

    /// <summary>PDMS unit uuid.</summary>
    [Required]
    [MaxLength(64)]
    public string RemoteUnitId { get; set; } = string.Empty;

    /// <summary>"horizontal" or "vertical" — denormalised so unit queries don't
    /// have to join back to <see cref="InventoryProject"/>.</summary>
    [Required]
    [MaxLength(20)]
    public string UnitType { get; set; } = "horizontal";

    /// <summary>Display label: lot_number for horizontal, unit_number for vertical.</summary>
    [Required]
    [MaxLength(100)]
    public string UnitNumber { get; set; } = string.Empty;

    /// <summary>PDMS unit_type.code_name (e.g. "T1", "STUDIO"). Display only.</summary>
    [MaxLength(50)]
    public string? UnitTypeCodeName { get; set; }

    /// <summary>"Available" | "Reserved" | "Sold" | "Held" — passes through verbatim from PDMS.</summary>
    [MaxLength(20)]
    public string? UnitStatus { get; set; }

    public decimal ListPrice { get; set; }

    public decimal FloorAreaSqm { get; set; }

    /// <summary>Only meaningful for horizontal units. Null for vertical.</summary>
    public decimal? LotAreaSqm { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime SyncedAtUtc { get; set; } = DateTime.UtcNow;
}
