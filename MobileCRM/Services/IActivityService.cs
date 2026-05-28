using MobileCRM.DTOs.Activities;
using MobileCRM.DTOs.Common;

namespace MobileCRM.Services;

public interface IActivityService
{
    Task<ActivityResponse> CreateAsync(Guid opportunityId, CreateActivityRequest request, int salesPersonId, int organizationId);
    Task<PagedResponse<ActivityResponse>?> GetByOpportunityIdAsync(Guid opportunityId, int organizationId, int page, int pageSize);
    Task<ActivitySummaryResponse> GetSummaryAsync(int organizationId, DateTime? from, DateTime? to);

    /// <summary>
    /// Uploads a file to Supabase Storage and stores its metadata as an
    /// attachment on the activity. The activity must belong to the org.
    /// </summary>
    Task<ActivityAttachmentResponse> AttachFileAsync(
        Guid opportunityId,
        int activityId,
        Stream content,
        string fileName,
        string contentType,
        long fileSize,
        int uploadedBy,
        int organizationId,
        CancellationToken cancellationToken = default);
}
