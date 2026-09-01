namespace MobileCRM.Models;

/// <summary>
/// Tagged-union of payment plan details for a <see cref="Reservation"/>.
/// Only the fields relevant to the parent's <see cref="Reservation.PaymentMode"/>
/// are populated — see <c>Skills/Reservation.md</c> § 4.
/// One row per reservation (1:1, cascade).
/// </summary>
public class ReservationPaymentTerms
{
    public Guid Id { get; set; }

    public Guid ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;

    // ── Spot Cash leg ──
    public decimal? RemainingBalance { get; set; }
    public DateTime? BalanceDueDate { get; set; }

    // ── Financing common (in-house, Bank, PAG-IBIG) ──
    public decimal? DownPaymentAmount { get; set; }
    public decimal? DownPaymentPercent { get; set; } = 15m;
    public int? DownPaymentMonths { get; set; } = 24;

    public string? PromoNote { get; set; }

    public decimal? MonthlyPayment { get; set; }
    public DateTime? TermFrom { get; set; }
    public DateTime? TermTo { get; set; }

    public decimal? BalloonAmount { get; set; }
    public DateTime? BalloonDate { get; set; }

    public decimal? BalancePercent { get; set; } = 85m;

    // ── Bank / PAG-IBIG specifics ──
    public string? LenderName { get; set; }
    public string? LenderRatio { get; set; }
}
