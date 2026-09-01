using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Opportunities;

namespace MobileCRM.Services;

public interface IOpportunityService
{
    Task<OpportunityResponse?> GetByIdAsync(Guid id, int organizationId);
    Task<PagedResponse<OpportunityResponse>> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search,
        int? ownerUserId = null,
        IReadOnlyList<int>? salesStageIds = null,
        IReadOnlyList<string>? statuses = null,
        IReadOnlyList<string>? ratings = null,
        IReadOnlyList<int>? ownerUserIds = null,
        IReadOnlyList<Guid>? personIds = null,
        bool releasedOnly = false);
    Task<OpportunityResponse> CreateAsync(CreateOpportunityRequest request, int ownerUserId, int organizationId);
    Task<OpportunityResponse?> UpdateAsync(Guid id, UpdateOpportunityRequest request, int organizationId, int changedByUserId = 0);
    Task<OpportunityResponse?> ChangeSalesStageAsync(Guid id, int? salesStageId, int organizationId, int changedByUserId = 0);
    Task<OpportunityResponse?> ChangeStatusAsync(Guid id, string status, string? closeReason, int organizationId, int changedByUserId = 0);
    Task<OpportunityResponse?> ChangeRatingAsync(Guid id, string rating, int organizationId, int changedByUserId = 0);
    Task<OpportunityResponse?> ReassignAsync(Guid id, int newOwnerUserId, string? reason, int reassignedByUserId, int organizationId);
    Task<List<ReassignmentHistoryResponse>> GetReassignmentHistoryAsync(Guid opportunityId, int organizationId);
    /// <summary>
    /// Mark the deal as released back to the organization. Any member can then
    /// claim it via <see cref="ClaimAsync"/>. Open deals only — Won / Lost
    /// deals cannot be released. Records an OpportunityHistory entry.
    /// </summary>
    Task<OpportunityResponse?> ReleaseAsync(Guid id, int releasedByUserId, int organizationId, string? reason = null);
    /// <summary>
    /// Claim a released deal: sets the current user as owner and flips the
    /// IsReleased flag back to false. Throws if the deal is not currently
    /// released. Records an OpportunityHistory entry.
    /// </summary>
    Task<OpportunityResponse?> ClaimAsync(Guid id, int claimingUserId, int organizationId);

    /// <summary>
    /// Push a Won deal to Movere as a dispatch record. Won-only; idempotent
    /// (re-push is a no-op returning the cached remote id unless <paramref name="force"/>
    /// is true). Requires an active Movere connection for the org. Manufacturing
    /// orgs only — enforced by <c>[RequireManufacturingOrg]</c> at the controller.
    /// See Skills/connectiontoacs.md.
    /// </summary>
    Task<ConvertToDispatchResponse> ConvertToDispatchAsync(
        int organizationId, int currentUserId, Guid id, bool force, CancellationToken ct);
}
