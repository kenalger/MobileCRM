using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IActivityRepository
{
    Task<Activity> CreateAsync(Activity activity);
    Task<(List<Activity> Items, int TotalCount)> GetByOpportunityIdAsync(Guid opportunityId, int page, int pageSize);
    Task<Activity?> GetByIdAsync(int id);
    Task<ActivityAttachment> AddAttachmentAsync(ActivityAttachment attachment);

    /// <summary>
    /// Fast aggregate for an organization. Joins Activity → Opportunity,
    /// filters by OrganizationId + optional date range, groups by Type.
    /// Single DB round-trip.
    /// </summary>
    Task<Dictionary<string, int>> GetTypeCountsForOrganizationAsync(
        int organizationId, DateTime? from, DateTime? to);
}
