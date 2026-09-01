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

    /// <summary>
    /// Activities shown on a deal = the deal's own activities UNION the
    /// contact's pre-deal activities (those with no deal of their own).
    /// This is how a contact's history "syncs" to a deal created later: it is
    /// a read-time union, not a re-parenting write, so the same pre-deal
    /// history correctly appears on every deal for that contact and no row is
    /// ever counted twice in an aggregate.
    /// </summary>
    public async Task<(List<Activity> Items, int TotalCount)> GetByOpportunityIdAsync(
        Guid opportunityId, int organizationId, Guid? personId, int page, int pageSize, int? salesPersonId = null)
    {
        var query = _context.Activities
            .Where(a => a.OrganizationId == organizationId)
            .Where(a => a.OpportunityId == opportunityId
                || (personId != null && a.OpportunityId == null && a.PersonId == personId));

        // Scope to a single rep when requested. Used by the team-performance
        // modal so a reassigned deal only surfaces activities the *current*
        // owner logged, not the deal's full cross-rep history.
        if (salesPersonId.HasValue)
            query = query.Where(a => a.SalesPersonId == salesPersonId.Value);

        return await PageAsync(query, page, pageSize);
    }

    /// <summary>
    /// A contact's full timeline — pre-deal activities plus everything logged
    /// against any of that contact's deals (deal activities carry PersonId,
    /// stamped at write time).
    /// </summary>
    public async Task<(List<Activity> Items, int TotalCount)> GetByPersonIdAsync(
        Guid personId, int organizationId, int page, int pageSize, int? salesPersonId = null)
    {
        var query = _context.Activities
            .Where(a => a.OrganizationId == organizationId && a.PersonId == personId);

        if (salesPersonId.HasValue)
            query = query.Where(a => a.SalesPersonId == salesPersonId.Value);

        return await PageAsync(query, page, pageSize);
    }

    /// <summary>
    /// Real SQL OFFSET/LIMIT. (The previous in-memory paging here carried a
    /// comment about SQL Server 2008 not supporting OFFSET...FETCH — this
    /// project has been on PostgreSQL for a long time, and the deal view now
    /// unions in the contact's history, so materializing everything is worse.)
    /// </summary>
    private static async Task<(List<Activity> Items, int TotalCount)> PageAsync(
        IQueryable<Activity> query, int page, int pageSize)
    {
        var totalCount = await query.CountAsync();

        var items = await query
            .Include(a => a.ActivityType)
            .Include(a => a.Attachments)
            .OrderByDescending(a => a.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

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
    ///   WHERE a.OrganizationId = @orgId
    ///     AND (@from IS NULL OR a.Timestamp >= @from)
    ///     AND (@to   IS NULL OR a.Timestamp &lt;  @to)
    ///   GROUP BY a.Type
    /// Filters on Activity.OrganizationId directly — this used to INNER JOIN
    /// Opportunities for the tenant key, which would silently drop every
    /// contact-level (deal-less) activity. Scales with the
    /// (OrganizationId, Timestamp) index.
    /// </summary>
    public async Task<Dictionary<string, int>> GetTypeCountsForOrganizationAsync(
        int organizationId, DateTime? from, DateTime? to)
    {
        // Prefer the ActivityType.Name when the row is linked; fall back to the
        // legacy Activity.Type string. This keeps historical rows counted while
        // future rows are dynamic per organization-defined type.
        var query =
            from a in _context.Activities
            join at in _context.ActivityTypes on a.ActivityTypeId equals at.Id into atGroup
            from at in atGroup.DefaultIfEmpty()
            where a.OrganizationId == organizationId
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
