namespace MobileCRM.DTOs.Dashboard;

/// <summary>
/// Compact payload for the Admin/Supervisor dashboard landing.
/// One round-trip serves the YTD/MTD revenue tiles, the org-wide
/// active-deal count, and the top-10 leaderboard.
/// </summary>
public class AdminLandingResponse
{
    /// <summary>Sum of <c>Won</c> deal amounts for deals created since Jan 1 of the current year (UTC).</summary>
    public decimal YtdRevenue { get; set; }

    /// <summary>Sum of <c>Won</c> deal amounts for deals created since the 1st of the current month (UTC).</summary>
    public decimal MtdRevenue { get; set; }

    /// <summary>Org-wide count of deals whose status is anything other than <c>Won</c> or <c>Lost</c>.</summary>
    public int TotalActiveDeals { get; set; }

    /// <summary>Top 10 sellers by won value (excludes Admins/Supervisors and disabled accounts).</summary>
    public List<LeaderboardMember> TopMembers { get; set; } = new();
}

public class LeaderboardMember
{
    public int UserId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public decimal WonValue { get; set; }
    public decimal PipelineValue { get; set; }
    public int ProspectsCount { get; set; }
}
