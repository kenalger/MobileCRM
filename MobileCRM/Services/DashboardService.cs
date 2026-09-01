using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Dashboard;
using MobileCRM.DTOs.Opportunities;
using MobileCRM.DTOs.People;

namespace MobileCRM.Services;

public class DashboardService : IDashboardService
{
    private readonly AppDbContext _db;

    public DashboardService(AppDbContext db)
    {
        _db = db;
    }

    public async Task<DashboardSummaryResponse> GetSummaryAsync(int organizationId, int userId)
    {
        var now = DateTime.UtcNow;
        var thirtyDaysAgo = now.AddDays(-30);
        var sixtyDaysAgo = now.AddDays(-60);

        var peopleCount = await _db.Persons
            .CountAsync(p => p.OrganizationId == organizationId && p.OwnerUserId == userId && p.IsActive);

        var peopleRecent = await _db.Persons
            .CountAsync(p => p.OrganizationId == organizationId && p.OwnerUserId == userId && p.IsActive
                && p.CreatedAtUtc > thirtyDaysAgo);

        var peoplePrevPeriod = await _db.Persons
            .CountAsync(p => p.OrganizationId == organizationId && p.OwnerUserId == userId && p.IsActive
                && p.CreatedAtUtc > sixtyDaysAgo && p.CreatedAtUtc <= thirtyDaysAgo);

        var opportunitiesCount = await _db.Opportunities
            .CountAsync(d => d.OrganizationId == organizationId && d.OwnerUserId == userId);

        var opportunitiesRecent = await _db.Opportunities
            .CountAsync(d => d.OrganizationId == organizationId && d.OwnerUserId == userId
                && d.CreatedAtUtc > thirtyDaysAgo);

        var opportunitiesPrevPeriod = await _db.Opportunities
            .CountAsync(d => d.OrganizationId == organizationId && d.OwnerUserId == userId
                && d.CreatedAtUtc > sixtyDaysAgo && d.CreatedAtUtc <= thirtyDaysAgo);

        var activeOpportunitiesAmount = await _db.Opportunities
            .Where(d => d.OrganizationId == organizationId && d.OwnerUserId == userId && d.Status == "Open")
            .SumAsync(d => d.Amount);

        return new DashboardSummaryResponse
        {
            PeopleCount = peopleCount,
            PeopleChange = peopleRecent - peoplePrevPeriod,
            OpportunitiesCount = opportunitiesCount,
            OpportunitiesChange = opportunitiesRecent - opportunitiesPrevPeriod,
            ActiveOpportunitiesAmount = activeOpportunitiesAmount
        };
    }

    public async Task<List<ActivityItemResponse>> GetRecentActivityAsync(int organizationId, int userId, int limit)
    {
        var activities = new List<ActivityItemResponse>();

        // Recent people created
        var recentPeople = await _db.Persons
            .Where(p => p.OrganizationId == organizationId && p.OwnerUserId == userId)
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(limit)
            .Select(p => new ActivityItemResponse
            {
                Id = $"person-{p.Id}",
                Type = "person_created",
                Title = $"{p.FirstName} {p.LastName} added",
                Description = p.CompanyName != null ? $"From {p.CompanyName}" : null,
                ActorName = p.OwnerUser.FirstName + " " + p.OwnerUser.LastName,
                ActorInitials = p.OwnerUser.FirstName.Substring(0, 1) + p.OwnerUser.LastName.Substring(0, 1),
                CreatedAtUtc = p.CreatedAtUtc
            })
            .ToListAsync();

        activities.AddRange(recentPeople);

        // Recent opportunities created/updated
        var recentOpportunities = await _db.Opportunities
            .Where(d => d.OrganizationId == organizationId && d.OwnerUserId == userId)
            .OrderByDescending(d => d.UpdatedAtUtc)
            .Take(limit)
            .Select(d => new ActivityItemResponse
            {
                Id = $"opportunity-{d.Id}",
                Type = d.Status == "Won" ? "opportunity_won"
                     : d.Status == "Lost" ? "opportunity_lost"
                     : d.CreatedAtUtc == d.UpdatedAtUtc ? "opportunity_created"
                     : "opportunity_updated",
                Title = d.Status == "Won" ? $"Opportunity \"{d.Name}\" won"
                      : d.Status == "Lost" ? $"Opportunity \"{d.Name}\" lost"
                      : d.CreatedAtUtc == d.UpdatedAtUtc ? $"Opportunity \"{d.Name}\" created"
                      : $"Opportunity \"{d.Name}\" updated",
                Description = $"{d.Amount:C0} - {d.Item}",
                ActorName = d.OwnerUser.FirstName + " " + d.OwnerUser.LastName,
                ActorInitials = d.OwnerUser.FirstName.Substring(0, 1) + d.OwnerUser.LastName.Substring(0, 1),
                CreatedAtUtc = d.UpdatedAtUtc
            })
            .ToListAsync();

        activities.AddRange(recentOpportunities);

        return activities
            .OrderByDescending(a => a.CreatedAtUtc)
            .Take(limit)
            .ToList();
    }

