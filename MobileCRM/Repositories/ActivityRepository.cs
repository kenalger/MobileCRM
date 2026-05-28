using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class ActivityRepository : IActivityRepository
{
    private readonly AppDbContext _context;

    public ActivityRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Activity> CreateAsync(Activity activity)
    {
        _context.Activities.Add(activity);
        await _context.SaveChangesAsync();
        return activity;
    }

    public async Task<(List<Activity> Items, int TotalCount)> GetByOpportunityIdAsync(
        Guid opportunityId, int page, int pageSize)
    {
        var query = _context.Activities
            .Where(a => a.OpportunityId == opportunityId);

        var totalCount = await query.CountAsync();

        // Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
        var ordered = await query
            .Include(a => a.ActivityType)
            .Include(a => a.Attachments)
            .OrderByDescending(a => a.Timestamp)
            .ToListAsync();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }

    public async Task<Activity?> GetByIdAsync(int id)
    {
        return await _context.Activities
            .Include(a => a.ActivityType)
            .Include(a => a.Attachments)
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<ActivityAttachment> AddAttachmentAsync(ActivityAttachment attachment)
    {
        _context.ActivityAttachments.Add(attachment);
        await _context.SaveChangesAsync();
        return attachment;
    }

    /// <summary>
    /// Runs a single SQL query:
    ///   SELECT a.Type, COUNT(*)
    ///   FROM Activities a
    ///   INNER JOIN Opportunities o ON a.OpportunityId = o.Id
    ///   WHERE o.OrganizationId = @orgId
    ///     AND (@from IS NULL OR a.Timestamp >= @from)
    ///     AND (@to   IS NULL OR a.Timestamp &lt;  @to)
    ///   GROUP BY a.Type
    /// Scales with the existing Activities.OpportunityId + Opportunities.OrganizationId indexes.
    /// </summary>
    public async Task<Dictionary<string, int>> GetTypeCountsForOrganizationAsync(
        int organizationId, DateTime? from, DateTime? to)
    {
        // Prefer the ActivityType.Name when the row is linked; fall back to the
        // legacy Activity.Type string. This keeps historical rows counted while
        // future rows are dynamic per organization-defined type.
        var query =
            from a in _context.Activities
            join o in _context.Opportunities on a.OpportunityId equals o.Id
            join at in _context.ActivityTypes on a.ActivityTypeId equals at.Id into atGroup
            from at in atGroup.DefaultIfEmpty()
            where o.OrganizationId == organizationId
            select new { TypeName = at != null ? at.Name : a.Type, a.Timestamp };

        if (from.HasValue) query = query.Where(x => x.Timestamp >= from.Value);
        if (to.HasValue)   query = query.Where(x => x.Timestamp <  to.Value);

        var grouped = await query
            .GroupBy(x => x.TypeName)
            .Select(g => new { Type = g.Key, Count = g.Count() })
            .ToListAsync();

        return grouped
            .Where(x => !string.IsNullOrWhiteSpace(x.Type))
            .ToDictionary(x => x.Type!, x => x.Count);
    }
}
