using System.ComponentModel.DataAnnotations;
using MobileCRM.Models;

namespace MobileCRM.DTOs.Reservations;

/// <summary>Defaults for any field that doesn't have one on the form yet.</summary>
public static class ReservationConstants
{
    public const decimal DefaultReservationFee = 10000m;
    /// <summary>Reserved for the future. Transfer fees are NOT part of the
    /// reservation today (F-SAM-004 marks the 6.5% as "Exclusive of").</summary>
    public const decimal DefaultTransferFeeRate = 0m;

    /// <summary>Format: <c>RSV-{yyyy}-{seq:0000}</c>. Sequence is per-org,
    /// re-starts each year. Generation lives in ReservationNumberGenerator.</summary>
    public const string NumberFormat = "RSV-{0:yyyy}-{1:0000}";
}

// ──────────────── response shapes (CRM → frontend) ────────────────

public class ReservationListItemResponse
{
    public Guid Id { get; set; }
    public string ReservationNumber { get; set; } = string.Empty;
    public Guid OpportunityId { get; set; }
    public string DealName { get; set; } = string.Empty;

    public string CustomerName { get; set; } = string.Empty;
    public string ProjectName { get; set; } = string.Empty;
    public string? UnitNumber { get; set; }

    public decimal GrandTotal { get; set; }
    public string Status { get; set; } = string.Empty;