    public async Task<InsightsResponse> GetInsightsAsync(int organizationId, DateTime? startDate = null, DateTime? endDate = null)
    {
        var now = DateTime.UtcNow;
        var thirtyDaysAgo = now.AddDays(-30);

        // Normalize endDate to end of day so the range is inclusive
        var endDateExclusive = endDate.HasValue ? endDate.Value.Date.AddDays(1) : (DateTime?)null;

        // Contacts
        var peopleQuery = _db.Persons.Where(p => p.OrganizationId == organizationId);
        if (startDate.HasValue) peopleQuery = peopleQuery.Where(p => p.CreatedAtUtc >= startDate.Value.Date);
        if (endDateExclusive.HasValue) peopleQuery = peopleQuery.Where(p => p.CreatedAtUtc < endDateExclusive.Value);

        var totalContacts = await peopleQuery.CountAsync();
        var activeContacts = await peopleQuery.CountAsync(p => p.IsActive);
        var newContactsLast30 = startDate.HasValue
            ? totalContacts
            : await peopleQuery.CountAsync(p => p.CreatedAtUtc > thirtyDaysAgo);

        // Prospects
        var oppsQuery = _db.Opportunities.Where(o => o.OrganizationId == organizationId);
        if (startDate.HasValue) oppsQuery = oppsQuery.Where(o => o.CreatedAtUtc >= startDate.Value.Date);
        if (endDateExclusive.HasValue) oppsQuery = oppsQuery.Where(o => o.CreatedAtUtc < endDateExclusive.Value);

        var totalProspects = await oppsQuery.CountAsync();

        var byStatus = await oppsQuery
            .GroupBy(o => o.Status)
            .Select(g => new StatusBreakdown
            {
                Status = g.Key,
                Count = g.Count(),
                TotalAmount = g.Sum(o => o.Amount)
            })
            .ToListAsync();

        var byRating = await oppsQuery
            .GroupBy(o => o.Rating)
            .Select(g => new RatingBreakdown
            {
                Rating = g.Key,
                Count = g.Count(),
                TotalAmount = g.Sum(o => o.Amount)
            })
            .ToListAsync();

        var totalPipeline = await oppsQuery.SumAsync(o => o.Amount);
        var wonValue = byStatus.FirstOrDefault(s => s.Status == "Won")?.TotalAmount ?? 0;
        var lostValue = byStatus.FirstOrDefault(s => s.Status == "Lost")?.TotalAmount ?? 0;
        var openValue = byStatus.FirstOrDefault(s => s.Status == "Open")?.TotalAmount ?? 0;

        // Include every active organization member in the leaderboard,
        // regardless of role. Disabled accounts remain hidden per the
        // account-disable spec.
        var totalMembers = await _db.OrganizationMembers
            .CountAsync(m => m.OrganizationId == organizationId
                && !m.User.IsDisabled);

        var members = await _db.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId
                && !m.User.IsDisabled)
            .Include(m => m.User)
            .ToListAsync();

        var memberUserIds = members.Select(m => m.UserId).ToList();

        // Unowned contacts (OwnerUserId == null) are excluded from the per-user
        // breakdown — they're not attributable to any single seller.
        var contactsByUser = await peopleQuery
            .Where(p => p.OwnerUserId.HasValue && memberUserIds.Contains(p.OwnerUserId.Value))
            .GroupBy(p => p.OwnerUserId!.Value)
            .Select(g => new { UserId = g.Key, Count = g.Count() })
            .ToListAsync();

