using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IReservationRepository
{
    Task<(List<Reservation> items, int totalCount)> ListAsync(
        int organizationId, string? status, string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>Detail load — includes Person, AgentUser, ApprovedByUser,
    /// CancelledByUser, PaymentTerms, Items, StatusEvents (with ActorUser).</summary>
    Task<Reservation?> GetByIdAsync(int organizationId, Guid id, CancellationToken ct);

    /// <summary>Active (non-cancelled) reservation for a deal, or null. Used by the
    /// deal detail to swap "Convert" with "View".</summary>
    Task<Reservation?> GetActiveForOpportunityAsync(int organizationId, Guid opportunityId, CancellationToken ct);

    Task<Reservation> AddAsync(Reservation reservation, CancellationToken ct);

    Task SaveAsync(CancellationToken ct);

    /// <summary>
    /// Direct UPDATE on the Reservations row by raw SQL — bypasses EF's
    /// change tracker entirely. Used by the save-draft + submit paths to
    /// avoid phantom-tracking concurrency exceptions seen when the loaded
    /// entity graph contained orphaned/dropped child rows. Returns the
    /// number of rows affected (should always be 1 for an existing row).
    /// </summary>
    Task<int> UpdateReservationDirectAsync(Reservation reservation, CancellationToken ct);

    /// <summary>Insert a single status event without touching the parent
    /// reservation. Used by submit/approve/cancel flows that combine a
    /// direct reservation update with an event row insert.</summary>
    Task AddStatusEventAsync(ReservationStatusEvent ev, CancellationToken ct);

    /// <summary>Upsert PaymentTerms by ReservationId — inserts when no row
    /// exists, updates the existing row otherwise.</summary>
    Task UpsertPaymentTermsAsync(ReservationPaymentTerms terms, CancellationToken ct);

    /// <summary>Next sequence number for the (org, year) bucket. Used by
    /// ReservationNumberGenerator.</summary>
    Task<int> NextSequenceForYearAsync(int organizationId, int year, CancellationToken ct);
}
