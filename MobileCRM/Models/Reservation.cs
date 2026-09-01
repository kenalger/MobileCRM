using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Realty reservation — the formal commitment that follows a won deal. The rep
/// converts an <see cref="Opportunity"/> into a Reservation, captures payment
/// terms + reservation fee details, then submits for Admin/CoAdmin approval.
/// Mirrors form F-SAM-004; see <c>Skills/Reservation.md</c>.
/// Gated to REALTY orgs only via <c>RequireRealtyOrgAttribute</c>.
/// </summary>
public class Reservation
{
    public Guid Id { get; set; }

    public int OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    /// <summary>The deal this came from. RESTRICT delete — a deal that has
    /// reservations (including cancelled ones) can't be deleted.</summary>
    public Guid OpportunityId { get; set; }
    public Opportunity Opportunity { get; set; } = null!;

    /// <summary>The buyer. Denormalized from <c>Opportunity.Person</c> at
    /// convert time so list queries don't have to two-hop through Opportunity.</summary>
    public Guid PersonId { get; set; }
    public Person Person { get; set; } = null!;

    /// <summary>Frozen at convert time — the deal owner who initiated the
    /// reservation. Stays even if the deal is reassigned later.</summary>
    public int AgentUserId { get; set; }
    public User AgentUser { get; set; } = null!;

    public int? CoAssistedByUserId { get; set; }

    /// <summary>Server-generated identifier: <c>RSV-{yyyy}-{seq}</c> per org.
    /// Unique within an org via a composite index.</summary>
    [Required, MaxLength(50)]
    public string ReservationNumber { get; set; } = string.Empty;

    public DateTime ReservationDate { get; set; } = DateTime.UtcNow.Date;

    // ── Buyer details ──
    [MaxLength(500)]
    public string? BuyerResidence { get; set; }

    /// <summary>All units/items on the reservation. Trading-mode REALTY deals
    /// can carry several lots in a single reservation — the headline
    /// `Unit*` fields below describe only the first one.</summary>
    public ICollection<ReservationItem> Items { get; set; } = new List<ReservationItem>();

    // ── Property snapshot (frozen from deal/PDMS at convert time) ──
    [Required, MaxLength(200)]
    public string ProjectName { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? ProjectLocation { get; set; }

    [MaxLength(50)]
    public string? UnitTypeCode { get; set; }

    [MaxLength(50)]
    public string? UnitNumber { get; set; }

    public decimal? FloorAreaSqm { get; set; }

    /// <summary>PDMS unit uuid as text — only set if the deal was wired
    /// through the inventory picker. Null for free-text items.</summary>
    [MaxLength(64)]
    public string? RemoteUnitId { get; set; }

    // ── Pricing (TCP from deal; Discount/Net/Transfer/Grand recompute live until submit, then frozen) ──
    public decimal TotalContractPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetTotal { get; set; }
    /// <summary>Always 0 — the F-SAM-004 6.5% transfer fee is "Exclusive of"
    /// the contract price and paid by the buyer separately at turnover.
    /// Column kept so existing rows parse; service code zeroes it.</summary>
    public decimal TransferFeeRate { get; set; } = 0m;
    public decimal TransferFees { get; set; }
    public decimal GrandTotal { get; set; }

    /// <summary>SpotCash | Financing | BankFinancing | PagIbigFinancing. Null
    /// until the rep picks a mode.</summary>
    [MaxLength(20)]
    public string? PaymentMode { get; set; }

    public ReservationPaymentTerms? PaymentTerms { get; set; }

    // ── Reservation fee ──
    public decimal ReservationFeeAmount { get; set; } = 10000m;

    /// <summary>Cash | Check.</summary>
    [MaxLength(10)]
    public string? ReservationFeeMethod { get; set; }

    [MaxLength(50)]
    public string? ReservationFeeCheckNo { get; set; }

    public DateTime? ReservationFeeCheckDate { get; set; }

    [MaxLength(100)]
    public string? ReservationFeeBranch { get; set; }

    [MaxLength(200)]
    public string? ReservationFeePurpose { get; set; }

    // ── Acknowledgment + approval ──
    public DateTime? NonRefundableAcknowledgedAtUtc { get; set; }

    /// <summary>Admin or CoAdmin who flipped status Pending → Approved.</summary>
    public int? ApprovedByUserId { get; set; }
    public User? ApprovedByUser { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }

    // ── Lifecycle ──
    [Required, MaxLength(20)]
    public string Status { get; set; } = ReservationStatuses.Draft;

    public DateTime? SubmittedAtUtc { get; set; }

    public DateTime? CancelledAtUtc { get; set; }

    [MaxLength(500)]
    public string? CancellationReason { get; set; }

    public int? CancelledByUserId { get; set; }
    public User? CancelledByUser { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ReservationStatusEvent> StatusEvents { get; set; } = new List<ReservationStatusEvent>();

    // ── PDMS handoff (Phase 15) ──
    /// <summary>Set when an Approved reservation has been pushed to PDMS.
    /// Used both for idempotency (don't double-push) and UI ("Already in PDMS").</summary>
    public DateTime? PushedToPdmsAtUtc { get; set; }

    /// <summary>The id PDMS returned when it created the reservation row on
    /// its side. Null until the first successful push.</summary>
    public Guid? RemotePdmsReservationId { get; set; }
}

/// <summary>Centralized status constants so controllers/services share one
/// vocabulary. The set is intentionally small — see <c>Skills/Reservation.md</c>.</summary>
public static class ReservationStatuses
{
    public const string Draft     = "Draft";
    public const string Pending   = "Pending";
    public const string Approved  = "Approved";
    public const string Cancelled = "Cancelled";
}

public static class ReservationPaymentModes
{
    public const string SpotCash         = "SpotCash";
    public const string Financing        = "Financing";
    public const string BankFinancing    = "BankFinancing";
    public const string PagIbigFinancing = "PagIbigFinancing";

    public static bool IsValid(string? v) =>
        v == SpotCash || v == Financing || v == BankFinancing || v == PagIbigFinancing;
}

public static class ReservationFeeMethods
{
    public const string Cash  = "Cash";
    public const string Check = "Check";

    public static bool IsValid(string? v) => v == Cash || v == Check;
}