        var prospectsByUser = await oppsQuery
            .Where(o => memberUserIds.Contains(o.OwnerUserId))
            .GroupBy(o => o.OwnerUserId)
            .Select(g => new
            {
                UserId = g.Key,
                Count = g.Count(),
                PipelineValue = g.Sum(o => o.Amount),
                WonValue = g.Where(o => o.Status == "Won").Sum(o => o.Amount),
                LostValue = g.Where(o => o.Status == "Lost").Sum(o => o.Amount)
            })
            .ToListAsync();

        var memberInsights = members.Select(m =>
        {
            var contacts = contactsByUser.FirstOrDefault(c => c.UserId == m.UserId);
            var prospects = prospectsByUser.FirstOrDefault(p => p.UserId == m.UserId);
            return new MemberInsight
            {
                UserId = m.UserId,
                FirstName = m.User.FirstName,
                LastName = m.User.LastName,
                Role = m.Role,
                ContactsCount = contacts?.Count ?? 0,
                ProspectsCount = prospects?.Count ?? 0,
                PipelineValue = prospects?.PipelineValue ?? 0,
                WonValue = prospects?.WonValue ?? 0,
                LostValue = prospects?.LostValue ?? 0
            };
        })
        .OrderByDescending(m => m.PipelineValue)
        .ToList();

        // ── Movement of Sales Representative — derived from OpportunityHistory ──
        var historyQuery = _db.OpportunityHistories.Where(h => h.OrganizationId == organizationId);
        if (startDate.HasValue) historyQuery = historyQuery.Where(h => h.CreatedAtUtc >= startDate.Value.Date);
        if (endDateExclusive.HasValue) historyQuery = historyQuery.Where(h => h.CreatedAtUtc < endDateExclusive.Value);

        var movementCount = await historyQuery.CountAsync();
        var stageMovements = await historyQuery.CountAsync(h => h.Type == "StageChanged");
        var activitiesLogged = await historyQuery.CountAsync(h => h.Type == "ActivityAdded");

