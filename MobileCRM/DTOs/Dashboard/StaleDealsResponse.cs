namespace MobileCRM.DTOs.Dashboard;

/// <summary>
/// Two complementary "needs attention" lists shown on the dashboard:
///   • NoActivity   — deals the current user owns that have never had an
///                    activity logged against them.
///   • StaleOpen    — deals the current user owns that are still Open
///                    (not Won / not Lost) and have had no activity movement
///                    in the last 3 days. "Movement" = the most recent of
///                    Activity.Timestamp or OpportunityHistory.CreatedAtUtc.
///                    Falls back to the deal's CreatedAtUtc when neither
///                    exists, so brand-new untouched deals also surface.
/// </summary>
public class StaleDealsResponse
{
    public List<StaleDealItem> NoActivity { get; set; } = new();
    public List<StaleDealItem> StaleOpen { get; set; } = new();
}

public class StaleDealItem
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? StageName { get; set; }
    public string? PersonName { get; set; }
    public string? CompanyName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    /// <summary>Last activity OR history-movement time; null when neither exists.</summary>
    public DateTime? LastActivityAtUtc { get; set; }
    /// <summary>Whole days since the last activity-or-history movement (or since creation if neither exists).</summary>
    public int DaysSinceLastMovement { get; set; }
}
