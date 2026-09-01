using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Activities;
using MobileCRM.DTOs.Common;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class ActivityService : IActivityService
{
    private readonly IActivityRepository _activityRepo;
    private readonly IActivityTypeRepository _activityTypeRepo;
    private readonly IOpportunityRepository _opportunityRepo;
    private readonly ISupabaseStorageService _storage;
    private readonly AppDbContext _context;

    public ActivityService(
        IActivityRepository activityRepo,
        IActivityTypeRepository activityTypeRepo,
        IOpportunityRepository opportunityRepo,
        ISupabaseStorageService storage,
        AppDbContext context)
    {
        _activityRepo = activityRepo;
        _activityTypeRepo = activityTypeRepo;
        _opportunityRepo = opportunityRepo;
        _storage = storage;
        _context = context;
    }

    public async Task<ActivityResponse> CreateAsync(
        Guid opportunityId, CreateActivityRequest request, int salesPersonId, int organizationId)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(opportunityId, organizationId);
        if (opportunity == null)
            throw new InvalidOperationException("Opportunity not found.");

        if (string.Equals(opportunity.Status, "Won", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(opportunity.Status, "Lost", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"This deal is already marked as {opportunity.Status}. Activities can no longer be added to a closed deal.");

        // PersonId is stamped from the deal so a contact's timeline can be read
        // without joining through Opportunity.
        var activity = await BuildAndSaveAsync(
            request, salesPersonId, organizationId,
            opportunityId: opportunityId, personId: opportunity.PersonId);

        // ── History: ActivityAdded ──
        // Recorded against the deal so "Movement of Sales Representative" reflects
        // every interaction the rep logs against any opportunity. Contact-level
        // activities have no deal to hang history off, so they are absent from
        // that feed by design — see CreateForPersonAsync.
        _context.OpportunityHistories.Add(new OpportunityHistory
        {
            Id = Guid.NewGuid(),
            OpportunityId = opportunityId,
            OrganizationId = organizationId,
            Type = "ActivityAdded",
            OldValue = null,
            NewValue = activity.Type,
            ChangedByUserId = salesPersonId == 0 ? null : salesPersonId,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await _context.SaveChangesAsync();

        return MapToResponse(activity);
    }

    /// <summary>
    /// Logs an activity against a contact that has no deal yet. The row carries
    /// PersonId with a NULL OpportunityId; it counts toward the rep's activity
    /// KPI immediately (KPI attainment keys off SalesPersonId + type + window,
    /// not off the deal) and surfaces automatically on any deal later created
    /// for this contact via the read-time union in
    /// ActivityRepository.GetByOpportunityIdAsync.
    /// </summary>
    public async Task<ActivityResponse> CreateForPersonAsync(
        Guid personId, CreateActivityRequest request, int salesPersonId, int organizationId)
    {
        var person = await _context.Persons
            .FirstOrDefaultAsync(p => p.Id == personId && p.OrganizationId == organizationId);
        if (person == null)
            throw new InvalidOperationException("Contact not found.");

        if (!person.IsActive)
            throw new InvalidOperationException(
                "This contact is inactive. Activities can no longer be added to it.");

        // Deliberately NOT written to OpportunityHistory — that table's
        // OpportunityId is a non-null FK, and there is no deal here.
        var activity = await BuildAndSaveAsync(
            request, salesPersonId, organizationId,
            opportunityId: null, personId: personId);

        return MapToResponse(activity);
    }

    /// <summary>
    /// Shared write path for both entry points: resolves + validates the
    /// ActivityType against the org catalog, keeps the legacy Type string in
    /// sync, and persists.
    /// </summary>
    private async Task<Activity> BuildAndSaveAsync(
        CreateActivityRequest request,
        int salesPersonId,
        int organizationId,
        Guid? opportunityId,
        Guid? personId)
    {
        // Resolve ActivityType — either by id (preferred) or by legacy Type string.
        ActivityType? activityType = null;
        if (request.ActivityTypeId.HasValue)
        {
            activityType = await _activityTypeRepo.GetByIdAsync(request.ActivityTypeId.Value, organizationId);
            if (activityType == null)
                throw new InvalidOperationException("Activity type not found for this organization.");
            if (!activityType.IsActive)
                throw new InvalidOperationException("Activity type is disabled.");
        }
        else if (!string.IsNullOrWhiteSpace(request.Type))
        {
            // Legacy path: try to map free-text Type to a seeded ActivityType for this org.
            activityType = await _activityTypeRepo.GetByNameAsync(request.Type.Trim(), organizationId);
        }
        else
        {
            throw new InvalidOperationException("Either ActivityTypeId or Type must be provided.");
        }

        // Derive the final string Type for backward compat (legacy Type column stays in sync).
        var resolvedTypeName = activityType?.Name ?? request.Type?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(resolvedTypeName))
            throw new InvalidOperationException("Activity type could not be resolved.");

        var subject = string.IsNullOrWhiteSpace(request.Subject) ? null : request.Subject.Trim();

        var activity = new Activity
        {
            SalesPersonId = salesPersonId,
            OrganizationId = organizationId,
            OpportunityId = opportunityId,
            PersonId = personId,
            ActivityTypeId = activityType?.Id,
            Type = resolvedTypeName.Length > 20 ? resolvedTypeName.Substring(0, 20) : resolvedTypeName,
            Subject = subject,
            Timestamp = DateTime.UtcNow,
            Location = request.Location
        };

        await _activityRepo.CreateAsync(activity);
        if (activityType != null) activity.ActivityType = activityType;
        return activity;
    }

    public async Task<PagedResponse<ActivityResponse>?> GetByOpportunityIdAsync(
        Guid opportunityId, int organizationId, int page, int pageSize, int? salesPersonId = null)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(opportunityId, organizationId);
        if (opportunity == null) return null;

        // Passing the deal's PersonId pulls in the contact's pre-deal history.
        var (items, totalCount) = await _activityRepo.GetByOpportunityIdAsync(
            opportunityId, organizationId, opportunity.PersonId, page, pageSize, salesPersonId);

        return new PagedResponse<ActivityResponse>
        {
            Items = items.Select(MapToResponse).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<PagedResponse<ActivityResponse>?> GetByPersonIdAsync(
        Guid personId, int organizationId, int page, int pageSize, int? salesPersonId = null)
    {
        var exists = await _context.Persons
            .AnyAsync(p => p.Id == personId && p.OrganizationId == organizationId);
        if (!exists) return null;

        var (items, totalCount) = await _activityRepo.GetByPersonIdAsync(
            personId, organizationId, page, pageSize, salesPersonId);

        return new PagedResponse<ActivityResponse>
        {
            Items = items.Select(MapToResponse).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<ActivitySummaryResponse> GetSummaryAsync(
        int organizationId, DateTime? from, DateTime? to)
    {
        // Aggregate counts dynamically per ActivityType for the org. Falls back
        // to the legacy Type string when an activity row hasn't been linked.
        var counts = await _activityRepo.GetTypeCountsForOrganizationAsync(organizationId, from, to);

        var call    = counts.TryGetValue("Call", out var c)    ? c : 0;
        var message = counts.TryGetValue("Message", out var m) ? m : 0;
        var meeting = counts.TryGetValue("Meeting", out var g) ? g : 0;

        return new ActivitySummaryResponse
        {
            CallCount = call,
            MessageCount = message,
            MeetingCount = meeting,
            TotalActivities = counts.Values.Sum(),
            ByType = counts.Select(kv => new ActivityTypeCount
            {
                Type = kv.Key,
                Count = kv.Value,
            }).ToList(),
        };
    }

    public async Task<ActivityAttachmentResponse> AttachFileAsync(
        Guid opportunityId,
        int activityId,
        Stream content,
        string fileName,
        string contentType,
        long fileSize,
        int uploadedBy,
        int organizationId,
        CancellationToken cancellationToken = default)
    {
        // Validate the opportunity belongs to the org and the activity belongs
        // to the opportunity. This is the tenant-isolation seam for uploads.
        var opportunity = await _opportunityRepo.GetByIdAsync(opportunityId, organizationId);
        if (opportunity == null)
            throw new InvalidOperationException("Opportunity not found.");

        var activity = await _activityRepo.GetByIdAsync(activityId);
        if (activity == null || activity.OpportunityId != opportunityId)
            throw new InvalidOperationException("Activity not found for this opportunity.");

        return await StoreAttachmentAsync(
            activity, content, fileName, contentType, fileSize, uploadedBy, organizationId, cancellationToken);
    }

    public async Task<ActivityAttachmentResponse> AttachFileToActivityAsync(
        int activityId,
        Stream content,
        string fileName,
        string contentType,
        long fileSize,
        int uploadedBy,
        int organizationId,
        CancellationToken cancellationToken = default)
    {
        // Tenant seam for activities reached without a deal: Activity carries
        // its own OrganizationId now, so it is checked directly.
        var activity = await _activityRepo.GetByIdAsync(activityId);
        if (activity == null || activity.OrganizationId != organizationId)
            throw new InvalidOperationException("Activity not found.");

        return await StoreAttachmentAsync(
            activity, content, fileName, contentType, fileSize, uploadedBy, organizationId, cancellationToken);
    }

    private async Task<ActivityAttachmentResponse> StoreAttachmentAsync(
        Activity activity,
        Stream content,
        string fileName,
        string contentType,
        long fileSize,
        int uploadedBy,
        int organizationId,
        CancellationToken cancellationToken)
    {
        var activityId = activity.Id;

        if (content == null) throw new InvalidOperationException("File content is required.");
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "upload";

        // Sanitize filename and build a unique storage path inside the
        // configured bucket. Files are organised as
        // {bucket}/{organizationId}/{activityId}/{guid}-{filename}
        // so debugging in the Supabase UI is straightforward.
        var safeName = SanitizeFileName(fileName);
        var objectKey = $"{organizationId}/{activityId}/{Guid.NewGuid():N}-{safeName}";

        await using var ms = new MemoryStream();
        await content.CopyToAsync(ms, cancellationToken);
        var bytes = ms.ToArray();

        var url = await _storage.UploadAsync(objectKey, bytes, contentType, cancellationToken);

        var attachment = await _activityRepo.AddAttachmentAsync(new ActivityAttachment
        {
            ActivityId = activityId,
            FileName = fileName.Length > 255 ? fileName.Substring(0, 255) : fileName,
            FileUrl = url.Length > 1000 ? url.Substring(0, 1000) : url,
            FileType = string.IsNullOrWhiteSpace(contentType) ? null : contentType,
            FileSize = fileSize > 0 ? fileSize : bytes.LongLength,
            UploadedAt = DateTime.UtcNow,
            UploadedBy = uploadedBy,
        });

        return MapToAttachmentResponse(attachment);
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        // Collapse whitespace to underscores so the URL stays clean.
        return System.Text.RegularExpressions.Regex.Replace(cleaned, @"\s+", "_");
    }

    private static ActivityAttachmentResponse MapToAttachmentResponse(ActivityAttachment a)
    {
        return new ActivityAttachmentResponse
        {
            Id = a.Id,
            ActivityId = a.ActivityId,
            FileName = a.FileName,
            FileUrl = a.FileUrl,
            FileType = a.FileType,
            FileSize = a.FileSize,
            UploadedAt = a.UploadedAt,
            UploadedBy = a.UploadedBy,
        };
    }

    private static ActivityResponse MapToResponse(Activity activity)
    {
        return new ActivityResponse
        {
            Id = activity.Id,
            SalesPersonId = activity.SalesPersonId,
            Type = activity.Type,
            ActivityTypeId = activity.ActivityTypeId,
            ActivityTypeName = activity.ActivityType?.Name,
            ActivityTypeCategory = activity.ActivityType?.Category,
            Subject = activity.Subject,
            Timestamp = activity.Timestamp,
            OpportunityId = activity.OpportunityId,
            PersonId = activity.PersonId,
            // A deal-less row reaching a deal timeline can only have arrived
            // there through the contact union.
            IsFromContact = activity.OpportunityId == null,
            Location = activity.Location,
            Attachments = activity.Attachments?
                .OrderBy(at => at.UploadedAt)
                .Select(MapToAttachmentResponse)
                .ToList() ?? new List<ActivityAttachmentResponse>(),
        };
    }
}
