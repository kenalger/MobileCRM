namespace MobileCRM.DTOs.Reports;

// ── Wrapper returned by the preview endpoint ─────────────────────────────────
public class WeeklyReportsResponse
{
    public string OrganizationName { get; set; } = string.Empty;
    public DateTime WeekStart { get; set; }
    public DateTime WeekEnd { get; set; }
    public DateTime GeneratedAtUtc { get; set; }

    // Period info — "weekly" (default, includes WoW) or "monthly" (month-to-date)
    public string PeriodKey { get; set; } = "weekly";
    public string PeriodLabel { get; set; } = "This Week";

    // Vant Statistical Report — top-of-email summary metrics (current period)
    public decimal TotalPipeline { get; set; }
    public decimal TotalWonRevenue { get; set; }
    public int TotalActivities { get; set; }
    public int TotalNewContacts { get; set; }

    /// <summary>
    /// Org-wide total pipeline across ALL deals regardless of status (Open / Won /
    /// Lost / etc). Shown as a separate hero tile on the email alongside the
    /// period-scoped TotalPipeline (which is Open-only).
    /// </summary>
    public decimal OrgTotalPipeline { get; set; }

    // Week-over-week comparison — populated only when PeriodKey == "weekly".
    // Pipeline is a snapshot ("now"), so we compare against pipeline at start of
    // the prior week. Won / Activities / NewContacts are flow values for the
    // prior 7-day window.
    public bool HasComparison { get; set; }
    public decimal PriorTotalPipeline { get; set; }
    public decimal PriorTotalWonRevenue { get; set; }
    public int PriorTotalActivities { get; set; }
    public int PriorTotalNewContacts { get; set; }

    public List<TeamPerformanceReport> TeamPerformance { get; set; } = new();
    public List<InactiveDealReport> InactiveDeals { get; set; } = new();

    // ── Movement of Sales Representative ────────────────────────────────────
    public int MovementCount { get; set; }
    public int StageChanges { get; set; }
}

// ── Report 1: Team Performance Breakdown ─────────────────────────────────────
public class TeamPerformanceReport
{
    public int UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;

    // 1. Activity Scorecard
    public int Calls { get; set; }
    public int Messages { get; set; }
    public int Meetings { get; set; }

    // Per-type targets pulled from this rep's ActivityKpis (0 when not assigned).
    public int CallsTarget { get; set; }
    public int MessagesTarget { get; set; }
    public int MeetingsTarget { get; set; }

    // Per-type attainment % (actual/target × 100, 1 decimal). 0 when target is 0.
    public double CallsAttainmentPercent { get; set; }
    public double MessagesAttainmentPercent { get; set; }
    public double MeetingsAttainmentPercent { get; set; }

    // Share of team total per activity type (0–100, 1 decimal)
    public double CallsSharePercent { get; set; }
    public double MessagesSharePercent { get; set; }
    public double MeetingsSharePercent { get; set; }

    // Aggregate KPI attainment for this user. Numerator is LIFETIME activities
    // (across all months, all types) — matches the "Total" column on the
    // per-type scorecard so the headline percentage and the row totals reconcile.
    // Denominator: monthly path = sum(monthly KPI targets); weekly path =
    // sum(monthly KPI targets) × dayOfMonth ÷ 30 (pro-rated month-to-date).
    public double OverallKpiAttainmentPercent { get; set; }

    // Whether this user has at least one ActivityKpi assigned in the org.
    // When false the UI shows "No KPI assigned" instead of "0.0%".
    public bool HasKpi { get; set; }
    public int KpiTotalTarget { get; set; }
    public int KpiTotalActual { get; set; }

    /// <summary>
    /// Sum of this rep's monthly KPI targets (raw, unadjusted). Used together
    /// with <see cref="KpiAttainmentDayOfMonth"/> to render the breakdown line
    /// that explains how the attainment % was computed.
    /// </summary>
    public int KpiMonthlyTargetTotal { get; set; }

    /// <summary>
    /// Day-of-month used as the multiplier when pro-rating the monthly KPI to
    /// today (denominator = KpiMonthlyTargetTotal × this ÷ 30).
    /// </summary>
    public int KpiAttainmentDayOfMonth { get; set; }

