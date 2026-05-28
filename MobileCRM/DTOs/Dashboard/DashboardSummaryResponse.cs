namespace MobileCRM.DTOs.Dashboard;

public class DashboardSummaryResponse
{
    public int PeopleCount { get; set; }
    public int? PeopleChange { get; set; }
    public int OpportunitiesCount { get; set; }
    public int? OpportunitiesChange { get; set; }
    public decimal ActiveOpportunitiesAmount { get; set; }
}
