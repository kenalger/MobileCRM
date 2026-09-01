using System.Text;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Reports;
using MobileCRM.Models;

namespace MobileCRM.Services;

/// <summary>
/// Pure C# weekly report service — no Gemini, no OpenAI, no external AI APIs.
/// Generates two deterministic reports, delivered in a single combined email:
///   1. Team Performance Breakdown (per sales user)
///   2. Inactive Deals — top 3 per sales rep
/// </summary>
public class WeeklyReportService : IWeeklyReportService
{
    private readonly AppDbContext _db;
    private readonly IEmailService _email;
    private readonly IFcmService _fcm;
    private readonly ILogger<WeeklyReportService> _logger;

    public WeeklyReportService(
        AppDbContext db,
        IEmailService email,
        IFcmService fcm,
        ILogger<WeeklyReportService> logger)
    {
        _db = db;
        _email = email;
        _fcm = fcm;
        _logger = logger;
    }

    // ── Public API ──────────────────────────────────────────────────────────

    public async Task SendWeeklyReportsAsync()
    {
        var orgIds = await _db.Organizations.Select(o => o.Id).ToListAsync();
        _logger.LogInformation("Starting weekly reports for {Count} organizations", orgIds.Count);

        foreach (var orgId in orgIds)
        {
            try { await SendWeeklyReportsAsync(orgId); }
            catch (Exception ex) { _logger.LogError(ex, "Failed weekly report for org {OrgId}", orgId); }
        }
    }

    public async Task SendMonthlyReportsAsync()
    {
        var orgIds = await _db.Organizations.Select(o => o.Id).ToListAsync();
        _logger.LogInformation("Starting monthly reports for {Count} organizations", orgIds.Count);

        foreach (var orgId in orgIds)
        {
            try { await SendMonthlyReportsAsync(orgId); }
            catch (Exception ex) { _logger.LogError(ex, "Failed monthly report for org {OrgId}", orgId); }
        }
    }

    public Task<string> SendWeeklyReportsAsync(int organizationId) =>
        SendReportAsync(organizationId, "weekly");

    public Task<string> SendMonthlyReportsAsync(int organizationId, int? year = null, int? month = null) =>
        SendReportAsync(organizationId, "monthly", year, month);

    public Task<WeeklyReportsResponse?> GenerateWeeklyReportsAsync(int organizationId) =>
        GenerateReportAsync(organizationId, "weekly");

    public Task<WeeklyReportsResponse?> GenerateMonthlyReportsAsync(int organizationId, int? year = null, int? month = null) =>
        GenerateReportAsync(organizationId, "monthly", year, month);

