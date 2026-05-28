namespace MobileCRM.DTOs.Activities;

/// <summary>
/// Aggregated activity counts for a single organization, optionally scoped to
/// a date range. Populated by a single GROUP BY SQL query over
/// Activities JOIN Opportunities (OrganizationId is on Opportunity).
/// </summary>
public class ActivitySummaryResponse
{
    public int TotalActivities { get; set; }

    // Legacy fixed buckets — preserved for backward compat with existing consumers.
    public int CallCount { get; set; }
    public int MessageCount { get; set; }
    public int MeetingCount { get; set; }

    // Dynamic breakdown by every ActivityType the organization has used.
    // New consumers should iterate this list rather than reading the fixed properties above.
    public List<ActivityTypeCount> ByType { get; set; } = new();
}

public class ActivityTypeCount
{
    public string Type { get; set; } = string.Empty;
    public int Count { get; set; }
}
