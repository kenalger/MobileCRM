using MobileCRM.DTOs.Activities;
using MobileCRM.DTOs.Common;

namespace MobileCRM.Services;

public interface IActivityService
{
    Task<ActivityResponse> CreateAsync(Guid opportunityId, CreateActivityRequest request, int salesPersonId, int organizationId);

    /// <summary>
    /// Logs an activity against a contact that has no deal yet. Counts toward
    /// the rep's KPI immediately and surfaces on any deal later created for
    /// that contact.
    /// </summary>
    Task<ActivityResponse> CreateForPersonAsync(Guid personId, CreateActivityRequest request, int salesPersonId, int organizationId);

    /// <summary>
    /// The deal's activities plus the contact's pre-deal history.
    /// </summary>
    Task<PagedResponse<ActivityResponse>?> GetByOpportunityIdAsync(Guid opportunityId, int organizationId, int page, int pageSize, int? salesPersonId = null);

    /// <summary>A contact's full timeline, across all of its deals and before any existed.</summary>
    Task<PagedResponse<ActivityResponse>?> GetByPersonIdAsync(Guid personId, int organizationId, int page, int pageSize, int? salesPersonId = null);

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

    /// <summary>
    /// Same as <see cref="AttachFileAsync"/> but reached without a deal —
    /// tenant-checked against Activity.OrganizationId directly. Used by the
    /// contact-activity route, where an activity may be just a type + image.
    /// </summary>
    Task<ActivityAttachmentResponse> AttachFileToActivityAsync(
        int activityId,
        Stream content,
        string fileName,
        string contentType,
        long fileSize,
        int uploadedBy,
        int organizationId,
        CancellationToken cancellationToken = default);
}
