namespace MobileCRM.DTOs.Dashboard;

/// <summary>
/// Full performance breakdown for a single sales-rep within the caller's organization.
/// Returned by GET /api/dashboard/member-performance/{userId}.
/// All collections are real database rows scoped to (organizationId, userId).
/// </summary>
public class MemberPerformanceResponse
{
    public int UserId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;

    public int ContactsCount { get; set; }
    public int ActiveContactsCount { get; set; }
    public int ProspectsCount { get; set; }
    public decimal PipelineValue { get; set; }
    public decimal WonValue { get; set; }
    public decimal LostValue { get; set; }

    public List<MemberContact> Contacts { get; set; } = new();
    public List<MemberDeal> Deals { get; set; } = new();
    public List<MonthlyRevenuePoint> MonthlyClosedRevenue { get; set; } = new();
    public List<StagePerformance> Stages { get; set; } = new();
    public List<LossReasonBreakdown> LossReasons { get; set; } = new();
    public List<MemberRecentActivity> RecentActivities { get; set; } = new();
}

public class MemberRecentActivity
{
    public int Id { get; set; }
    public string Type { get; set; } = string.Empty;
    public string? ActivityTypeName { get; set; }
    public string? ActivityTypeCategory { get; set; }
    public string? Subject { get; set; }
    public DateTime Timestamp { get; set; }

    // Nullable: a contact-level activity (logged before the contact had any
    // deal) has no opportunity. OpportunityName is null in that case and the
    // row is identified by PersonName instead.
    public Guid? OpportunityId { get; set; }
    public string? OpportunityName { get; set; }
    public string? PersonName { get; set; }
    public string? PersonCompanyName { get; set; }
    public string? Location { get; set; }
}

public class MemberContact
{
    public Guid Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? CompanyName { get; set; }
    public bool IsActive { get; set; }
    /// <summary>Most-recent activity timestamp across this contact's deals (UTC), or contact CreatedAtUtc when no activities exist.</summary>
    public DateTime LastContactedAtUtc { get; set; }
    /// <summary>Activity rows logged against this contact's deals.</summary>
    public int Interactions { get; set; }
}

public class MemberDeal
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? CompanyName { get; set; }
    public string? PersonName { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Rating { get; set; } = "Cold";
    public string? StageName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    /// <summary>For Won/Lost: when status last transitioned. For Open: null.</summary>
    public DateTime? ClosedAtUtc { get; set; }
    /// <summary>Days between created and closed (only for closed deals).</summary>
    public int? CycleDays { get; set; }
    /// <summary>Latest activity timestamp logged against this deal, or null if none.</summary>
    public DateTime? LastActivityAtUtc { get; set; }
    public string? CloseReason { get; set; }
}

public class MonthlyRevenuePoint
{
    /// <summary>Period label in the format "Jan", "Feb", etc.</summary>
    public string Period { get; set; } = string.Empty;
    /// <summary>First-of-month UTC date for ordering.</summary>
    public DateTime MonthStartUtc { get; set; }
    public decimal Value { get; set; }
    public int Count { get; set; }
}

public class StagePerformance
{
    public int? StageId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Value { get; set; }
    /// <summary>Percentage (0-100) of deals carried over from previous stage. 100 for the first stage.</summary>
    public int Conversion { get; set; }
}

public class LossReasonBreakdown
{
    public string Reason { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal Value { get; set; }
}
