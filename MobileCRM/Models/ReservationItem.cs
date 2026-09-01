using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// One unit / line-item on a reservation. Snapshotted from the source deal's
/// <see cref="OpportunityItem"/> rows at convert time. Trading-mode REALTY
/// orgs let a single deal carry multiple units (multiple lots in one
/// reservation), so the headline fields on <see cref="Reservation"/>
/// (`UnitNumber`, `UnitTypeCode`, etc.) only describe the primary unit —
/// the full list lives here.
/// </summary>
public class ReservationItem
{
    public Guid Id { get; set; }

    public Guid ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;

    /// <summary>Display label as it was on the deal item — usually
    /// "&lt;UnitNumber&gt; · &lt;UnitTypeCode&gt;" when the deal was wired
    /// through the PDMS inventory picker, otherwise free-text.</summary>
    [Required, MaxLength(200)]
    public string ItemName { get; set; } = string.Empty;

    /// <summary>Parsed from <see cref="ItemName"/> at convert time when the
    /// dotted format matches. Null for free-text items.</summary>
    [MaxLength(50)]
    public string? UnitNumber { get; set; }

    [MaxLength(50)]
    public string? UnitTypeCode { get; set; }

    public decimal? FloorAreaSqm { get; set; }

    /// <summary>PDMS unit uuid as text — only set when the deal was wired
    /// through inventory and we can look the unit up post-convert. Today the
    /// deal doesn't carry this either (see § future work in the handoff), so
    /// it's typically null. Kept as a column so a later schema upgrade on
    /// <see cref="OpportunityItem"/> can backfill without a migration here.</summary>
    [MaxLength(64)]
    public string? RemoteUnitId { get; set; }

    public decimal Quantity { get; set; } = 1m;
    public decimal Price { get; set; }
    public decimal LineTotal { get; set; }

    public int SortOrder { get; set; }
}
