using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.ActivityKpis;
using MobileCRM.Models;

namespace MobileCRM.Services;

public class ActivityKpiService : IActivityKpiService
{
    // Legacy fallback when an org has not yet been seeded with any ActivityTypes
    // (defensive — startup seeding should always populate these).
    private static readonly HashSet<string> LegacyDefaultTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "Call", "Message", "Meeting"
    };

    // KPI reporting "calendar months" boundary at 00:00 Asia/Manila (UTC+8).
    // The DB stores Activity.Timestamp as UTC; we convert Manila-local month
    // bounds to UTC for query comparisons.
    private static readonly TimeZoneInfo ManilaTz = ResolveManilaTz();

    private static TimeZoneInfo ResolveManilaTz()
    {
        foreach (var id in new[] { "Asia/Manila", "Singapore Standard Time", "Taipei Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* try next */ }
        }
        // Last-resort fixed offset — Philippines has no DST so +08:00 is stable.
        return TimeZoneInfo.CreateCustomTimeZone("PHT", TimeSpan.FromHours(8), "PHT", "PHT");
    }

    /// <summary>
    /// Treats <paramref name="manilaLocal"/> as wall-clock time in Asia/Manila
    /// (00:00 = midnight Manila) and returns the equivalent instant in UTC,
    /// with Kind=Utc so Npgsql accepts it against `timestamp with time zone`.
    /// </summary>
    private static DateTime ManilaToUtc(DateTime manilaLocal)
    {
        var unspec = DateTime.SpecifyKind(manilaLocal, DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(unspec, ManilaTz);
    }

    /// <summary>
    /// Resolves a from/to filter (both optional) into an inclusive-start /
    /// exclusive-end UTC window aligned to Manila midnight. If neither bound
    /// is supplied, defaults to the current Manila calendar month.
    /// </summary>
    private static (DateTime fromUtc, DateTime toUtcExclusive) ResolveManilaMonthWindow(DateTime? from, DateTime? to)
    {
        var nowManila = TimeZoneInfo.ConvertTime(DateTime.UtcNow, ManilaTz);

        DateTime fromManila;
        if (from.HasValue)
        {
            // Honor whatever date the caller sent (treated as a Manila-local day).
            fromManila = from.Value.Date;
        }
        else
        {
            // Default = first day of current Manila month at 00:00.
            fromManila = new DateTime(nowManila.Year, nowManila.Month, 1);
        }

        DateTime toManilaExclusive;
        if (to.HasValue)
        {
            // Caller "to" is treated as inclusive end-of-day; bump to next-day 00:00.
            toManilaExclusive = to.Value.Date.AddDays(1);
        }
        else
        {
            // Default = first day of the month AFTER `fromManila`.
            toManilaExclusive = new DateTime(fromManila.Year, fromManila.Month, 1).AddMonths(1);
        }

        return (ManilaToUtc(fromManila), ManilaToUtc(toManilaExclusive));
    }

    private readonly AppDbContext _db;

    public ActivityKpiService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<ActivityKpiResponse> CreateAsync(CreateActivityKpiRequest request, int assignedByUserId, int organizationId)
    {
        var (typeName, typeId) = await ResolveTypeAsync(request.ActivityType, organizationId);

        // Sales user must be a member of this organization
        var isMember = await _db.OrganizationMembers
            .AnyAsync(m => m.OrganizationId == organizationId && m.UserId == request.SalesUserId);
        if (!isMember)
            throw new InvalidOperationException("Sales user is not a member of this organization.");

        var kpi = new ActivityKpi
        {
            ActivityTypeName = typeName,
            ActivityTypeId = typeId,
            TargetActivityCount = request.TargetActivityCount,
            SalesUserId = request.SalesUserId,
            OrganizationId = organizationId,
            AssignedByUserId = assignedByUserId,
            IsDisabled = false,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow,
        };

        _db.ActivityKpis.Add(kpi);
        await _db.SaveChangesAsync();

        return await BuildResponseAsync(kpi.Id);
    }

    public async Task<ActivityKpiResponse?> UpdateAsync(int id, UpdateActivityKpiRequest request, int organizationId)
    {
        var kpi = await _db.ActivityKpis
            .FirstOrDefaultAsync(k => k.Id == id && k.OrganizationId == organizationId);
        if (kpi == null) return null;

        kpi.TargetActivityCount = request.TargetActivityCount;
        kpi.IsDisabled = request.IsDisabled;
        kpi.UpdatedAtUtc = DateTime.UtcNow;

        await _db.SaveChangesAsync();
        return await BuildResponseAsync(kpi.Id);
    }

    public async Task<ActivityKpiResponse?> GetByIdAsync(int id, int organizationId)
    {
        var kpi = await _db.ActivityKpis
            .Include(k => k.ActivityType)
            .FirstOrDefaultAsync(k => k.Id == id && k.OrganizationId == organizationId);
        if (kpi == null) return null;
        return await BuildResponseAsync(kpi);
    }

    public async Task<List<ActivityKpiResponse>> GetAllAsync(int organizationId, int? salesUserId = null, bool includeDisabled = false)
    {
        // Hide rows whose owner is no longer a member of THIS org (kicked /
        // left). The KPI rows stay in the DB for audit, but they should not
        // appear in any management UI. Mirrors the GetReportAsync filter.
        var currentMemberIds = await _db.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId && !m.User.IsDisabled)
            .Select(m => m.UserId)
            .ToListAsync();

        var q = _db.ActivityKpis.AsQueryable()
            .Include(k => k.ActivityType)
            .Where(k => k.OrganizationId == organizationId
                && currentMemberIds.Contains(k.SalesUserId));

        if (!includeDisabled) q = q.Where(k => !k.IsDisabled);
        if (salesUserId.HasValue) q = q.Where(k => k.SalesUserId == salesUserId.Value);

        var list = await q.OrderByDescending(k => k.CreatedAtUtc).ToListAsync();
        var userIds = list.Select(k => k.SalesUserId)
            .Concat(list.Select(k => k.AssignedByUserId))
            .Distinct()
            .ToList();
        var users = await _db.Users.Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim());

        return list.Select(k => MapToResponse(k, users)).ToList();
    }

    public async Task<List<ActivityKpiResponse>> GetMineAsync(int salesUserId, int organizationId)
    {
        return await GetAllAsync(organizationId, salesUserId);
    }

    public async Task<KpiReportResponse> GetReportAsync(int organizationId, int? salesUserId, DateTime? from, DateTime? to)
    {
        // Resolve the activity-count window to a Manila-midnight calendar slice
        // (defaults to the current Manila month). Bounds are UTC for the DB.
        var (fromUtc, toUtcExclusive) = ResolveManilaMonthWindow(from, to);

        // Build the set of UserIds eligible to appear in the KPI report:
        //   - Must be a current member of THIS org (kicked/left users are
        //     hidden — their orphaned KPI rows stay in the DB for audit but
        //     never surface).
        //   - Excludes Admin (org owner) and Supervisor (observer-tier).
        //   - Excludes disabled accounts (account-disable spec).
        // CoAdmins are working sales staff and stay in.
        var eligibleUserIds = await _db.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId
                && m.Role != "Admin"
                && m.Role != "Supervisor"
                && !m.User.IsDisabled)
            .Select(m => m.UserId)
            .ToListAsync();

        var q = _db.ActivityKpis.AsQueryable()
            .Include(k => k.ActivityType)
            .Where(k => k.OrganizationId == organizationId
                && !k.IsDisabled
                && eligibleUserIds.Contains(k.SalesUserId));

        if (salesUserId.HasValue) q = q.Where(k => k.SalesUserId == salesUserId.Value);

        var kpis = await q.ToListAsync();
        if (kpis.Count == 0) return new KpiReportResponse();

        var userIds = kpis.Select(k => k.SalesUserId).Distinct().ToList();
        var userNames = await _db.Users.Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim());

        // Display name = current ActivityType.Name if linked, else the legacy string.
        // Renaming an ActivityType propagates here automatically because we read .Name live.
        string DisplayName(ActivityKpi k) => k.ActivityType?.Name ?? k.ActivityTypeName;

        var kpiTypeIds = kpis.Where(k => k.ActivityTypeId.HasValue)
            .Select(k => k.ActivityTypeId!.Value).Distinct().ToList();
        var kpiTypeNames = kpis.Select(k => DisplayName(k).ToLower()).Distinct().ToList();

        // Match an activity to a KPI row by FK (preferred — survives renames) OR by
        // the legacy lowercase name (covers historical activities not yet linked).
        // Window is half-open [fromUtc, toUtcExclusive) so a Manila day at the
        // month boundary is counted in exactly one month.
        //
        // The OrganizationId filter is load-bearing: without it a user who is a
        // member of two orgs had activities logged in org B counted toward their
        // KPI in org A. That was previously unfixable here (Activity had no
        // tenant key of its own); it does now.
        //
        // Note there is deliberately NO join to Opportunity — attainment keys off
        // the rep, the type and the window, which is why contact-level activities
        // with a NULL DealId are credited automatically.
        var activities = await (
            from a in _db.Activities
            join at in _db.ActivityTypes on a.ActivityTypeId equals at.Id into atGroup
            from at in atGroup.DefaultIfEmpty()
            where a.OrganizationId == organizationId
                  && userIds.Contains(a.SalesPersonId)
                  && a.Timestamp >= fromUtc
                  && a.Timestamp < toUtcExclusive
            let actName = at != null ? at.Name : a.Type
            where (a.ActivityTypeId.HasValue && kpiTypeIds.Contains(a.ActivityTypeId.Value))
                  || kpiTypeNames.Contains(actName.ToLower())
            select new { a.SalesPersonId, a.ActivityTypeId, ActName = actName, a.Timestamp }
        ).ToListAsync();

        var rows = new List<KpiReportRow>(kpis.Count);
        foreach (var k in kpis)
        {
            var displayName = DisplayName(k);
            var actual = activities.Count(a =>
                a.SalesPersonId == k.SalesUserId
                && (
                    (k.ActivityTypeId.HasValue && a.ActivityTypeId == k.ActivityTypeId)
                    || string.Equals(a.ActName, displayName, StringComparison.OrdinalIgnoreCase)
                ));

            var variance = actual - k.TargetActivityCount;
            var variancePct = k.TargetActivityCount == 0 ? 0 : (variance * 100.0) / k.TargetActivityCount;
            var attainmentPct = k.TargetActivityCount == 0 ? 0 : (actual * 100.0) / k.TargetActivityCount;

            rows.Add(new KpiReportRow
            {
                KpiId = k.Id,
                SalesUserId = k.SalesUserId,
                SalesUserName = userNames.TryGetValue(k.SalesUserId, out var n) ? n : $"User #{k.SalesUserId}",
                ActivityType = displayName,
                Target = k.TargetActivityCount,
                Actual = actual,
                Variance = variance,
                VariancePercent = Math.Round(variancePct, 2),
                AttainmentPercent = Math.Round(attainmentPct, 2),
            });
        }

        var windowStartManila = TimeZoneInfo.ConvertTime(fromUtc, ManilaTz);

        return new KpiReportResponse
        {
            Rows = rows.OrderBy(r => r.SalesUserName).ThenBy(r => r.ActivityType).ToList(),
            TotalTarget = rows.Sum(r => r.Target),
            TotalActual = rows.Sum(r => r.Actual),
            TotalVariance = rows.Sum(r => r.Variance),
            WindowStartUtc = fromUtc,
            WindowEndUtc = toUtcExclusive,
            WindowYear = windowStartManila.Year,
            WindowMonth = windowStartManila.Month,
        };
    }

    public async Task<ContactActivityReportResponse> GetContactActivityReportAsync(int organizationId, DateTime? from, DateTime? to)
    {
        // Activity ↔ Person is now direct: PersonId is denormalized onto the
        // activity (stamped from the deal for deal activities, set outright for
        // contact-level ones), so this no longer joins through Opportunity —
        // which would have dropped every deal-less contact activity.
        // Normalize the date window to Manila-midnight bounds in UTC; Npgsql 6+
        // refuses to bind a Kind=Unspecified DateTime to a timestamptz column,
        // and the frontend sends bare 'yyyy-MM-dd' Manila-local dates.
        var (fromUtc, toUtcExclusive) = ResolveManilaMonthWindow(from, to);

        // We resolve the dynamic type *name* in a second query rather than via a
        // LEFT JOIN + `let` in LINQ — keeps the query translatable and sidesteps
        // an EF Core 6 / Npgsql edge case with nullable left joins.
        var baseQuery = from a in _db.Activities
                        where a.OrganizationId == organizationId
                              && a.PersonId != null
                              && a.Timestamp >= fromUtc
                              && a.Timestamp < toUtcExclusive
                        select new
                        {
                            PersonId = a.PersonId!.Value,
                            a.OpportunityId,
                            a.Timestamp,
                            LegacyType = a.Type,
                            a.ActivityTypeId,
                        };

        var rawRows = await baseQuery.ToListAsync();
        if (rawRows.Count == 0) return new ContactActivityReportResponse();

        var typeIds = rawRows
            .Where(r => r.ActivityTypeId.HasValue)
            .Select(r => r.ActivityTypeId!.Value)
            .Distinct()
            .ToList();

        var typeNameById = typeIds.Count > 0
            ? await _db.ActivityTypes
                .Where(t => typeIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Name)
            : new Dictionary<int, string>();

        var records = rawRows
            .Select(r => new
            {
                Type = r.ActivityTypeId.HasValue && typeNameById.TryGetValue(r.ActivityTypeId.Value, out var n)
                    ? n
                    : r.LegacyType,
                r.Timestamp,
                r.OpportunityId,
                r.PersonId,
            })
            .ToList();

        var personIds = records.Select(r => r.PersonId).Distinct().ToList();
        var persons = await _db.Persons
            .Where(p => personIds.Contains(p.Id) && p.OrganizationId == organizationId)
            .Select(p => new { p.Id, p.FirstName, p.LastName, p.CompanyName })
            .ToListAsync();

        var personMap = persons.ToDictionary(p => p.Id);

        var rows = records
            .GroupBy(r => r.PersonId)
            .Where(g => personMap.ContainsKey(g.Key))
            .Select(g =>
            {
                var p = personMap[g.Key];
                var byType = g
                    .Where(x => !string.IsNullOrWhiteSpace(x.Type))
                    .GroupBy(x => x.Type, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(grp => grp.Key, grp => grp.Count(), StringComparer.OrdinalIgnoreCase);

                return new ContactActivityReportRow
                {
                    PersonId = g.Key,
                    PersonName = (p.FirstName + " " + p.LastName).Trim(),
                    CompanyName = p.CompanyName,
                    // Deal-less (contact-level) activities must not inflate this —
                    // a NULL OpportunityId would otherwise count as a distinct deal.
                    OpportunityCount = g.Where(x => x.OpportunityId != null)
                                        .Select(x => x.OpportunityId!.Value)
                                        .Distinct().Count(),
                    TotalActivities = g.Count(),
                    CallCount = byType.TryGetValue("Call", out var c) ? c : 0,
                    MessageCount = byType.TryGetValue("Message", out var m) ? m : 0,
                    MeetingCount = byType.TryGetValue("Meeting", out var mt) ? mt : 0,
                    CountsByType = byType,
                    LastActivityAtUtc = g.Max(x => x.Timestamp),
                };
            })
            .OrderByDescending(r => r.TotalActivities)
            .ThenBy(r => r.PersonName)
            .ToList();

        var distinctTypes = records
            .Select(r => r.Type)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new ContactActivityReportResponse
        {
            Rows = rows,
            TotalContacts = rows.Count,
            TotalActivities = rows.Sum(r => r.TotalActivities),
            ActivityTypeNames = distinctTypes!,
        };
    }

    private async Task<ActivityKpiResponse> BuildResponseAsync(int kpiId)
    {
        var kpi = await _db.ActivityKpis
            .Include(k => k.ActivityType)
            .FirstAsync(k => k.Id == kpiId);
        return await BuildResponseAsync(kpi);
    }

    private async Task<ActivityKpiResponse> BuildResponseAsync(ActivityKpi kpi)
    {
        var ids = new[] { kpi.SalesUserId, kpi.AssignedByUserId };
        var users = await _db.Users.Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => (u.FirstName + " " + u.LastName).Trim());
        return MapToResponse(kpi, users);
    }

    private static ActivityKpiResponse MapToResponse(ActivityKpi k, Dictionary<int, string> users) => new()
    {
        Id = k.Id,
        // Prefer the live name from the linked ActivityType so renames propagate
        // immediately. Falls back to the legacy stored string for unlinked rows.
        ActivityType = k.ActivityType?.Name ?? k.ActivityTypeName,
        ActivityTypeId = k.ActivityTypeId,
        TargetActivityCount = k.TargetActivityCount,
        SalesUserId = k.SalesUserId,
        SalesUserName = users.TryGetValue(k.SalesUserId, out var sn) ? sn : null,
        OrganizationId = k.OrganizationId,
        AssignedByUserId = k.AssignedByUserId,
        AssignedByUserName = users.TryGetValue(k.AssignedByUserId, out var an) ? an : null,
        IsDisabled = k.IsDisabled,
        CreatedAtUtc = k.CreatedAtUtc,
        UpdatedAtUtc = k.UpdatedAtUtc,
    };

    /// <summary>
    /// Resolves the requested ActivityType against the org's catalog and returns
    /// both the canonical name and the matching ActivityType.Id (when found).
    /// Falls back to the legacy hardcoded set only if the org has no
    /// ActivityTypes configured at all.
    /// </summary>
    private async Task<(string Name, int? Id)> ResolveTypeAsync(string raw, int organizationId)
    {
        var trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
            throw new InvalidOperationException("ActivityType is required.");

        var orgTypes = await _db.ActivityTypes
            .Where(t => t.OrganizationId == organizationId && t.IsActive)
            .Select(t => new { t.Id, t.Name })
            .ToListAsync();

        if (orgTypes.Count == 0)
        {
            // Defensive fallback only — startup seeding should make this unreachable.
            if (!LegacyDefaultTypes.Contains(trimmed))
                throw new InvalidOperationException("ActivityType must be one of: Call, Message, Meeting.");
            var name = LegacyDefaultTypes.First(t => string.Equals(t, trimmed, StringComparison.OrdinalIgnoreCase));
            return (name, null);
        }

        var match = orgTypes.FirstOrDefault(t => string.Equals(t.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (match == null)
            throw new InvalidOperationException(
                $"ActivityType '{trimmed}' is not configured for this organization. Allowed: {string.Join(", ", orgTypes.Select(t => t.Name))}.");

        return (match.Name, match.Id);
    }
}