    public string AgentName { get; set; } = string.Empty;
    public string? ApprovedByName { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public class ReservationDetailResponse
{
    public Guid Id { get; set; }
    public string ReservationNumber { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;

    public Guid OpportunityId { get; set; }
    public string DealName { get; set; } = string.Empty;
    public Guid PersonId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public int AgentUserId { get; set; }
    public string AgentName { get; set; } = string.Empty;
    public int? CoAssistedByUserId { get; set; }
    public string? CoAssistedByName { get; set; }

    public DateTime ReservationDate { get; set; }
    public string? BuyerResidence { get; set; }

    public string ProjectName { get; set; } = string.Empty;
    public string? ProjectLocation { get; set; }
    /// <summary>Primary unit's type code — mirrors <c>Items[0].UnitTypeCode</c>
    /// for back-compat with form-style single-unit views.</summary>
    public string? UnitTypeCode { get; set; }
    public string? UnitNumber { get; set; }
    public decimal? FloorAreaSqm { get; set; }
    public string? RemoteUnitId { get; set; }

    /// <summary>All units on this reservation. Reservation Phase 9 — Trading-mode
    /// REALTY deals can carry several lots per deal. Each row mirrors what
    /// the deal's <c>OpportunityItems</c> had at convert time.</summary>
    public List<ReservationItemResponse> Items { get; set; } = new();

    public decimal TotalContractPrice { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal NetTotal { get; set; }
    public decimal TransferFeeRate { get; set; }
    public decimal TransferFees { get; set; }
    public decimal GrandTotal { get; set; }

    public string? PaymentMode { get; set; }
    public ReservationPaymentTermsResponse? PaymentTerms { get; set; }

    public decimal ReservationFeeAmount { get; set; }
    public string? ReservationFeeMethod { get; set; }
    public string? ReservationFeeCheckNo { get; set; }
    public DateTime? ReservationFeeCheckDate { get; set; }
    public string? ReservationFeeBranch { get; set; }
    public string? ReservationFeePurpose { get; set; }

    public DateTime? NonRefundableAcknowledgedAtUtc { get; set; }

    public int? ApprovedByUserId { get; set; }
    public string? ApprovedByName { get; set; }
    public DateTime? ApprovedAtUtc { get; set; }

    public DateTime? SubmittedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public string? CancellationReason { get; set; }
    public int? CancelledByUserId { get; set; }
    public string? CancelledByName { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public List<ReservationStatusEventResponse> StatusEvents { get; set; } = new();

    // ── PDMS push (Phase 15) ──
    public DateTime? PushedToPdmsAtUtc { get; set; }
    public Guid? RemotePdmsReservationId { get; set; }
}

public class ReservationItemResponse
{
    public Guid Id { get; set; }
    public string ItemName { get; set; } = string.Empty;
    public string? UnitNumber { get; set; }
    public string? UnitTypeCode { get; set; }
    public decimal? FloorAreaSqm { get; set; }
    public string? RemoteUnitId { get; set; }
    public decimal Quantity { get; set; }
    public decimal Price { get; set; }
    public decimal LineTotal { get; set; }
    public int SortOrder { get; set; }
}

public class ReservationPaymentTermsResponse
{
    public decimal? RemainingBalance { get; set; }
    public DateTime? BalanceDueDate { get; set; }

    public decimal? DownPaymentAmount { get; set; }
    public decimal? DownPaymentPercent { get; set; }
    public int? DownPaymentMonths { get; set; }
    public string? PromoNote { get; set; }
    public decimal? MonthlyPayment { get; set; }
    public DateTime? TermFrom { get; set; }
    public DateTime? TermTo { get; set; }
    public decimal? BalloonAmount { get; set; }
    public DateTime? BalloonDate { get; set; }
    public decimal? BalancePercent { get; set; }

    public string? LenderName { get; set; }
    public string? LenderRatio { get; set; }
}

public class ReservationStatusEventResponse
{
    public long Id { get; set; }
    public string FromStatus { get; set; } = string.Empty;
    public string ToStatus { get; set; } = string.Empty;
    public int ActorUserId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

// ──────────────── request shapes (frontend → CRM) ────────────────

public class SaveReservationDraftRequest
{
    public DateTime? ReservationDate { get; set; }

    /// <summary>Optional override of the project location (not on the deal/PDMS today).</summary>
    [MaxLength(200)] public string? ProjectLocation { get; set; }

    public decimal? DiscountAmount { get; set; }

    [MaxLength(20)] public string? PaymentMode { get; set; }

    public PaymentTermsDraft? PaymentTerms { get; set; }

    public decimal? ReservationFeeAmount { get; set; }
    [MaxLength(10)] public string? ReservationFeeMethod { get; set; }
    [MaxLength(50)] public string? ReservationFeeCheckNo { get; set; }
    public DateTime? ReservationFeeCheckDate { get; set; }
    [MaxLength(100)] public string? ReservationFeeBranch { get; set; }
    [MaxLength(200)] public string? ReservationFeePurpose { get; set; }

    public int? CoAssistedByUserId { get; set; }
}

public class PaymentTermsDraft
{
    public decimal? RemainingBalance { get; set; }
    public DateTime? BalanceDueDate { get; set; }

    public decimal? DownPaymentAmount { get; set; }
    public decimal? DownPaymentPercent { get; set; }
    public int? DownPaymentMonths { get; set; }
    [MaxLength(200)] public string? PromoNote { get; set; }
    public decimal? MonthlyPayment { get; set; }
    public DateTime? TermFrom { get; set; }
    public DateTime? TermTo { get; set; }
    public decimal? BalloonAmount { get; set; }
    public DateTime? BalloonDate { get; set; }
    public decimal? BalancePercent { get; set; }

    [MaxLength(100)] public string? LenderName { get; set; }
    [MaxLength(10)] public string? LenderRatio { get; set; }
}

public class SubmitReservationRequest
{
    [Required]
    public bool NonRefundableAcknowledged { get; set; }
}

public class ApproveReservationRequest
{
    [MaxLength(1000)] public string? Notes { get; set; }
}

public class CancelReservationRequest
{
    [Required, MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}

public class CreateReservationResponse
{
    public Guid Id { get; set; }
    public string ReservationNumber { get; set; } = string.Empty;
}

/// <summary>Result of <c>POST /api/reservations/{id}/push-to-pdms</c>.</summary>
public class PushReservationResponse
{
    /// <summary>True when the push reached PDMS (or the cached id was returned).</summary>
    public bool Ok { get; set; }
    /// <summary>PDMS-side reservation id (uuid). Populated for both fresh pushes
    /// and cached idempotent responses.</summary>
    public Guid? RemoteReservationId { get; set; }
    public DateTime? PushedAtUtc { get; set; }
    /// <summary>True when the push was a no-op because the reservation was
    /// already in PDMS (PushedToPdmsAtUtc was set and force=false).</summary>
    public bool AlreadyPushed { get; set; }
}
