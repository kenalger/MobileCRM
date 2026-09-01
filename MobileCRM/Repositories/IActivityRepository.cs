using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IActivityRepository
{
    Task<Activity> CreateAsync(Activity activity);

    /// <summary>
    /// The deal's own activities UNION the contact's pre-deal (deal-less)
    /// activities. Pass the deal's PersonId to include that history; pass null
    /// for a deal with no contact attached.
    /// </summary>
    Task<(List<Activity> Items, int TotalCount)> GetByOpportunityIdAsync(Guid opportunityId, int organizationId, Guid? personId, int page, int pageSize, int? salesPersonId = null);

    /// <summary>A contact's full timeline, with or without deals.</summary>
    Task<(List<Activity> Items, int TotalCount)> GetByPersonIdAsync(Guid personId, int organizationId, int page, int pageSize, int? salesPersonId = null);

    Task<Activity?> GetByIdAsync(int id);
    Task<ActivityAttachment> AddAttachmentAsync(ActivityAttachment attachment);

    /// <summary>
    /// Fast aggregate for an organization. Filters by Activity.OrganizationId
    /// + optional date range, groups by Type. Single DB round-trip.
    /// </summary>
    Task<Dictionary<string, int>> GetTypeCountsForOrganizationAsync(
        int organizationId, DateTime? from, DateTime? to);
}
