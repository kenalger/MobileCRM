using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Append-only audit row written on every status flip of a reservation.
/// Renders the "Status timeline" card on the View page without polluting
/// the parent row with N columns.
/// </summary>
public class ReservationStatusEvent
{
    public long Id { get; set; }

    public Guid ReservationId { get; set; }
    public Reservation Reservation { get; set; } = null!;

    [Required, MaxLength(20)]
    public string FromStatus { get; set; } = string.Empty;

    [Required, MaxLength(20)]
    public string ToStatus { get; set; } = string.Empty;

    public int ActorUserId { get; set; }
    public User ActorUser { get; set; } = null!;

    [MaxLength(1000)]
    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
