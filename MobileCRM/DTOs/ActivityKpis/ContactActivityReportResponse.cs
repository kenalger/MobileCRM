namespace MobileCRM.DTOs.ActivityKpis;

public class ContactActivityReportRow
{
    public Guid PersonId { get; set; }
    public string PersonName { get; set; } = string.Empty;
    public string? CompanyName { get; set; }
    public int OpportunityCount { get; set; }
    public int TotalActivities { get; set; }

    // Legacy fixed buckets — preserved for backward compat with existing
    // report consumers. New consumers should iterate CountsByType instead.
    public int CallCount { get; set; }
    public int MessageCount { get; set; }
    public int MeetingCount { get; set; }

    /// <summary>
    /// Dynamic per-type breakdown. Keys are organization-defined ActivityType
    /// names (or legacy free-text type strings).
    /// </summary>
    public Dictionary<string, int> CountsByType { get; set; } = new();

    public DateTime? LastActivityAtUtc { get; set; }
}

public class ContactActivityReportResponse
{
    public List<ContactActivityReportRow> Rows { get; set; } = new();
    public int TotalContacts { get; set; }
    public int TotalActivities { get; set; }

    /// <summary>
    /// Distinct activity type names that appeared in the report — useful for
    /// rendering dynamic table column headers without hardcoding Call/Message/Meeting.
    /// </summary>
    public List<string> ActivityTypeNames { get; set; } = new();
}
