using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Reservations;

namespace MobileCRM.Services.Reservations;

public interface IReservationService
{
    /// <summary>Paged list scoped to the caller's org.</summary>
    Task<PagedResponse<ReservationListItemResponse>> ListAsync(
        int organizationId, string? status, string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>Full detail; throws KeyNotFoundException when missing.</summary>
    Task<ReservationDetailResponse> GetByIdAsync(int organizationId, Guid id, CancellationToken ct);

    /// <summary>Active reservation for a deal, or null. Returned to the deal
    /// detail so the UI can swap the "Convert" CTA for a "View" link.</summary>
    Task<ReservationDetailResponse?> GetByDealAsync(int organizationId, Guid opportunityId, CancellationToken ct);

    // ──── lifecycle (filled in Phase 4–6) ────

    /// <summary>Phase 4. Creates a Draft reservation from a deal — snapshots
    /// customer + unit + TCP. Throws InvalidOperationException with code
    /// <c>active_reservation_exists</c> if the deal already has one.</summary>
    Task<CreateReservationResponse> CreateFromDealAsync(int organizationId, int currentUserId, Guid opportunityId, CancellationToken ct);

    /// <summary>Phase 5. Persists in-progress edits while Status == Draft.</summary>
    Task SaveDraftAsync(int organizationId, int currentUserId, Guid id, SaveReservationDraftRequest request, CancellationToken ct);

    /// <summary>Phase 5. Validates required fields, freezes pricing, flips
    /// Draft → Pending.</summary>
    Task SubmitAsync(int organizationId, int currentUserId, Guid id, SubmitReservationRequest request, CancellationToken ct);

    /// <summary>Phase 6. Admin/CoAdmin-only — flips Pending → Approved, records
    /// approver + timestamp.</summary>
    Task ApproveAsync(int organizationId, int currentUserId, string currentUserRole, Guid id, ApproveReservationRequest request, CancellationToken ct);

    /// <summary>Phase 6. Cancels from any non-Cancelled status.</summary>
    Task CancelAsync(int organizationId, int currentUserId, Guid id, CancelReservationRequest request, CancellationToken ct);

    /// <summary>Phase 10. Re-snapshots <see cref="Models.ReservationItem"/>
    /// rows from the source deal's <c>OpportunityItems</c>. Replaces the
    /// existing items wholesale (delete + insert). Draft only. Recovers
    /// reservations that pre-date the items table or got out of sync because
    /// the deal was edited after conversion.</summary>
    Task<int> ResyncItemsFromDealAsync(int organizationId, int currentUserId, Guid id, CancellationToken ct);

    /// <summary>Phase 15. Pushes an Approved reservation to PDMS. Idempotent —
    /// if <c>PushedToPdmsAtUtc</c> is already set and <paramref name="force"/>
    /// is false, returns the cached remote id without re-calling. Requires an
    /// active PDMS connection on the org; throws otherwise.</summary>
    Task<PushReservationResponse> PushToPdmsAsync(
        int organizationId, int currentUserId, Guid id, bool force, CancellationToken ct);
}