        return new InsightsResponse
        {
            TotalContacts = totalContacts,
            ActiveContacts = activeContacts,
            InactiveContacts = totalContacts - activeContacts,
            NewContactsLast30Days = newContactsLast30,
            TotalProspects = totalProspects,
            ProspectsByStatus = byStatus,
            ProspectsByRating = byRating,
            TotalPipelineValue = totalPipeline,
            WonValue = wonValue,
            LostValue = lostValue,
            OpenValue = openValue,
            TotalMembers = totalMembers,
            MemberInsights = memberInsights,
            MovementOfSalesRepresentative = movementCount,
            StageMovements = stageMovements,
            ActivitiesLogged = activitiesLogged,
        };
    }

    public async Task<AdminLandingResponse> GetAdminLandingAsync(int organizationId)
    {
        // All bounds are computed as UTC DateTimes so Npgsql accepts them when
        // comparing against `timestamp with time zone` columns. PostgreSQL
        // model binding alone produces Kind=Unspecified, which Npgsql rejects.
        var now = DateTime.UtcNow;
        var ytdStart = DateTime.SpecifyKind(new DateTime(now.Year, 1, 1), DateTimeKind.Utc);
        var mtdStart = DateTime.SpecifyKind(new DateTime(now.Year, now.Month, 1), DateTimeKind.Utc);

        // YTD revenue — sum of Won amounts for deals created within the year.
        // Matches the existing /insights aggregation semantics (filter by
        // CreatedAtUtc, not by close date).
        var ytdRevenue = await _db.Opportunities
            .Where(o => o.OrganizationId == organizationId
                && o.Status == "Won"
                && o.CreatedAtUtc >= ytdStart)
            .SumAsync(o => (decimal?)o.Amount) ?? 0m;

        var mtdRevenue = await _db.Opportunities
            .Where(o => o.OrganizationId == organizationId
                && o.Status == "Won"
                && o.CreatedAtUtc >= mtdStart)
            .SumAsync(o => (decimal?)o.Amount) ?? 0m;

        // Total active deals — anything not yet closed Won/Lost. All-time.
        var totalActiveDeals = await _db.Opportunities
            .CountAsync(o => o.OrganizationId == organizationId
                && o.Status != "Won"
                && o.Status != "Lost");

        // Leaderboard candidates — every active org member, any role.
        // Disabled accounts are still hidden per the account-disable spec.
        var members = await _db.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId
                && !m.User.IsDisabled)
            .Include(m => m.User)
            .ToListAsync();

        if (members.Count == 0)
        {
            return new AdminLandingResponse
            {
                YtdRevenue = ytdRevenue,
                MtdRevenue = mtdRevenue,
                TotalActiveDeals = totalActiveDeals,
                TopMembers = new List<LeaderboardMember>(),
            };
        }

        var memberUserIds = members.Select(m => m.UserId).ToList();

        var memberAggs = await _db.Opportunities
            .Where(o => o.OrganizationId == organizationId
                && memberUserIds.Contains(o.OwnerUserId))
            .GroupBy(o => o.OwnerUserId)
            .Select(g => new
            {
                UserId = g.Key,
                Count = g.Count(),
                PipelineValue = g.Sum(o => o.Amount),
                WonValue = g.Where(o => o.Status == "Won").Sum(o => o.Amount),
            })
            .ToListAsync();

        var topMembers = members
            .Select(m =>
            {
                var agg = memberAggs.FirstOrDefault(a => a.UserId == m.UserId);
                return new LeaderboardMember
                {
                    UserId = m.UserId,
                    FirstName = m.User.FirstName,
                    LastName = m.User.LastName,
                    Role = m.Role,
                    WonValue = agg?.WonValue ?? 0m,
                    PipelineValue = agg?.PipelineValue ?? 0m,
                    ProspectsCount = agg?.Count ?? 0,
                };
            })
            .OrderByDescending(m => m.WonValue)
            .ThenByDescending(m => m.PipelineValue)
            .Take(10)
            .ToList();

        return new AdminLandingResponse
        {
            YtdRevenue = ytdRevenue,
            MtdRevenue = mtdRevenue,
            TotalActiveDeals = totalActiveDeals,
            TopMembers = topMembers,
        };
    }

    public async Task<MemberPerformanceResponse?> GetMemberPerformanceAsync(
        int organizationId, int userId, DateTime? startDate = null, DateTime? endDate = null)
    {
        // Verify the requested user is actually a member of this organization
        // before exposing any of their records. This is the tenant-isolation gate.
        var member = await _db.OrganizationMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId);
        if (member == null) return null;

        var endDateExclusive = endDate.HasValue ? endDate.Value.Date.AddDays(1) : (DateTime?)null;

        // ── Contacts owned by this user in this org ──
        var peopleQuery = _db.Persons
            .Where(p => p.OrganizationId == organizationId && p.OwnerUserId == userId);
        if (startDate.HasValue) peopleQuery = peopleQuery.Where(p => p.CreatedAtUtc >= startDate.Value.Date);
        if (endDateExclusive.HasValue) peopleQuery = peopleQuery.Where(p => p.CreatedAtUtc < endDateExclusive.Value);

        var contactsRaw = await peopleQuery
            .OrderByDescending(p => p.UpdatedAtUtc)
            .Select(p => new
            {
                p.Id,
                p.FirstName,
                p.LastName,
                p.CompanyName,
                p.IsActive,
                p.CreatedAtUtc,
                p.UpdatedAtUtc,
            })
            .ToListAsync();

        // ── Deals owned by this user in this org ──
        //
        // "Belongs to this rep" semantics: organization → current owner == userId
        // → AND the deal never arrived via reassignment/claim (no
        // ProspectReassignmentHistory row with ToUserId == userId).
        //
        // Why exclude reassigned-in deals: the modal is a *performance* view.
        // A deal handed to this rep (manual reassign or claim from the released
        // pool) was worked by someone else before — the metrics on that deal
        // (pipeline value, stage progression, etc.) belong to whoever moved it,
        // not the current owner. Keeping the simple `OwnerUserId == userId`
        // filter inflates a rep's numbers with inherited work, which is what
        // the user flagged ("some of this data doesn't belong to Jeo").
        //
        // Implementation note: ToUserId == userId catches both manual reassigns
        // AND claims of released deals (ClaimAsync writes a self-reassignment
        // row with the same shape).
        var reassignedInDealIds = _db.ProspectReassignmentHistories
            .Where(h => h.OrganizationId == organizationId && h.ToUserId == userId)
            .Select(h => h.OpportunityId);

        var oppsQuery = _db.Opportunities
            .Where(o => o.OrganizationId == organizationId
                && o.OwnerUserId == userId
                && !reassignedInDealIds.Contains(o.Id));
        if (startDate.HasValue) oppsQuery = oppsQuery.Where(o => o.CreatedAtUtc >= startDate.Value.Date);
        if (endDateExclusive.HasValue) oppsQuery = oppsQuery.Where(o => o.CreatedAtUtc < endDateExclusive.Value);

        var dealsRaw = await oppsQuery
            .Include(o => o.SalesStageNav)
            .Include(o => o.Person)
            .OrderByDescending(o => o.UpdatedAtUtc)
            .Select(o => new
            {
                o.Id,
                o.Name,
                PersonFirstName = o.Person != null ? o.Person.FirstName : null,
                PersonLastName = o.Person != null ? o.Person.LastName : null,
                PersonCompanyName = o.Person != null ? o.Person.CompanyName : null,
                o.PersonId,
                o.Amount,
                o.Status,
                o.Rating,
                StageName = o.SalesStageNav != null ? o.SalesStageNav.Name : null,
                o.SalesStageId,
                o.CreatedAtUtc,
                o.UpdatedAtUtc,
                o.CloseReason,
            })
            .ToListAsync();

        var dealIds = dealsRaw.Select(d => d.Id).ToList();

        // ── Activities across this user's deals (used for last-activity & interactions counts) ──
        // Scope to activities this rep personally logged. A deal can be reassigned
        // between sellers, in which case activities recorded by the previous owner
        // remain on the deal — they belong to the *deal's* history, not this rep's
        // performance, so they must be excluded from the rep's modal aggregates.
        //
        // Deal-less rows (OpportunityId == null) are the rep's contact-level
        // activities — logged against a contact that has no deal yet. They count
        // as interactions with that contact, so they are pulled in here too.
        var activityRows = await _db.Activities
            .Where(a => a.OrganizationId == organizationId
                && a.SalesPersonId == userId
                && (a.OpportunityId == null || dealIds.Contains(a.OpportunityId.Value)))
            .Select(a => new
            {
                a.Id,
                a.OpportunityId,
                a.PersonId,
                a.Timestamp,
                a.Type,
                a.Subject,
                a.Location,
                ActivityTypeName = a.ActivityType != null ? a.ActivityType.Name : null,
                ActivityTypeCategory = a.ActivityType != null ? a.ActivityType.Category : null,
            })
            .ToListAsync();

        var lastActivityByDeal = activityRows
            .Where(a => a.OpportunityId != null)
            .GroupBy(a => a.OpportunityId!.Value)
            .ToDictionary(g => g.Key, g => g.Max(a => a.Timestamp));

        // ── Status-change history (Won/Lost transitions) for closedAt / cycleDays ──
        var statusHistory = await _db.OpportunityHistories
            .Where(h => h.OrganizationId == organizationId
                && dealIds.Contains(h.OpportunityId)
                && h.Type == "DealUpdated"
                && h.NewValue != null
                && (h.NewValue.StartsWith("Status:Won") || h.NewValue.StartsWith("Status:Lost")))
            .Select(h => new { h.OpportunityId, h.CreatedAtUtc, h.NewValue })
            .ToListAsync();

        var closedAtByDeal = statusHistory
            .GroupBy(h => h.OpportunityId)
            .ToDictionary(g => g.Key, g => g.Max(h => h.CreatedAtUtc));

        // Build deals list
        var deals = dealsRaw.Select(d =>
        {
            DateTime? closedAt = (d.Status == "Won" || d.Status == "Lost")
                ? (closedAtByDeal.TryGetValue(d.Id, out var ca) ? ca : d.UpdatedAtUtc)
                : null;
            int? cycle = closedAt.HasValue
                ? Math.Max(0, (int)(closedAt.Value - d.CreatedAtUtc).TotalDays)
                : null;
            var personName = (d.PersonFirstName != null || d.PersonLastName != null)
                ? $"{d.PersonFirstName} {d.PersonLastName}".Trim()
                : null;
            return new MemberDeal
            {
                Id = d.Id,
                Name = d.Name,
                CompanyName = d.PersonCompanyName,
                PersonName = personName,
                Amount = d.Amount,
                Status = d.Status,
                Rating = d.Rating ?? "Cold",
                StageName = d.StageName,
                CreatedAtUtc = d.CreatedAtUtc,
                UpdatedAtUtc = d.UpdatedAtUtc,
                ClosedAtUtc = closedAt,
                CycleDays = cycle,
                LastActivityAtUtc = lastActivityByDeal.TryGetValue(d.Id, out var la) ? la : null,
                CloseReason = string.IsNullOrWhiteSpace(d.CloseReason) ? null : d.CloseReason,
            };
        }).ToList();

        // ── Per-contact interaction counts ──
        // Activity.PersonId is denormalized (stamped from the deal for deal
        // activities, set outright for contact-level ones), so this reads the
        // contact off the activity directly instead of hopping through the deal.
        // That is what lets pre-deal activity count as an interaction.
        var interactionsByPerson = activityRows
            .Where(a => a.PersonId != null)
            .GroupBy(a => a.PersonId!.Value)
            .ToDictionary(g => g.Key, g => g.Count());

        var lastTouchByPerson = activityRows
            .Where(a => a.PersonId != null)
            .GroupBy(a => a.PersonId!.Value)
            .ToDictionary(g => g.Key, g => g.Max(a => a.Timestamp));

        var contacts = contactsRaw.Select(p => new MemberContact
        {
            Id = p.Id,
            FirstName = p.FirstName,
            LastName = p.LastName,
            CompanyName = string.IsNullOrWhiteSpace(p.CompanyName) ? null : p.CompanyName,
            IsActive = p.IsActive,
            LastContactedAtUtc = lastTouchByPerson.TryGetValue(p.Id, out var lt) ? lt : p.UpdatedAtUtc,
            Interactions = interactionsByPerson.TryGetValue(p.Id, out var ic) ? ic : 0,
        }).ToList();

        // ── Monthly closed (Won) revenue over the last 12 months ──
        var now = DateTime.UtcNow;
        var months = new List<MonthlyRevenuePoint>();
        for (int i = 11; i >= 0; i--)
        {
            var start = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-i);
            var end = start.AddMonths(1);
            var bucketDeals = deals.Where(d =>
                d.Status == "Won"
                && d.ClosedAtUtc.HasValue
                && d.ClosedAtUtc.Value >= start
                && d.ClosedAtUtc.Value < end).ToList();
            months.Add(new MonthlyRevenuePoint
            {
                Period = start.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture),
                MonthStartUtc = start,
                Value = bucketDeals.Sum(d => d.Amount),
                Count = bucketDeals.Count,
            });
        }

        // ── Stage performance: count and value per active stage ──
        var stagesDefs = await _db.SalesStages
            .Where(s => s.OrganizationId == organizationId)
            .OrderBy(s => s.DisplayOrder)
            .Select(s => new { s.Id, s.Name })
            .ToListAsync();

        var stageGroups = deals
            .Where(d => d.StageName != null)
            .GroupBy(d => d.StageName!)
            .ToDictionary(g => g.Key, g => new { Count = g.Count(), Value = g.Sum(x => x.Amount) });

        var stages = new List<StagePerformance>();
        var orderedStageNames = stagesDefs.Select(s => s.Name).ToList();
        // Append stages we have data for that aren't in the SalesStages table
        foreach (var name in deals
            .Where(d => d.StageName != null)
            .Select(d => d.StageName!)
            .Distinct())
        {
            if (!orderedStageNames.Contains(name)) orderedStageNames.Add(name);
        }

        for (int i = 0; i < orderedStageNames.Count; i++)
        {
            var name = orderedStageNames[i];
            var stageDef = stagesDefs.FirstOrDefault(s => s.Name == name);
            var bucket = stageGroups.TryGetValue(name, out var b) ? b : new { Count = 0, Value = 0m };
            int conv;
            if (i == 0)
            {
                conv = 100;
            }
            else
            {
                var prev = stageGroups.TryGetValue(orderedStageNames[i - 1], out var pb) ? pb.Count : 0;
                conv = prev > 0 ? (int)Math.Round((bucket.Count / (double)prev) * 100) : 0;
            }
            stages.Add(new StagePerformance
            {
                StageId = stageDef?.Id,
                Name = name,
                Count = bucket.Count,
                Value = bucket.Value,
                Conversion = conv,
            });
        }

        // ── Loss reasons from close_reason on Lost deals ──
        var lossReasons = deals
            .Where(d => d.Status == "Lost")
            .GroupBy(d => string.IsNullOrWhiteSpace(d.CloseReason) ? "Unspecified" : d.CloseReason!)
            .Select(g => new LossReasonBreakdown
            {
                Reason = g.Key,
                Count = g.Count(),
                Value = g.Sum(x => x.Amount),
            })
            .OrderByDescending(r => r.Count)
            .ToList();

        // ── Recent activities (top 25 across all deals) ──
        var dealLookup = dealsRaw.ToDictionary(d => d.Id, d => new
        {
            d.Name,
            PersonName = (d.PersonFirstName != null || d.PersonLastName != null)
                ? $"{d.PersonFirstName} {d.PersonLastName}".Trim()
                : null,
            d.PersonCompanyName,
        });

        var recentActivities = activityRows
            .OrderByDescending(a => a.Timestamp)
            .Take(25)
            .Select(a =>
            {
                // Contact-level activities have no deal — fall back to the
                // contact's own name so the feed row still says who was worked.
                var deal = a.OpportunityId != null && dealLookup.TryGetValue(a.OpportunityId.Value, out var d)
                    ? d
                    : null;
                var contact = deal == null && a.PersonId != null
                    ? contactsRaw.FirstOrDefault(c => c.Id == a.PersonId.Value)
                    : null;

                return new MemberRecentActivity
                {
                    Id = a.Id,
                    Type = a.Type ?? string.Empty,
                    ActivityTypeName = a.ActivityTypeName,
                    ActivityTypeCategory = a.ActivityTypeCategory,
                    Subject = a.Subject,
                    Timestamp = a.Timestamp,
                    OpportunityId = a.OpportunityId,
                    OpportunityName = deal?.Name,
                    PersonName = deal?.PersonName
                        ?? (contact != null ? $"{contact.FirstName} {contact.LastName}".Trim() : null),
                    PersonCompanyName = deal?.PersonCompanyName ?? contact?.CompanyName,
                    Location = a.Location,
                };
            })
            .ToList();

        return new MemberPerformanceResponse
        {
            UserId = userId,
            FirstName = member.User.FirstName,
            LastName = member.User.LastName,
            Role = member.Role,
            ContactsCount = contacts.Count,
            ActiveContactsCount = contacts.Count(c => c.IsActive),
            ProspectsCount = deals.Count,
            PipelineValue = deals.Sum(d => d.Amount),
            WonValue = deals.Where(d => d.Status == "Won").Sum(d => d.Amount),
            LostValue = deals.Where(d => d.Status == "Lost").Sum(d => d.Amount),
            Contacts = contacts,
            Deals = deals,
            MonthlyClosedRevenue = months,
            Stages = stages,
            LossReasons = lossReasons,
            RecentActivities = recentActivities,
        };
    }

    public async Task<StaleDealsResponse> GetStaleDealsAsync(int organizationId, int userId, int staleDays = 3)
    {
        var nowUtc = DateTime.UtcNow;
        var staleCutoff = nowUtc.AddDays(-Math.Max(1, staleDays));

        // Pull the user's deals once. Person + SalesStage are eagerly loaded so we
        // can show stage + contact name in the row without an extra query.
        var deals = await _db.Opportunities
            .Include(o => o.SalesStageNav)
            .Include(o => o.Person)
            .Where(o => o.OrganizationId == organizationId && o.OwnerUserId == userId)
            .ToListAsync();

        if (deals.Count == 0) return new StaleDealsResponse();

        var dealIds = deals.Select(d => d.Id).ToList();

        // Latest activity per deal — used for both "zero activity" and the
        // "no movement in N days" calculation.
        var lastActivityByDeal = await _db.Activities
            .Where(a => a.OpportunityId != null && dealIds.Contains(a.OpportunityId.Value))
            .GroupBy(a => a.OpportunityId!.Value)
            .Select(g => new { OpportunityId = g.Key, Last = g.Max(a => a.Timestamp) })
            .ToDictionaryAsync(x => x.OpportunityId, x => x.Last);

        // A deal whose CONTACT was worked before the deal existed is not stale
        // — same read-time union the deal timeline uses.
        var stalePersonIds = deals.Where(d => d.PersonId.HasValue)
            .Select(d => d.PersonId!.Value).Distinct().ToList();
        var lastActivityByPerson = stalePersonIds.Count == 0
            ? new Dictionary<Guid, DateTime>()
            : await _db.Activities
                .Where(a => a.OrganizationId == organizationId
                    && a.OpportunityId == null
                    && a.PersonId != null
                    && stalePersonIds.Contains(a.PersonId.Value))
                .GroupBy(a => a.PersonId!.Value)
                .Select(g => new { PersonId = g.Key, Last = g.Max(a => a.Timestamp) })
                .ToDictionaryAsync(x => x.PersonId, x => x.Last);

        // Latest pipeline movement from OpportunityHistory (stage / status /
        // rating change, activity-added marker, etc.). For "no movement" we
        // consider EITHER an Activity row or an OpportunityHistory row to be
        // movement — same definition the weekly report's stale-deals query uses.
        var lastHistoryByDeal = await _db.OpportunityHistories
            .Where(h => h.OrganizationId == organizationId && dealIds.Contains(h.OpportunityId))
            .GroupBy(h => h.OpportunityId)
            .Select(g => new { OpportunityId = g.Key, Last = g.Max(h => h.CreatedAtUtc) })
            .ToDictionaryAsync(x => x.OpportunityId, x => x.Last);

        // Build a generic deal -> row projection so we don't repeat the mapping
        // for the two lists below.
        StaleDealItem ToItem(Models.Opportunity d)
        {
            lastActivityByDeal.TryGetValue(d.Id, out var lastAct);
            lastHistoryByDeal.TryGetValue(d.Id, out var lastHist);
            DateTime? lastMove = null;
            if (lastAct != default) lastMove = lastAct;
            if (lastHist != default && (!lastMove.HasValue || lastHist > lastMove)) lastMove = lastHist;

            if (d.PersonId.HasValue
                && lastActivityByPerson.TryGetValue(d.PersonId.Value, out var lastContactAct)
                && (!lastMove.HasValue || lastContactAct > lastMove))
                lastMove = lastContactAct;

            // If no movement record exists, fall back to the deal's creation
            // date so the variance is honest (a brand-new untouched deal isn't
            // "0 days stale" — it's "however-many-days since it was created").
            var effective = lastMove ?? d.CreatedAtUtc;
            var days = Math.Max(0, (int)(nowUtc - effective).TotalDays);

            var personName = d.Person == null
                ? null
                : $"{d.Person.FirstName} {d.Person.LastName}".Trim();

            return new StaleDealItem
            {
                Id = d.Id,
                Name = d.Name,
                Amount = d.Amount,
                Status = d.Status,
                StageName = d.SalesStageNav?.Name,
                PersonName = string.IsNullOrWhiteSpace(personName) ? null : personName,
                CompanyName = string.IsNullOrWhiteSpace(d.Person?.CompanyName) ? null : d.Person!.CompanyName,
                CreatedAtUtc = d.CreatedAtUtc,
                LastActivityAtUtc = lastMove,
                DaysSinceLastMovement = days,
            };
        }

        // List A — deals that have never had an activity logged. Includes deals
        // of any status: a Won deal with zero activities is still surprising and
        // worth surfacing. Ordered by amount desc so the biggest gaps lead.
        var noActivity = deals
            .Where(d => !lastActivityByDeal.ContainsKey(d.Id))
            .Select(ToItem)
            .OrderByDescending(r => r.Amount)
            .ThenByDescending(r => r.DaysSinceLastMovement)
            .ToList();

        // List B — Open deals (NOT Won, NOT Lost) where the last movement
        // (activity or history) is older than the cutoff. Ordered by staleness
        // first so the most-neglected appear at the top.
        var staleOpen = deals
            .Where(d => d.Status != "Won" && d.Status != "Lost")
            .Select(ToItem)
            .Where(r => !r.LastActivityAtUtc.HasValue || r.LastActivityAtUtc.Value < staleCutoff)
            .OrderByDescending(r => r.DaysSinceLastMovement)
            .ThenByDescending(r => r.Amount)
            .ToList();

        return new StaleDealsResponse { NoActivity = noActivity, StaleOpen = staleOpen };
    }

    public async Task<MyDataResponse> GetMyDataAsync(int organizationId, int userId)
    {
        var people = await _db.Persons
            .Include(p => p.Source)
            .Where(p => p.OrganizationId == organizationId && p.OwnerUserId == userId && p.IsActive)
            .OrderByDescending(p => p.CreatedAtUtc)
            .ToListAsync();

        var opportunities = await _db.Opportunities
            .Include(o => o.SalesStageNav)
            .Include(o => o.Person)
            .Where(o => o.OrganizationId == organizationId && o.OwnerUserId == userId)
            .OrderByDescending(o => o.CreatedAtUtc)
            .ToListAsync();

        return new MyDataResponse
        {
            People = people.Select(PeopleService.MapToResponse).ToList(),
            Opportunities = opportunities.Select(OpportunityService.MapToResponse).ToList()
        };
    }
}
