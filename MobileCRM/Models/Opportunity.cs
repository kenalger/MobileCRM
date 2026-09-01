using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class Opportunity
{
    public Guid Id { get; set; }

    public int OrganizationId { get; set; }

    public int OwnerUserId { get; set; }

    [Required, MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Description { get; set; }

    [Required, MaxLength(200)]
    public string Item { get; set; } = string.Empty;

    public ICollection<OpportunityItem> OpportunityItems { get; set; } = new List<OpportunityItem>();

    public string Rating { get; set; } = "Cold";
    public decimal Amount { get; set; }

    public DateTime? ExpectedCloseDateUtc { get; set; }

    [MaxLength(10)]
    public string Status { get; set; } = "Open";

    public int? SalesStageId { get; set; }

    public Guid? PersonId { get; set; }

    [MaxLength(500)]
    public string? CloseReason { get; set; }

    /// <summary>
    /// When true, the deal has been "released" back to the organization — it is
    /// visible to every member and can be claimed by anyone (claim = reassign
    /// to self + flip this flag back to false). Set by the manual Release
    /// action in the reassign flow. The original OwnerUserId stays on the
    /// record for audit; the flag is the authoritative "is this up for grabs?"
    /// signal.
    /// </summary>
    public bool IsReleased { get; set; } = false;

    /// <summary>
    /// Set when a Won deal has been pushed to Movere via Convert-to-Dispatch.
    /// Drives idempotency (re-push is a no-op unless force=true) and the
    /// "Dispatched ✓" chip. Manufacturing orgs only. See Skills/connectiontoacs.md.
    /// </summary>
    public DateTime? ConvertedToDispatchAtUtc { get; set; }

    /// <summary>Movere-side dispatch id (uuid) returned on a successful push.</summary>
    public Guid? RemoteDispatchId { get; set; }

    /// <summary>
    /// Set when a GENERAL deal has been pushed to the General Trading ERP as a
    /// sales order. Records the MOST RECENT push (multiple SOs per deal are
    /// allowed — no idempotency guard) and drives the "Sales Order SO-YYYY-NNNN ✓"
    /// chip on the deal screen. See Skills/generaltradingsalesorder.md.
    /// </summary>
    public long? TradingSalesOrderId { get; set; }

    /// <summary>ERP sales-order document number (e.g. "SO-2026-0006") from the last push.</summary>
    [MaxLength(40)]
    public string? TradingSalesOrderNo { get; set; }

    /// <summary>When the last sales order was pushed to the Trading ERP.</summary>
    public DateTime? TradingSalesOrderAtUtc { get; set; }

    /// <summary>
    /// The ERP-side status observed for <see cref="TradingSalesOrderId"/> once it
    /// reached "approved or beyond" (Approved / Partial / Delivered / Closed).
    /// Stored verbatim so the UI can say "delivered" rather than mis-stating
    /// "approved". Null until the status sync sees it.
    /// See TRADING_SO_STATUS_HANDOFF.md.
    /// </summary>
    [MaxLength(20)]
    public string? TradingSoApprovedStatus { get; set; }

    /// <summary>When the sync first observed the sales order as approved-or-beyond.</summary>
    public DateTime? TradingSoApprovedAtUtc { get; set; }

    /// <summary>
    /// Idempotency guard for the approval notification — set once, when the owner
    /// is notified, and never cleared. The sync skips any deal where this is set,
    /// so a deal is notified at most once per pushed sales order. Deliberately
    /// separate from <see cref="TradingSoApprovedAtUtc"/>: the observation and the
    /// notification are different events, and keeping them apart means a failed
    /// notification write does not silently look like "already handled".
    /// </summary>
    public DateTime? TradingSoApprovalNotifiedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Organization Organization { get; set; } = null!;
    public User OwnerUser { get; set; } = null!;
    public SalesStage? SalesStageNav { get; set; }
    public Person? Person { get; set; }
}
