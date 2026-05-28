using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IOpportunityRepository
{
    Task<Opportunity?> GetByIdAsync(Guid id, int organizationId);
    Task<(List<Opportunity> Items, int TotalCount, decimal TotalAmount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        int? ownerUserId = null,
        IReadOnlyList<int>? salesStageIds = null,
        IReadOnlyList<string>? statuses = null,
        IReadOnlyList<string>? ratings = null,
        IReadOnlyList<int>? ownerUserIds = null,
        bool includeReleased = false,
        bool releasedOnly = false);
    Task<Opportunity> CreateAsync(Opportunity opportunity);
    Task<Opportunity> UpdateAsync(Opportunity opportunity);
}
