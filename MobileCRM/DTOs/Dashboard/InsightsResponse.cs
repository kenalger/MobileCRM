namespace MobileCRM.DTOs.Dashboard;

public class InsightsResponse
{
    public int TotalContacts { get; set; }
    public int ActiveContacts { get; set; }
    public int InactiveContacts { get; set; }
    public int NewContactsLast30Days { get; set; }

    public int TotalProspects { get; set; }
    public List<StatusBreakdown> ProspectsByStatus { get; set; } = new();
    public List<RatingBreakdown> ProspectsByRating { get; set; } = new();

    public decimal TotalPipelineValue { get; set; }
    public decimal WonValue { get; set; }
    public decimal LostValue { get; set; }
    public decimal OpenValue { get; set; }

    public int TotalMembers { get; set; }

    public List<MemberInsight> MemberInsights { get; set; } = new();

    // ── Movement of Sales Representative — derived from OpportunityHistory ──
    /// <summary>Total history entries logged in the period (any Type).</summary>
    public int MovementOfSalesRepresentative { get; set; }
    /// <summary>Sales-stage movements (Type == "StageChanged") in the period.</summary>
    public int StageMovements { get; set; }
    /// <summary>Activities logged (Type == "ActivityAdded") in the period.</summary>
    public int ActivitiesLogged { get; set; }
}

public class MemberInsight
{
    public int UserId { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public int ContactsCount { get; set; }
    public int ProspectsCount { get; set; }
    public decimal PipelineValue { get; set; }
    public decimal WonValue { get; set; }
    public decimal LostValue { get; set; }
}

public class StatusBreakdown
{
    public string Status { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal TotalAmount { get; set; }
}

public class RatingBreakdown
{
    public string Rating { get; set; } = string.Empty;
    public int Count { get; set; }
    public decimal TotalAmount { get; set; }
}
