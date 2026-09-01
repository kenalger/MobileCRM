namespace MobileCRM.DTOs.Opportunities;

public class OpportunityResponse
{
    public Guid Id { get; set; }
    public int OrganizationId { get; set; }
    public int OwnerUserId { get; set; }
    /// <summary>
    /// Display name of the deal's current owner (the sales representative). Derived
    /// from the OwnerUser navigation; null only if the owner could not be resolved.
    /// </summary>
    public string? OwnerUserName { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>
    /// Legacy single-item field. Kept for backward compatibility — clients that have not
    /// migrated to <see cref="Items"/> can keep reading this.
    /// </summary>
    public string Item { get; set; } = string.Empty;

    /// <summary>
    /// Multiple line items. If the opportunity was created before the migration and only
    /// has a value in the legacy Item column, this list contains a single synthesized entry.
    /// </summary>
    public List<OpportunityItemDTO> Items { get; set; } = new();

    public decimal Amount { get; set; }
    public DateTime? ExpectedCloseDateUtc { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Rating { get; set; } = string.Empty;
    public int? SalesStageId { get; set; }
    public string? SalesStageName { get; set; }
    public string? CloseReason { get; set; }
    public Guid? PersonId { get; set; }
    public string? PersonName { get; set; }
    public string? PersonCompanyName { get; set; }
    /// <summary>
    /// True when the deal has been released back to the org and is claimable
    /// by any member (drives the "Released" tab on the deals page and the
    /// Claim action on the row).
    /// </summary>
    public bool IsReleased { get; set; }

    /// <summary>
    /// Set once a Won manufacturing deal has been pushed to Movere via
    /// Convert-to-Dispatch. The client shows a "Dispatched" chip and hides the
    /// Convert button when this is non-null.
    /// </summary>
    public DateTime? ConvertedToDispatchAtUtc { get; set; }
    /// <summary>Movere-side dispatch id (uuid) once converted; null otherwise.</summary>
    public Guid? RemoteDispatchId { get; set; }

    /// <summary>
    /// Set once a GENERAL deal has been pushed to the General Trading ERP as a
    /// sales order (most recent push). The client shows a "Sales Order ✓" chip.
    /// </summary>
    public long? TradingSalesOrderId { get; set; }
    /// <summary>ERP sales-order document number from the last push, e.g. "SO-2026-0006".</summary>
    public string? TradingSalesOrderNo { get; set; }
    public DateTime? TradingSalesOrderAtUtc { get; set; }

    /// <summary>
    /// The ERP status observed for the pushed sales order once it reached
    /// approved-or-beyond (Approved / Partial / Delivered / Closed), verbatim so the
    /// UI can say "delivered" rather than mis-stating "approved". Null until then.
    /// When this is set and Status is still "Open", the client shows the
    /// "mark this deal Won?" banner. See TRADING_SO_STATUS_HANDOFF.md.
    /// </summary>
    public string? TradingSoApprovedStatus { get; set; }
    /// <summary>When the sync first observed the order as approved-or-beyond.</summary>
    public DateTime? TradingSoApprovedAtUtc { get; set; }
    /// <summary>When the deal owner was notified. Set once; drives idempotency.</summary>
    public DateTime? TradingSoApprovalNotifiedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