    // Per-activity KPI rows (kept for detail views)
    public List<ActivityKpiAttainment> Kpis { get; set; } = new();

    /// <summary>
    /// Dynamic scorecard — one row per active organization-defined ActivityType.
    /// New consumers should iterate this list rather than reading the fixed
    /// Calls/Messages/Meetings fields above. Those legacy fields stay populated
    /// for backward compatibility with older email templates.
    /// </summary>
    public List<TeamActivityScorecardEntry> ActivityScorecard { get; set; } = new();

    // 2. Revenue Impact
    public decimal WonRevenue { get; set; }
    public decimal LostRevenue { get; set; }
    public decimal OpenPipeline { get; set; }

    /// <summary>
    /// All deals owned by this rep regardless of status (Open / Won / Lost / etc).
    /// Surfaced as a separate "Total Pipeline" line next to OpenPipeline so admins
    /// can see the rep's full book of business, not just the active pipeline.
    /// </summary>
    public decimal TotalPipelineAllStatuses { get; set; }

    // Share of team total — Won / Lost / Pipeline (0–100, 1 decimal)
    public double WonShareOfTeamPercent { get; set; }
    public double LostShareOfTeamPercent { get; set; }
    public double PipelineShareOfTeamPercent { get; set; }

    // 3. Productivity
    public int NewContacts { get; set; }
    public int NewProspects { get; set; }
    public int TasksCompleted { get; set; }
}

public class ActivityKpiAttainment
{
    public string ActivityType { get; set; } = string.Empty; // Call / Message / Meeting (legacy default) or any org-defined name
    public int Target { get; set; }
    public int Actual { get; set; }
    public double AttainmentPercent { get; set; }
}

/// <summary>
/// One row in the per-rep activity scorecard. Emitted dynamically — one entry
/// per currently-active ActivityType in the organization, so renaming or adding
/// types in the catalog flows straight into the weekly report without code changes.
/// </summary>
public class TeamActivityScorecardEntry
{
    public string ActivityType { get; set; } = string.Empty;
    public int? ActivityTypeId { get; set; }
    public string? Category { get; set; }

    public int Actual { get; set; }
    public int Target { get; set; }

    /// <summary>
    /// Full monthly KPI target as configured by the admin (unadjusted). Shown
    /// against the lifetime total on the left side of the scorecard so admins
    /// can compare cumulative effort to the full activity KPI.
    /// </summary>
    public int MonthlyTarget { get; set; }

    /// <summary>
    /// Lifetime count of this activity type by the rep — every activity ever
    /// logged (no time filter). Shown alongside the period-scoped Actual so
    /// admins can see both this week's effort and the rep's all-time volume.
    /// </summary>
    public int LifetimeActual { get; set; }

    /// <summary>actual / target × 100 (1 decimal). Zero when no target.</summary>
    public double AttainmentPercent { get; set; }

    /// <summary>actual / team-actual × 100 (1 decimal). Used when no target is set.</summary>
    public double SharePercent { get; set; }
}

// ── Report 2: Inactive / Stalled Deals Report ────────────────────────────────
// Open deals (not Won/Lost) owned by sales reps (admins/co-admins excluded),
// top 3 per rep, sorted with the stalest first (highest DaysSinceMovement).
public class InactiveDealReport
{
    public Guid DealId { get; set; }
    public string DealName { get; set; } = string.Empty;
    public int OwnerUserId { get; set; }
    public string Owner { get; set; } = string.Empty;

    /// <summary>Related contact's full name; falls back to company name; "—" when neither is set.</summary>
    public string Contact { get; set; } = "—";

    public decimal Value { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime? LastActivityDate { get; set; }
    public int ActivityCount { get; set; }
    public string Status { get; set; } = string.Empty;

    /// <summary>Most recent OpportunityHistory.CreatedAtUtc, or null when no history exists.</summary>
    public DateTime? LastMovementDate { get; set; }
    /// <summary>Days since the most recent movement (falls back to days since CreatedDate).</summary>
    public int DaysSinceMovement { get; set; }
}