    // ── Shared send pipeline ────────────────────────────────────────────────
    private async Task<string> SendReportAsync(int organizationId, string periodKey, int? year = null, int? month = null)
    {
        var report = await GenerateReportAsync(organizationId, periodKey, year, month);
        if (report == null) return "Organization not found.";

        var org = await _db.Organizations
            .Include(o => o.Members.Where(m => m.User != null)).ThenInclude(m => m.User)
            .FirstOrDefaultAsync(o => o.Id == organizationId);
        if (org == null) return "Organization not found.";

        // Email recipients: every admin-tier role gets the digest. Supervisor
        // is included alongside Admin/CoAdmin even though Supervisor is
        // excluded from the per-rep breakdown — they're observers, they still
        // need the report. Disabled accounts are skipped entirely.
        var admins = org.Members
            .Where(m => m.Role == "Admin" || m.Role == "CoAdmin" || m.Role == "Supervisor")
            .Where(m => m.User != null && !m.User.IsDisabled && !string.IsNullOrWhiteSpace(m.User.Email))
            .ToList();

        if (admins.Count == 0) return "No admins, co-admins, or supervisors found to send the report to.";

        var recipients = admins.Select(m => (m.User.Email, m.User.FirstName ?? "Admin")).ToList();
        var dateLabel = $"{report.WeekStart:MMM dd} - {report.WeekEnd:MMM dd, yyyy}";
        var subjectPrefix = periodKey == "monthly"
            ? "Sales Activity KPI and Updates · Monthly Report"
            : "Sales Activity KPI and Updates · Weekly Report";

        try
        {
            var subject = $"{subjectPrefix} - {report.OrganizationName}";
            var html = BuildCombinedEmail(report);
            await _email.SendWeeklyReportAsync(recipients, subject, html);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send {Period} report email for org {OrgId}", periodKey, organizationId);
            return $"Report generated but email delivery failed: {ex.Message}";
        }

        // FCM push notification.
        try
        {
            var totalWon = report.TeamPerformance.Sum(t => t.WonRevenue);
            var notifBody = $"Team: {report.TeamPerformance.Count} sellers • Inactive deals: {report.InactiveDeals.Count} • Won: ₱{totalWon:N0}";
            await _fcm.SendToTopicAsync(
                topic: $"org_{organizationId}_reports",
                title: $"{subjectPrefix} — {report.OrganizationName}",
                body: notifBody,
                data: new Dictionary<string, string>
                {
                    ["type"] = $"{periodKey}_report",
                    ["orgId"] = organizationId.ToString(),
                    ["url"] = "/weekly-reports",
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send FCM notification for org {OrgId}", organizationId);
        }

        _logger.LogInformation(
            "{Period} report sent to {Count} admins for org {OrgName}",
            periodKey, admins.Count, report.OrganizationName);
        return $"Report sent to {admins.Count} admin(s) + FCM notification";
    }

    // ── Shared report generation ────────────────────────────────────────────
    // year/month apply only to monthly mode. Both must be supplied together;
    // otherwise the service falls back to the previous calendar month (the
    // background-scheduler default). Invalid combinations are rejected upstream
    // by the controller, so this layer trusts the inputs.
    private async Task<WeeklyReportsResponse?> GenerateReportAsync(int organizationId, string periodKey, int? year = null, int? month = null)
    {
        var org = await _db.Organizations
            .Include(o => o.Members.Where(m => m.User != null)).ThenInclude(m => m.User)
            .FirstOrDefaultAsync(o => o.Id == organizationId);
        if (org == null) return null;

        var now = DateTime.UtcNow;
        DateTime periodStart, periodEnd, priorStart, priorEnd;
        string periodLabel;
        bool includeWoW;

        if (periodKey == "monthly")
        {
            // Full calendar month. By default we pick the previous month (the
            // background-scheduler behavior); when an explicit year/month is
            // supplied (admin "pick a month" UI), we anchor on that month instead.
            //   periodStart = 1st of target month
            //   periodEnd   = 1st of next month (exclusive upper bound)
            // Constructor must specify DateTimeKind.Utc — Npgsql rejects
            // Unspecified Kind for `timestamp with time zone` columns
            // (CreatedAtUtc, CompleteAt, etc.). The default DateTime constructor
            // yields Kind=Unspecified, which breaks every downstream EF query
            // that filters by these period bounds.
            DateTime anchor;
            if (year.HasValue && month.HasValue)
            {
                anchor = new DateTime(year.Value, month.Value, 1, 0, 0, 0, DateTimeKind.Utc);
            }
            else
            {
                anchor = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
            }
            periodStart = anchor;
            periodEnd = anchor.AddMonths(1);
            priorStart = priorEnd = DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc); // no comparison for monthly
            periodLabel = $"{periodStart:MMMM yyyy}";
            includeWoW = false;
        }
        else
        {
            // Weekly: previous completed Mon–Sat work week (Sunday excluded).
            // Find the most recent Sunday at/before 'now' — that's the exclusive
            // upper bound of the Mon–Sat window we want to report on. priorStart
            // / priorEnd shift back exactly 7 days so the WoW comparison runs
            // Mon–Sat vs Mon–Sat (no Sunday on either side).
            //
            //   now = Mon 2026-05-18 → weekEndSunday = 2026-05-17 (Sun, exclusive)
            //                          periodStart   = 2026-05-11 (Mon, inclusive)
            //                          Window captures Mon May 11 – Sat May 16.
            var daysSinceSunday = (int)now.DayOfWeek; // Sunday=0 .. Saturday=6
            var weekEndSundayExclusive = now.Date.AddDays(-daysSinceSunday);
            periodStart = weekEndSundayExclusive.AddDays(-6);
            periodEnd = weekEndSundayExclusive;
            priorStart = periodStart.AddDays(-7);
            priorEnd = periodEnd.AddDays(-7);
            periodLabel = "This Week";
            includeWoW = true;
        }

        // Pull raw rows once, then compute via LINQ. Person navigation is
        // included so the inactive-deals report can render the related contact.
        var deals = await _db.Opportunities
            .Include(o => o.Person)
            .Where(o => o.OrganizationId == organizationId)
            .ToListAsync();

        // Filter on Activity.OrganizationId, NOT through the Opportunity nav.
        // OpportunityId is nullable now (contact-level activities have no deal),
        // so the old `a.Opportunity != null && a.Opportunity.OrganizationId == x`
        // still compiled but silently excluded them — which would have made the
        // weekly email's KPI attainment disagree with the KPI report page.
        var activities = await _db.Activities
            .Include(a => a.ActivityType)
            .Where(a => a.OrganizationId == organizationId)
            .ToListAsync();

        // Active activity types currently configured for this org. Used to drive
        // the dynamic per-rep scorecard so renames / additions flow through with
        // no code change. Filtered down to types that have at least one ACTIVE
        // (non-disabled) KPI assigned to a non-admin member, so the scorecard
        // only renders rows that are actually in use.
        var activeOrgTypes = await _db.ActivityTypes
            .Where(t => t.OrganizationId == organizationId && t.IsActive)
            .OrderBy(t => t.SequenceNo).ThenBy(t => t.Name)
            .ToListAsync();

        var orgKpisForFilter = await _db.ActivityKpis
            .Where(k => k.OrganizationId == organizationId && !k.IsDisabled)
            .Select(k => new { k.ActivityTypeId, k.ActivityTypeName, k.SalesUserId })
            .ToListAsync();

        // Members eligible to drive the "in use" filter — same exclusion rule
        // as the per-rep report below (Admin / Supervisor / disabled hidden).
        var eligibleMemberIds = org.Members
            .Where(m => m.Role != "Admin" && m.Role != "Supervisor"
                && m.User != null && !m.User.IsDisabled)
            .Select(m => m.UserId)
            .ToHashSet();

        var usedTypeIds = orgKpisForFilter
            .Where(k => eligibleMemberIds.Contains(k.SalesUserId) && k.ActivityTypeId.HasValue)
            .Select(k => k.ActivityTypeId!.Value)
            .ToHashSet();
        var usedTypeNames = orgKpisForFilter
            .Where(k => eligibleMemberIds.Contains(k.SalesUserId))
            .Select(k => (k.ActivityTypeName ?? string.Empty).ToLowerInvariant())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet();

        var activeActivityTypes = activeOrgTypes
            .Where(t => usedTypeIds.Contains(t.Id) || usedTypeNames.Contains(t.Name.ToLowerInvariant()))
            .ToList();

        // OpportunityHistory rows for the org — used for movement metrics, the
        // history-based "inactive deals" filter, and the oldest-deals variance.
        var histories = await _db.OpportunityHistories
            .Where(h => h.OrganizationId == organizationId)
            .ToListAsync();

        var users = org.Members
            .Where(m => m.User != null)
            .Select(m => m.User)
            .ToList();

        var teamReport = await BuildTeamPerformanceReport(
            deals, activities, users, org, organizationId, periodStart, periodEnd, activeActivityTypes, periodKey);

        // Sales rep IDs only — admins/co-admins are excluded from per-rep reports.
        // Sales reps drive both the per-rep breakdown and the inactive-deals
        // report. Admin owns the org, Supervisor is an observer-tier role —
        // exclude both. CoAdmin is a working sales role and stays included.
        // Disabled accounts are hidden everywhere in the system.
        var salesRepIds = org.Members
            .Where(m => m.Role != "Admin" && m.Role != "Supervisor"
                && m.User != null && !m.User.IsDisabled)
            .Select(m => m.UserId)
            .ToHashSet();

        var inactiveReport = BuildInactiveDealsReport(deals, histories, activities, users, salesRepIds);

        // Movement of Sales Representative — within the current period.
        var movementCount = histories.Count(h =>
            h.CreatedAtUtc >= periodStart && h.CreatedAtUtc < periodEnd);
        var stageChanges = histories.Count(h =>
            h.Type == "StageChanged" && h.CreatedAtUtc >= periodStart && h.CreatedAtUtc < periodEnd);

        // Current-period org-wide totals.
        var totalPipeline = deals.Where(d => d.Status == "Open").Sum(d => d.Amount);
        // Org-wide pipeline across ALL deals regardless of status — surfaced as a
        // separate hero tile so admins can see the cumulative book of business
        // (Open + Won + Lost + any other status) without losing the Open-only
        // figure above.
        var orgTotalPipeline = deals.Sum(d => d.Amount);
        var totalWon = deals
            .Where(d => d.Status == "Won"
                && d.UpdatedAtUtc >= periodStart && d.UpdatedAtUtc < periodEnd)
            .Sum(d => d.Amount);
        var totalActivities = activities
            .Count(a => a.Timestamp >= periodStart && a.Timestamp < periodEnd);
        var totalNewContacts = await _db.Persons.CountAsync(p =>
            p.OrganizationId == organizationId
            && p.CreatedAtUtc >= periodStart && p.CreatedAtUtc < periodEnd);

        // Prior-period totals (week-over-week comparison).
        decimal priorPipeline = 0, priorWon = 0;
        int priorActivities = 0, priorNewContacts = 0;
        if (includeWoW)
        {
            // Pipeline at the start of the prior week:
            //   open deals created before priorStart and not yet closed (Won/Lost) before priorStart.
            //   Approximation — use deals.Status == "Open" with CreatedAtUtc < priorStart as the historical pipeline at that time.
            priorPipeline = deals
                .Where(d => d.CreatedAtUtc < priorStart && d.Status == "Open")
                .Sum(d => d.Amount);
            priorWon = deals
                .Where(d => d.Status == "Won"
                    && d.UpdatedAtUtc >= priorStart && d.UpdatedAtUtc < priorEnd)
                .Sum(d => d.Amount);
            priorActivities = activities
                .Count(a => a.Timestamp >= priorStart && a.Timestamp < priorEnd);
            priorNewContacts = await _db.Persons.CountAsync(p =>
                p.OrganizationId == organizationId
                && p.CreatedAtUtc >= priorStart && p.CreatedAtUtc < priorEnd);
        }

        // periodEnd is an exclusive upper bound for queries. For the displayed
        // date range we want the inclusive last day — Saturday for weekly,
        // periodEnd as-is for monthly (left untouched to preserve existing
        // monthly display behavior).
        var displayedWeekEnd = includeWoW ? periodEnd.AddDays(-1) : periodEnd;

        return new WeeklyReportsResponse
        {
            OrganizationName = org.Name,
            WeekStart = periodStart,
            WeekEnd = displayedWeekEnd,
            GeneratedAtUtc = now,
            PeriodKey = periodKey,
            PeriodLabel = periodLabel,
            TotalPipeline = totalPipeline,
            OrgTotalPipeline = orgTotalPipeline,
            TotalWonRevenue = totalWon,
            TotalActivities = totalActivities,
            TotalNewContacts = totalNewContacts,
            HasComparison = includeWoW,
            PriorTotalPipeline = priorPipeline,
            PriorTotalWonRevenue = priorWon,
            PriorTotalActivities = priorActivities,
            PriorTotalNewContacts = priorNewContacts,
            TeamPerformance = teamReport,
            InactiveDeals = inactiveReport,
            MovementCount = movementCount,
            StageChanges = stageChanges,
        };
    }

    // ── REPORT 1: Team Performance Breakdown ────────────────────────────────
    // KPI targets are admin-set as a monthly figure. For weekly reports we
    // convert each target into its weekly equivalent (target × 7 / 30) so
    // attainment compares like with like — a rep's weekly actuals against a
    // weekly-pro-rated target. For monthly reports targets pass through as-is.
    private async Task<List<TeamPerformanceReport>> BuildTeamPerformanceReport(
        List<Opportunity> deals,
        List<Activity> activities,
        List<User> users,
        Organization org,
        int orgId,
        DateTime weekStart,
        DateTime weekEnd,
        List<Models.ActivityType> activeActivityTypes,
        string periodKey)
    {
        // Pro-rate monthly KPI targets to the report period.
        // Weekly: target × 7 ÷ 30 (one week's share of a monthly target).
        // Monthly: target as-is.
        var weeklyMode = periodKey == "weekly";
        int AdjustedTarget(int monthlyTarget) =>
            weeklyMode ? (int)Math.Round(monthlyTarget * 7.0 / 30.0) : monthlyTarget;
        // Exclude org admins/co-admins from the per-seller breakdown.
        // Same exclusion rule as the sales-rep ID set above — Admin and
        // Supervisor are observers; CoAdmin is a working sales role.
        // Disabled accounts are hidden everywhere in the system.
        var salesMembers = org.Members
            .Where(m => m.Role != "Admin" && m.Role != "Supervisor"
                && m.User != null && !m.User.IsDisabled)
            .ToList();

        // Use a List<int> for the EF query (more reliable Npgsql translation than HashSet).
        var salesUserIdList = salesMembers.Select(m => m.UserId).Distinct().ToList();
        var salesUserIds = salesUserIdList.ToHashSet();

        var kpis = await _db.ActivityKpis
            .Include(k => k.ActivityType)
            .Where(k => k.OrganizationId == orgId
                && !k.IsDisabled
                && salesUserIdList.Contains(k.SalesUserId))
            .ToListAsync();

        // Group KPIs by user for fast lookup.
        var kpisByUser = kpis
            .GroupBy(k => k.SalesUserId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var newContacts = await _db.Persons
            .Where(p => p.OrganizationId == orgId
                && p.CreatedAtUtc >= weekStart && p.CreatedAtUtc < weekEnd)
            .Select(p => p.OwnerUserId)
            .ToListAsync();

        var tasksCompleted = await _db.TaskItineraries
            .Where(t => t.OrganizationId == orgId
                && t.Status == "Completed"
                && t.CompleteAt >= weekStart && t.CompleteAt < weekEnd)
            .Select(t => t.OwnerUserId)
            .ToListAsync();

        // Week-bounded subset of activities used for the activity scorecard.
        var weekActivities = activities
            .Where(a => a.Timestamp >= weekStart && a.Timestamp < weekEnd)
            .ToList();

        // Live name for an activity row — prefers the linked ActivityType.Name (so
        // renames propagate automatically) and falls back to the legacy free-text
        // Type column for rows that haven't been linked yet.
        string ActDisplayName(Activity a) => a.ActivityType?.Name ?? a.Type;

        // Match an activity to a target ActivityType: by FK first (rename-proof),
        // by case-insensitive name as a fallback.
        bool ActMatches(Activity a, Models.ActivityType t) =>
            (a.ActivityTypeId.HasValue && a.ActivityTypeId.Value == t.Id)
            || string.Equals(ActDisplayName(a), t.Name, StringComparison.OrdinalIgnoreCase);

        // Team totals (only across sales reps, mirroring the rows we'll emit).
        var teamCalls = weekActivities.Count(a => ActDisplayName(a).Equals("Call", StringComparison.OrdinalIgnoreCase) && salesUserIds.Contains(a.SalesPersonId));
        var teamMessages = weekActivities.Count(a => ActDisplayName(a).Equals("Message", StringComparison.OrdinalIgnoreCase) && salesUserIds.Contains(a.SalesPersonId));
        var teamMeetings = weekActivities.Count(a => ActDisplayName(a).Equals("Meeting", StringComparison.OrdinalIgnoreCase) && salesUserIds.Contains(a.SalesPersonId));

        // Team totals per active activity type — used for share-of-team calc on
        // each scorecard entry below.
        var teamPerType = activeActivityTypes.ToDictionary(
            t => t.Id,
            t => weekActivities.Count(a => salesUserIds.Contains(a.SalesPersonId) && ActMatches(a, t)));

        var teamWon = deals
            .Where(d => salesUserIds.Contains(d.OwnerUserId) && d.Status == "Won"
                && d.UpdatedAtUtc >= weekStart && d.UpdatedAtUtc < weekEnd)
            .Sum(d => d.Amount);

        var teamLost = deals
            .Where(d => salesUserIds.Contains(d.OwnerUserId) && d.Status == "Lost"
                && d.UpdatedAtUtc >= weekStart && d.UpdatedAtUtc < weekEnd)
            .Sum(d => d.Amount);

        var teamPipeline = deals
            .Where(d => salesUserIds.Contains(d.OwnerUserId) && d.Status == "Open")
            .Sum(d => d.Amount);

        var report = new List<TeamPerformanceReport>();

        foreach (var member in salesMembers)
        {
            var u = member.User;
            var userId = u.Id;

            var memberWeekActivities = weekActivities.Where(a => a.SalesPersonId == userId).ToList();
            // Lifetime (all-time) activities for this rep — drives the "Total"
            // column in the per-type scorecard so the email shows both the
            // weekly effort and the rep's all-time volume side by side.
            var memberAllActivities = activities.Where(a => a.SalesPersonId == userId).ToList();

            var calls = memberWeekActivities.Count(a => ActDisplayName(a).Equals("Call", StringComparison.OrdinalIgnoreCase));
            var messages = memberWeekActivities.Count(a => ActDisplayName(a).Equals("Message", StringComparison.OrdinalIgnoreCase));
            var meetings = memberWeekActivities.Count(a => ActDisplayName(a).Equals("Meeting", StringComparison.OrdinalIgnoreCase));

            var won = deals
                .Where(d => d.OwnerUserId == userId && d.Status == "Won"
                    && d.UpdatedAtUtc >= weekStart && d.UpdatedAtUtc < weekEnd)
                .Sum(d => d.Amount);

            var lost = deals
                .Where(d => d.OwnerUserId == userId && d.Status == "Lost"
                    && d.UpdatedAtUtc >= weekStart && d.UpdatedAtUtc < weekEnd)
                .Sum(d => d.Amount);

            var openPipeline = deals
                .Where(d => d.OwnerUserId == userId && d.Status == "Open")
                .Sum(d => d.Amount);

            // Total pipeline owned by this rep across ALL statuses — used for the
            // "Total Pipeline" line on the email next to the Open-only Pipeline.
            var totalPipelineAllStatuses = deals
                .Where(d => d.OwnerUserId == userId)
                .Sum(d => d.Amount);

            var newProspects = deals
                .Count(d => d.OwnerUserId == userId
                    && d.CreatedAtUtc >= weekStart && d.CreatedAtUtc < weekEnd);

            // Per-KPI rows — pulled from the per-user dict so the comparison is
            // unambiguous: actuals are this rep's activities, targets are this
            // rep's ActivityKpis. Multiple rows for the same (user, activity type)
            // can exist when a target is reassigned by another admin or changed
            // over time. We keep only the most recently set row per type so
            // targets match what is shown on the KPI management page.
            // Display name = current ActivityType.Name when linked, else the legacy
            // stored string. Renaming an ActivityType propagates here automatically.
            string KpiDisplayName(Models.ActivityKpi k) => k.ActivityType?.Name ?? k.ActivityTypeName;

            var userKpisRaw = kpisByUser.TryGetValue(userId, out var uk) ? uk : new List<Models.ActivityKpi>();
            // Dedupe by FK first (most reliable), falling back to display name.
            var userKpis = userKpisRaw
                .GroupBy(k => (k.ActivityTypeId?.ToString() ?? KpiDisplayName(k).ToLowerInvariant()))
                .Select(g => g
                    .OrderByDescending(k => k.UpdatedAtUtc)
                    .ThenByDescending(k => k.Id)
                    .First())
                .ToList();

            var kpiRows = userKpis
                .Select(k =>
                {
                    var displayName = KpiDisplayName(k);
                    var actual = memberWeekActivities.Count(a =>
                        (k.ActivityTypeId.HasValue && a.ActivityTypeId == k.ActivityTypeId)
                        || string.Equals(a.Type, displayName, StringComparison.OrdinalIgnoreCase));
                    var adjTarget = AdjustedTarget(k.TargetActivityCount);
                    return new ActivityKpiAttainment
                    {
                        ActivityType = displayName,
                        Target = adjTarget,
                        Actual = actual,
                        AttainmentPercent = adjTarget == 0
                            ? 0
                            : Math.Round(actual * 100.0 / adjTarget, 1),
                    };
                })
                .ToList();

            // Per-type targets pulled out of the (deduped) KPI rows. Match by display name
            // so the legacy fixed Calls/Messages/Meetings columns stay populated when those
            // types still exist in the org's catalog (the names match by convention).
            // Targets are period-adjusted (weekly pro-rate when periodKey == weekly).
            int TargetFor(string type) => AdjustedTarget(userKpis
                .Where(k => string.Equals(KpiDisplayName(k), type, StringComparison.OrdinalIgnoreCase))
                .Sum(k => k.TargetActivityCount));

            var callsTarget = TargetFor("Call");
            var messagesTarget = TargetFor("Message");
            var meetingsTarget = TargetFor("Meeting");

            // Aggregate KPI attainment — formula differs by report period.
            //
            //   Monthly (full past calendar month):
            //     num   = LIFETIME activities by this rep (matches the "Total"
            //             column shown on the per-type scorecard)
            //     denom = sum(monthly KPI targets) — the full monthly target
            //     "Cumulative progress against the rep's monthly KPI."
            //
            //   Weekly (in-progress month, running tally):
            //     num   = lifetime activities by this rep
            //     denom = sum(monthly KPI targets) × today.Day ÷ 30
            //     "How are you tracking against your monthly target so far?"
            var rawMonthlyKpiTotal = userKpis.Sum(k => k.TargetActivityCount);
            int totalKpiTarget;
            int totalKpiActual;
            int kpiAttainmentDayOfMonth;
            if (periodKey == "monthly")
            {
                totalKpiActual = memberAllActivities.Count;
                totalKpiTarget = rawMonthlyKpiTotal;
                kpiAttainmentDayOfMonth = DateTime.DaysInMonth(weekStart.Year, weekStart.Month);
            }
            else
            {
                var today = DateTime.UtcNow;
                totalKpiActual = memberAllActivities.Count;
                totalKpiTarget = (int)Math.Round(rawMonthlyKpiTotal * today.Day / 30.0);
                kpiAttainmentDayOfMonth = today.Day;
            }
            var hasKpi = userKpis.Count > 0 && totalKpiTarget > 0;
            var overallAttainment = hasKpi
                ? Math.Round(totalKpiActual * 100.0 / totalKpiTarget, 1)
                : 0;

            // Dynamic scorecard — one entry per currently-active ActivityType.
            // Renaming or adding types in the catalog flows through automatically
            // because we count via FK first, then case-insensitive name fallback.
            var scorecard = activeActivityTypes
                .Select(t =>
                {
                    var actual = memberWeekActivities.Count(a => ActMatches(a, t));
                    var lifetime = memberAllActivities.Count(a => ActMatches(a, t));
                    var rawTarget = userKpis
                        .Where(k =>
                            (k.ActivityTypeId.HasValue && k.ActivityTypeId.Value == t.Id)
                            || string.Equals(KpiDisplayName(k), t.Name, StringComparison.OrdinalIgnoreCase))
                        .Sum(k => k.TargetActivityCount);
                    var target = AdjustedTarget(rawTarget);
                    var teamForType = teamPerType.TryGetValue(t.Id, out var v) ? v : 0;
                    return new TeamActivityScorecardEntry
                    {
                        ActivityType = t.Name,
                        ActivityTypeId = t.Id,
                        Category = t.Category,
                        Actual = actual,
                        LifetimeActual = lifetime,
                        Target = target,
                        MonthlyTarget = rawTarget,
                        AttainmentPercent = target == 0 ? 0 : Math.Round(actual * 100.0 / target, 1),
                        SharePercent = SharePct(actual, teamForType),
                    };
                })
                .ToList();

            report.Add(new TeamPerformanceReport
            {
                UserId = userId,
                Name = $"{u.FirstName} {u.LastName}".Trim(),
                Role = member.Role,

                Calls = calls,
                Messages = messages,
                Meetings = meetings,
                CallsTarget = callsTarget,
                MessagesTarget = messagesTarget,
                MeetingsTarget = meetingsTarget,
                CallsAttainmentPercent = callsTarget == 0 ? 0 : Math.Round(calls * 100.0 / callsTarget, 1),
                MessagesAttainmentPercent = messagesTarget == 0 ? 0 : Math.Round(messages * 100.0 / messagesTarget, 1),
                MeetingsAttainmentPercent = meetingsTarget == 0 ? 0 : Math.Round(meetings * 100.0 / meetingsTarget, 1),
                CallsSharePercent = SharePct(calls, teamCalls),
                MessagesSharePercent = SharePct(messages, teamMessages),
                MeetingsSharePercent = SharePct(meetings, teamMeetings),
                OverallKpiAttainmentPercent = overallAttainment,
                HasKpi = hasKpi,
                KpiTotalTarget = totalKpiTarget,
                KpiTotalActual = totalKpiActual,
                KpiMonthlyTargetTotal = rawMonthlyKpiTotal,
                KpiAttainmentDayOfMonth = kpiAttainmentDayOfMonth,
                Kpis = kpiRows,
                ActivityScorecard = scorecard,

                WonRevenue = won,
                LostRevenue = lost,
                OpenPipeline = openPipeline,
                TotalPipelineAllStatuses = totalPipelineAllStatuses,
                WonShareOfTeamPercent = SharePct(won, teamWon),
                LostShareOfTeamPercent = SharePct(lost, teamLost),
                PipelineShareOfTeamPercent = SharePct(openPipeline, teamPipeline),

                NewContacts = newContacts.Count(id => id == userId),
                NewProspects = newProspects,
                TasksCompleted = tasksCompleted.Count(id => id == userId),
            });
        }

        return report.OrderByDescending(r => r.WonRevenue).ToList();
    }

    // ── REPORT 2: Inactive / Stalled Deals — top 3 per sales rep ────────────
    // Merges the previous "Inactive" + "Oldest Deals" reports into one. A row
    // qualifies when:
    //   • Status != Won && Status != Lost
    //   • Owner is a SALES REP (admins / co-admins are excluded from reports)
    //
    // LastMovementDate = max(OpportunityHistory.CreatedAtUtc, Activity.Timestamp)
    // for that deal. If neither exists, falls back to the deal's CreatedAtUtc
    // for the variance calculation, but the displayed value remains null so the
    // UI can show "—" / "Never".
    private static List<InactiveDealReport> BuildInactiveDealsReport(
        List<Opportunity> deals,
        List<OpportunityHistory> histories,
        List<Activity> activities,
        List<User> users,
        HashSet<int> salesRepIds)
    {
        // Most recent OpportunityHistory.CreatedAtUtc per deal.
        var lastHistoryByDeal = histories
            .GroupBy(h => h.OpportunityId)
            .ToDictionary(g => g.Key, g => g.Max(h => (DateTime?)h.CreatedAtUtc));

        // Most recent Activity.Timestamp per deal + lifetime activity count.
        // Deal-less rows are excluded here — grouping on a nullable key would
        // collapse every contact-level activity in the org into one bogus
        // "null deal" bucket. They are folded in per-contact just below.
        var activityStatsByDeal = activities
            .Where(a => a.OpportunityId != null)
            .GroupBy(a => a.OpportunityId!.Value)
            .ToDictionary(g => g.Key, g => new
            {
                Count = g.Count(),
                Last = g.Max(a => (DateTime?)a.Timestamp),
            });

        // Pre-deal activity on the deal's contact counts as movement — the same
        // read-time union the deal timeline, idle-deal and stale-deal queries
        // use. Without this a deal created off a well-worked contact would be
        // reported as inactive on the day it was created.
        var contactActivityStats = activities
            .Where(a => a.OpportunityId == null && a.PersonId != null)
            .GroupBy(a => a.PersonId!.Value)
            .ToDictionary(g => g.Key, g => new
            {
                Count = g.Count(),
                Last = g.Max(a => (DateTime?)a.Timestamp),
            });

        var ownerLookup = users.ToDictionary(u => u.Id, u => $"{u.FirstName} {u.LastName}".Trim());
        var nowUtc = DateTime.UtcNow;

        return deals
            .Where(d => d.Status != "Won" && d.Status != "Lost")
            .Where(d => salesRepIds.Contains(d.OwnerUserId)) // exclude admin/supervisor owners
            .Select(d =>
            {
                lastHistoryByDeal.TryGetValue(d.Id, out var lastHistory);
                activityStatsByDeal.TryGetValue(d.Id, out var actStats);
                var lastActivity = actStats?.Last;
                var activityCount = actStats?.Count ?? 0;

                // Fold in the contact's pre-deal activity.
                if (d.PersonId.HasValue
                    && contactActivityStats.TryGetValue(d.PersonId.Value, out var contactStats))
                {
                    activityCount += contactStats.Count;
                    if (contactStats.Last.HasValue
                        && (!lastActivity.HasValue || contactStats.Last > lastActivity))
                        lastActivity = contactStats.Last;
                }

                // Latest movement across BOTH OpportunityHistory and Activities.
                // Falls back to the deal's CreatedAtUtc so a brand-new untouched
                // deal shows its creation date as the start of the movement window
                // (rather than "Never") and gets a sensible variance.
                DateTime? lastMove = null;
                if (lastHistory.HasValue) lastMove = lastHistory;
                if (lastActivity.HasValue && (!lastMove.HasValue || lastActivity > lastMove))
                    lastMove = lastActivity;
                var effectiveLast = lastMove ?? d.CreatedAtUtc;
                var days = (int)Math.Max(0, (nowUtc - effectiveLast).TotalDays);

                // Contact = related person's full name; fall back to the company
                // name when the full name is null/empty/whitespace; "—" if both
                // are missing or no person is linked.
                string contact = "—";
                if (d.Person != null)
                {
                    var fullName = $"{d.Person.FirstName} {d.Person.LastName}".Trim();
                    if (!string.IsNullOrWhiteSpace(fullName)) contact = fullName;
                    else if (!string.IsNullOrWhiteSpace(d.Person.CompanyName)) contact = d.Person.CompanyName!;
                }

                return new InactiveDealReport
                {
                    DealId = d.Id,
                    DealName = d.Name,
                    OwnerUserId = d.OwnerUserId,
                    Owner = ownerLookup.TryGetValue(d.OwnerUserId, out var n) ? n : $"User #{d.OwnerUserId}",
                    Contact = contact,
                    Value = d.Amount,
                    CreatedDate = d.CreatedAtUtc,
                    LastActivityDate = lastActivity,
                    LastMovementDate = effectiveLast,
                    DaysSinceMovement = days,
                    ActivityCount = activityCount,
                    Status = d.Status,
                };
            })
            // Top 3 per sales rep, with the stalest deals first.
            .GroupBy(r => r.OwnerUserId)
            .SelectMany(g => g.OrderByDescending(r => r.DaysSinceMovement).ThenByDescending(r => r.Value).Take(3))
            .OrderBy(r => r.Owner).ThenByDescending(r => r.DaysSinceMovement)
            .ToList();
    }

    private static double SharePct(decimal part, decimal total) =>
        total > 0 ? Math.Round((double)(part / total) * 100.0, 1) : 0;

    private static double SharePct(int part, int total) =>
        total > 0 ? Math.Round(part * 100.0 / total, 1) : 0;

    // Attainment status badge — drives the urgency tag shown next to the
    // aggregate KPI attainment line. Tiers are inclusive on the lower bound
    // and exclusive on the upper bound.
    //   <  25 %  → red    "Action Required (Immediate outreach surge needed)"
    //   25–60 %  → amber  "Below Target (Increase activity to catch up)"
    //   60–90 %  → yellow "On Track (Keep momentum)"
    //   ≥  90 %  → green  "Target Achieved"
    private static (string Icon, string Text, string Color) AttainmentBadge(double attainment)
    {
        if (attainment < 25)
            return ("❗", "Action Required (Immediate outreach surge needed)", "#dc2626");
        if (attainment < 60)
            return ("⚠️", "Below Target (Increase activity to catch up)", "#F7782A");
        if (attainment < 90)
            return ("🟡", "On Track (Keep momentum)", "#FBC324");
        return ("✅", "Target Achieved", "#5BBB6A");
    }

    // Format whole-peso amounts with thousands separators and no decimals.
    private static string FormatMoney(decimal v) => v.ToString("N0");

    // ── Week-over-week delta caption ─────────────────────────────────────────
    // Returns inline-styled HTML: "↑ 12.5% vs last week" / "↓ 3.0% vs last week" /
    // "— vs last week" (no change) / "new" (prior == 0 && current > 0).
    private static string WoWCaption(double current, double prior, string mute)
    {
        const string up = "#5BBB6A";   // brand green
        const string down = "#F7782A"; // brand amber (orange) — used for downward
        const string flat = "#94a3b8"; // neutral grey
        if (prior == 0 && current == 0)
            return $@"<p style=""color:{mute};font-size:10px;margin:6px 0 0;"">— vs last week</p>";
        if (prior == 0 && current > 0)
            return $@"<p style=""color:{up};font-size:10px;font-weight:700;margin:6px 0 0;"">▲ new vs last week</p>";
        var diff = current - prior;
        var pct = Math.Round(diff * 100.0 / prior, 1);
        var arrow = diff > 0 ? "▲" : diff < 0 ? "▼" : "—";
        var color = diff > 0 ? up : diff < 0 ? down : flat;
        var sign = diff >= 0 ? "+" : "";
        return $@"<p style=""color:{color};font-size:10px;font-weight:700;margin:6px 0 0;"">{arrow} {sign}{pct:F1}% vs last week</p>";
    }

    private static string WoWCaption(decimal current, decimal prior, string mute)
        => WoWCaption((double)current, (double)prior, mute);

    private static string WoWCaption(int current, int prior, string mute)
        => WoWCaption((double)current, (double)prior, mute);

    // ── Week-over-week comparison-table row ──────────────────────────────────
    // Returns a styled <tr> for the WoW table. Pre-formatted prior/current
    // strings allow the caller to put currency symbols, etc.
    private static string WoWRow(string metric, string priorText, string currentText, double diff, double prior)
    {
        const string up = "#5BBB6A";
        const string down = "#F7782A";
        const string flat = "#94a3b8";
        string change;
        string color;
        if (prior == 0 && diff == 0)
        {
            change = "—";
            color = flat;
        }
        else if (prior == 0)
        {
            change = "▲ new";
            color = up;
        }
        else
        {
            var pct = Math.Round(diff * 100.0 / prior, 1);
            var arrow = diff > 0 ? "▲" : diff < 0 ? "▼" : "—";
            var sign = diff >= 0 ? "+" : "";
            change = $"{arrow} {sign}{pct:F1}%";
            color = diff > 0 ? up : diff < 0 ? down : flat;
        }
        return $@"<tr>
        <td style=""padding:8px 12px;font-size:13px;color:#0f172a;font-weight:600;border-bottom:1px solid #f1f5f9;"">{metric}</td>
        <td style=""padding:8px 12px;text-align:right;font-size:13px;color:#475569;border-bottom:1px solid #f1f5f9;"">{priorText}</td>
        <td style=""padding:8px 12px;text-align:right;font-size:13px;color:#0f172a;font-weight:600;border-bottom:1px solid #f1f5f9;"">{currentText}</td>
        <td style=""padding:8px 12px;text-align:right;font-size:13px;color:{color};font-weight:700;border-bottom:1px solid #f1f5f9;"">{change}</td>
      </tr>";
    }

    // ── UNIFIED EMAIL ────────────────────────────────────────────────────
    // ONE container, ONE flow, ONE report. Header → summary cards → team
    // performance → inactive deals → footer. No duplicate titles, no second
    // "Weekly Sales Report" block, no separated card-stacks. Inline CSS only.
    private static string BuildCombinedEmail(WeeklyReportsResponse r)
    {
        var weekLabel = $"{r.WeekStart:MMMM dd} — {r.WeekEnd:MMMM dd, yyyy}";

        // Brand palette (from spec — STRICT)
        const string brandBlue = "#1F8EAA";
        const string brandYellow = "#FBC324";
        const string brandAmber = "#F7782A";
        const string brandGreen = "#5BBB6A";
        const string ink = "#0f172a";
        const string text = "#334155";
        const string mute = "#64748b";
        const string hairline = "#e5e9ef";
        const string surface = "#f8fafc";

        var sb = new StringBuilder();

        // ── Document shell + outer page background ─────────────────────────
        sb.Append($@"<!DOCTYPE html>
<html lang=""en""><head><meta charset=""utf-8""/><meta name=""viewport"" content=""width=device-width,initial-scale=1.0""/><title>Sales Activity KPI and Updates</title></head>
<body style=""margin:0;padding:0;background:#f5f7fa;font-family:Arial,Helvetica,sans-serif;color:{text};"">
<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#f5f7fa;""><tr><td align=""center"" style=""padding:32px 16px;"">

<!-- ════════════════════════════════════════════════════════════════════ -->
<!-- ═══ ONE UNIFIED REPORT CONTAINER ═══                                 -->
<!-- Single white card. Sections flow continuously inside it.            -->
<!-- ════════════════════════════════════════════════════════════════════ -->
<table role=""presentation"" width=""600"" cellpadding=""0"" cellspacing=""0"" style=""max-width:600px;width:100%;background:#ffffff;border-radius:12px;border:1px solid {hairline};box-shadow:0 1px 3px rgba(15,23,42,0.06);overflow:hidden;"">

  <!-- 1. HEADER -->
  <tr><td style=""padding:32px 32px 8px;text-align:center;"">
    <p style=""color:{brandBlue};font-size:11px;font-weight:700;letter-spacing:2px;margin:0 0 10px;text-transform:uppercase;"">Sales Activity KPI and Updates · {(r.PeriodKey == "monthly" ? "Monthly" : "Weekly")} Report - {System.Net.WebUtility.HtmlEncode(r.OrganizationName)}</p>
    <h1 style=""color:{ink};font-size:22px;font-weight:700;margin:0 0 6px;letter-spacing:-0.3px;"">{System.Net.WebUtility.HtmlEncode(r.OrganizationName)}</h1>
    <p style=""color:{mute};font-size:13px;margin:0 0 4px;"">{weekLabel}</p>
    <p style=""color:{mute};font-size:11px;margin:0;font-style:italic;"">{(r.HasComparison ? "Mon–Sat work week · compared to the prior Mon–Sat week" : "Accumulated month-to-date totals")}</p>
  </td></tr>

  <!-- 2a. ORG-WIDE TOTAL PIPELINE — hero tile (all deals, any status) -->
  <tr><td style=""padding:20px 24px 0;"">
    <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border-collapse:separate;border-spacing:0;"">
      <tr>
        <td style=""background:{brandBlue};border-radius:10px;padding:20px 22px;text-align:center;"">
          <p style=""color:#eaf6fa;font-size:11px;font-weight:700;letter-spacing:2px;margin:0 0 6px;text-transform:uppercase;"">Total Pipeline (All Deals)</p>
          <p style=""color:#ffffff;font-size:28px;font-weight:800;margin:0 0 4px;letter-spacing:-0.3px;"">&#8369;{FormatMoney(r.OrgTotalPipeline)}</p>
          <p style=""color:#eaf6fa;font-size:11px;margin:0;font-style:italic;"">Org-wide pipeline across every deal regardless of status</p>
        </td>
      </tr>
    </table>
  </td></tr>

  <!-- 2b. TOP SUMMARY CARDS — 3 tiles -->
  <tr><td style=""padding:12px 24px 24px;"">
    <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border-collapse:separate;border-spacing:8px;"">
      <tr>
        <td width=""34%"" style=""background:{surface};border:1px solid {hairline};border-radius:10px;padding:18px 14px;text-align:center;"">
          <p style=""color:{brandBlue};font-size:22px;font-weight:700;margin:0 0 6px;"">&#8369;{FormatMoney(r.TotalPipeline)}</p>
          <p style=""color:{mute};font-size:12px;font-weight:600;margin:0;"">Pipeline</p>
          {(r.HasComparison ? WoWCaption(r.TotalPipeline, r.PriorTotalPipeline, mute) : "")}
        </td>
        <td width=""33%"" style=""background:{surface};border:1px solid {hairline};border-radius:10px;padding:18px 14px;text-align:center;"">
          <p style=""color:{brandAmber};font-size:22px;font-weight:700;margin:0 0 6px;"">{r.TotalActivities}</p>
          <p style=""color:{mute};font-size:12px;font-weight:600;margin:0;"">Activities</p>
          {(r.HasComparison ? WoWCaption(r.TotalActivities, r.PriorTotalActivities, mute) : "")}
        </td>
        <td width=""33%"" style=""background:{surface};border:1px solid {hairline};border-radius:10px;padding:18px 14px;text-align:center;"">
          <p style=""color:{brandYellow};font-size:22px;font-weight:700;margin:0 0 6px;"">{r.TotalNewContacts}</p>
          <p style=""color:{mute};font-size:12px;font-weight:600;margin:0;"">New Contacts</p>
          {(r.HasComparison ? WoWCaption(r.TotalNewContacts, r.PriorTotalNewContacts, mute) : "")}
        </td>
      </tr>
    </table>
  </td></tr>


  <!-- divider -->
  <tr><td style=""padding:0 24px;""><div style=""border-top:1px solid {hairline};""></div></td></tr>");

        // ── OPTIONAL: Week-over-Week comparison block ──
        if (r.HasComparison)
        {
            var rowPipeline = WoWRow("Pipeline",
                "&#8369;" + FormatMoney(r.PriorTotalPipeline),
                "&#8369;" + FormatMoney(r.TotalPipeline),
                (double)(r.TotalPipeline - r.PriorTotalPipeline),
                (double)r.PriorTotalPipeline);
            var rowAct = WoWRow("Activities",
                r.PriorTotalActivities.ToString(),
                r.TotalActivities.ToString(),
                r.TotalActivities - r.PriorTotalActivities,
                r.PriorTotalActivities);
            var rowContacts = WoWRow("New Contacts",
                r.PriorTotalNewContacts.ToString(),
                r.TotalNewContacts.ToString(),
                r.TotalNewContacts - r.PriorTotalNewContacts,
                r.PriorTotalNewContacts);

            sb.Append($@"
  <tr><td style=""padding:24px 32px 8px;"">
    <p style=""color:{brandBlue};font-size:11px;font-weight:700;letter-spacing:2px;margin:0 0 4px;text-transform:uppercase;"">Week-over-Week</p>
    <h2 style=""color:{ink};margin:0 0 4px;font-size:18px;font-weight:700;"">This Week vs Last Week</h2>
    <p style=""color:{mute};font-size:13px;margin:0 0 14px;"">Comparison of org-wide KPIs against the prior Mon–Sat work week.</p>

    <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid {hairline};border-radius:8px;border-collapse:collapse;overflow:hidden;"">
      <tr style=""background:{surface};"">
        <th style=""padding:8px 12px;text-align:left;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Metric</th>
        <th style=""padding:8px 12px;text-align:right;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Last Week</th>
        <th style=""padding:8px 12px;text-align:right;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">This Week</th>
        <th style=""padding:8px 12px;text-align:right;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Change</th>
      </tr>
      {rowPipeline}
      {rowAct}
      {rowContacts}
    </table>
  </td></tr>

  <!-- divider -->
  <tr><td style=""padding:0 24px;""><div style=""border-top:1px solid {hairline};""></div></td></tr>");
        }

        sb.Append($@"

  <!-- 3. TEAM PERFORMANCE BREAKDOWN -->
  <tr><td style=""padding:24px 32px 8px;"">
    <p style=""color:{brandBlue};font-size:11px;font-weight:700;letter-spacing:2px;margin:0 0 4px;text-transform:uppercase;"">Section 01</p>
    <h2 style=""color:{ink};margin:0 0 4px;font-size:18px;font-weight:700;"">Team Performance Breakdown</h2>
    <p style=""color:{mute};font-size:13px;margin:0 0 16px;"">Activity scorecard, revenue impact, and productivity per sales user.</p>");

        if (r.TeamPerformance.Count == 0)
        {
            sb.Append($@"<p style=""color:{mute};font-size:14px;margin:0;"">No sales members in this organization.</p>");
        }
        else
        {
            foreach (var m in r.TeamPerformance)
            {
                var safeName = System.Net.WebUtility.HtmlEncode(m.Name);

                // KPI attainment line — bold pill + status badge when assigned;
                // muted "No KPI assigned" otherwise.
                string kpiLine;
                if (m.HasKpi)
                {
                    var (badgeIcon, badgeText, badgeColor) = AttainmentBadge(m.OverallKpiAttainmentPercent);
                    // Plain-language formula so the rep can see exactly how the
                    // percentage was derived. Branches by period so each report
                    // mirrors its calculation in BuildTeamPerformanceReport:
                    //   Monthly: lifetimeActivities ÷ monthlyKpiTotal × 100
                    //   Weekly:  lifetimeActivities ÷ (monthlyKpiTotal × dayOfMonth ÷ 30) × 100
                    string formula = r.PeriodKey == "monthly"
                        ? $"{m.KpiTotalActual} total activities &divide; {m.KpiMonthlyTargetTotal} monthly KPI"
                        : $"{m.KpiTotalActual} total activities &divide; ({m.KpiMonthlyTargetTotal} monthly KPI &times; {m.KpiAttainmentDayOfMonth} days &divide; 30 = {m.KpiTotalTarget})";
                    kpiLine = $@"<div style=""margin-top:8px;"">
        <span style=""color:{brandBlue};font-weight:800;background:#eaf6fa;padding:3px 10px;border-radius:6px;display:inline-block;"">KPI attainment: {m.OverallKpiAttainmentPercent:F1}% ({m.KpiTotalActual}/{m.KpiTotalTarget})</span>
        <span style=""color:{badgeColor};font-weight:700;margin-left:8px;font-size:12px;"">{badgeIcon} {badgeText}</span>
        <div style=""margin-top:6px;color:{mute};font-size:11px;font-style:italic;line-height:1.5;"">
          <strong style=""color:#475569;font-style:normal;"">How it's calculated:</strong>
          {formula}
          <span style=""color:{badgeColor};font-weight:800;font-size:18px;font-style:normal;margin-left:4px;vertical-align:middle;"">= {m.OverallKpiAttainmentPercent:F1}%</span>
        </div>
      </div>";
                }
                else
                {
                    kpiLine = $@"<div style=""margin-top:8px;color:{mute};font-style:italic;font-weight:600;"">No KPI assigned</div>";
                }

                // Per-type cell — when a target is set, show "actual/target";
                // otherwise fall back to "actual (share of team %)".
                static string Cell(int actual, int target, double attainment, double share) =>
                    target > 0
                        ? $"{actual}/{target}"
                        : $"{actual} ({share:F1}%)";

                // Build the scorecard as a two-column table:
                //   Left  = activity type + lifetime total ("from start to date")
                //   Right = current-period (weekly) actual / target with attainment
                // For weekly periods the target is pro-rated (raw × 7 / 30) at the
                // service layer, so "26/23 (113%)" reads as weekly actual vs weekly-
                // equivalent target instead of weekly vs raw monthly.
                // Falls back to the legacy fixed Calls/Messages/Meetings rows when
                // no dynamic scorecard entries exist (catalog not yet populated);
                // those legacy rows don't carry a lifetime count, so "Total: —".
                var periodLabel = r.PeriodKey == "monthly" ? "Month" : "Weekly";
                var scorecardSb = new System.Text.StringBuilder();
                scorecardSb.Append($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border-collapse:collapse;font-size:13px;color:#334155;"">");
                if (m.ActivityScorecard.Count > 0)
                {
                    foreach (var s in m.ActivityScorecard)
                    {
                        var label = System.Net.WebUtility.HtmlEncode(s.ActivityType);
                        var weeklyCell = Cell(s.Actual, s.Target, s.AttainmentPercent, s.SharePercent);
                        // Left = lifetime actual vs full monthly KPI; falls back to
                        // just the lifetime number when no KPI is configured.
                        var totalCell = s.MonthlyTarget > 0
                            ? $"{s.LifetimeActual} / {s.MonthlyTarget}"
                            : s.LifetimeActual.ToString();
                        scorecardSb.Append($@"<tr>
          <td style=""padding:2px 8px 2px 0;white-space:nowrap;""><strong style=""color:#0f172a;"">{label}</strong> · Total: {totalCell}</td>
          <td style=""padding:2px 0;text-align:right;white-space:nowrap;"">{periodLabel}: {weeklyCell}</td>
        </tr>");
                    }
                }
                else
                {
                    scorecardSb.Append($@"<tr>
          <td style=""padding:2px 8px 2px 0;""><strong style=""color:#0f172a;"">Calls</strong> · Total: —</td>
          <td style=""padding:2px 0;text-align:right;"">{periodLabel}: {Cell(m.Calls, m.CallsTarget, m.CallsAttainmentPercent, m.CallsSharePercent)}</td>
        </tr>
        <tr>
          <td style=""padding:2px 8px 2px 0;""><strong style=""color:#0f172a;"">Messages</strong> · Total: —</td>
          <td style=""padding:2px 0;text-align:right;"">{periodLabel}: {Cell(m.Messages, m.MessagesTarget, m.MessagesAttainmentPercent, m.MessagesSharePercent)}</td>
        </tr>
        <tr>
          <td style=""padding:2px 8px 2px 0;""><strong style=""color:#0f172a;"">Meetings</strong> · Total: —</td>
          <td style=""padding:2px 0;text-align:right;"">{periodLabel}: {Cell(m.Meetings, m.MeetingsTarget, m.MeetingsAttainmentPercent, m.MeetingsSharePercent)}</td>
        </tr>");
                }
                scorecardSb.Append("</table>");

                sb.Append($@"
    <div style=""padding:14px 0;border-top:1px solid {hairline};"">
      <p style=""color:{ink};font-size:15px;font-weight:700;margin:0 0 10px;"">{safeName}</p>
      <div style=""color:{text};font-size:13px;line-height:1.7;"">
        <div style=""margin-bottom:4px;""><strong style=""color:{ink};"">Activity Scorecard:</strong></div>
        <div style=""margin-left:14px;"">
          {scorecardSb}
        </div>
        {kpiLine}
        <div style=""margin-top:10px;""><strong style=""color:{ink};"">Revenue Impact:</strong> Lost: &#8369;{m.LostRevenue:N2} ({m.LostShareOfTeamPercent:F1}%), Pipeline: &#8369;{m.OpenPipeline:N2} ({m.PipelineShareOfTeamPercent:F1}%), <strong style=""color:{brandBlue};"">Total Pipeline (All Deals):</strong> &#8369;{m.TotalPipelineAllStatuses:N2}.</div>
        <div style=""margin-top:4px;""><strong style=""color:{ink};"">Productivity:</strong> New Contacts: {m.NewContacts}, New Prospects: {m.NewProspects}, Tasks Completed: {m.TasksCompleted}.</div>
      </div>
    </div>");
            }
        }

        sb.Append($@"
  </td></tr>

  <!-- divider -->
  <tr><td style=""padding:0 24px;""><div style=""border-top:1px solid {hairline};""></div></td></tr>

  <!-- 4. INACTIVE DEALS REPORT -->
  <tr><td style=""padding:24px 32px 24px;"">
    <p style=""color:{brandAmber};font-size:11px;font-weight:700;letter-spacing:2px;margin:0 0 4px;text-transform:uppercase;"">Section 02</p>
    <h2 style=""color:{ink};margin:0 0 4px;font-size:18px;font-weight:700;"">Inactive Deals — Top 3 per Sales Representative</h2>
    <p style=""color:{mute};font-size:13px;margin:0 0 14px;"">Open deals (not Won / not Lost) with no logged activity. Top 3 by value per sales rep.</p>");

        if (r.InactiveDeals.Count == 0)
        {
            sb.Append($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#f0fdf4;border:1px solid #bbf7d0;border-radius:10px;""><tr><td style=""padding:20px;text-align:center;"">
        <p style=""color:#15803d;font-size:14px;font-weight:600;margin:0;"">All open deals have at least one logged activity.</p>
      </td></tr></table>");
        }
        else
        {
            var byOwner = r.InactiveDeals
                .GroupBy(d => d.Owner)
                .OrderBy(g => g.Key)
                .ToList();

            var totalValue = r.InactiveDeals.Sum(d => d.Value);
            sb.Append($@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""background:#fef2f2;border:1px solid #fecaca;border-radius:10px;margin-bottom:14px;""><tr><td style=""padding:12px 16px;"">
        <p style=""color:#991b1b;font-size:13px;font-weight:700;margin:0 0 2px;"">{r.InactiveDeals.Count} inactive deal(s) · &#8369;{totalValue:N0} at risk</p>
        <p style=""color:#7f1d1d;font-size:12px;margin:0;"">Top 3 per rep, stalest first. Red &gt; 7 days · green &le; 7 days.</p>
      </td></tr></table>");

            foreach (var group in byOwner)
            {
                sb.Append($@"
      <p style=""color:{ink};font-size:14px;font-weight:700;margin:14px 0 6px;"">{System.Net.WebUtility.HtmlEncode(group.Key)}</p>
      <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid {hairline};border-radius:8px;border-collapse:collapse;overflow:hidden;"">
        <tr style=""background:{surface};"">
          <th style=""padding:8px 10px;text-align:left;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Deal</th>
          <th style=""padding:8px 10px;text-align:left;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Contact</th>
          <th style=""padding:8px 10px;text-align:right;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Value</th>
          <th style=""padding:8px 10px;text-align:left;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Created</th>
          <th style=""padding:8px 10px;text-align:left;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Latest Movement</th>
          <th style=""padding:8px 10px;text-align:right;font-size:10px;font-weight:700;color:#475569;text-transform:uppercase;border-bottom:1px solid {hairline};"">Variance</th>
        </tr>");
                int idx = 0;
                foreach (var d in group.OrderByDescending(x => x.DaysSinceMovement).ThenByDescending(x => x.Value))
                {
                    var bg = (idx++ % 2 == 0) ? "#ffffff" : "#fafafa";
                    var lastMove = d.LastMovementDate.HasValue
                        ? d.LastMovementDate.Value.ToString("MMM dd, yyyy")
                        : "—";
                    var varianceColor = d.DaysSinceMovement > 7 ? "#F7782A" : "#5BBB6A";
                    var dot = d.DaysSinceMovement > 7 ? "&#x1F534;" : "&#x1F7E2;";
                    sb.Append($@"<tr style=""background:{bg};"">
          <td style=""padding:8px 10px;font-size:13px;color:{ink};font-weight:600;border-bottom:1px solid #f1f5f9;"">{System.Net.WebUtility.HtmlEncode(d.DealName)}</td>
          <td style=""padding:8px 10px;font-size:13px;color:#475569;border-bottom:1px solid #f1f5f9;"">{System.Net.WebUtility.HtmlEncode(d.Contact)}</td>
          <td style=""padding:8px 10px;text-align:right;font-size:13px;color:{ink};font-weight:600;border-bottom:1px solid #f1f5f9;"">&#8369;{d.Value:N0}</td>
          <td style=""padding:8px 10px;font-size:13px;color:#475569;border-bottom:1px solid #f1f5f9;"">{d.CreatedDate:MMM dd, yyyy}</td>
          <td style=""padding:8px 10px;font-size:13px;color:#475569;border-bottom:1px solid #f1f5f9;"">{lastMove}</td>
          <td style=""padding:8px 10px;text-align:right;font-size:13px;border-bottom:1px solid #f1f5f9;""><span style=""color:{varianceColor};font-weight:800;"">{dot} {d.DaysSinceMovement} days</span></td>
        </tr>");
                }
                sb.Append("</table>");
            }
        }

        sb.Append($@"
  </td></tr>

  <!-- 5. FOOTER (still inside the same container) -->
  <tr><td style=""background:{surface};border-top:1px solid {hairline};padding:16px 32px;text-align:center;"">
    <p style=""color:{mute};font-size:11px;margin:0;"">Generated by <strong style=""color:#475569;"">VANT</strong> · {r.GeneratedAtUtc:MMMM dd, yyyy} · {r.GeneratedAtUtc:h:mm tt} UTC</p>
  </td></tr>

</table>

</td></tr></table></body></html>");

        return sb.ToString();
    }
}
