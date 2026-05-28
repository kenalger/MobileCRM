using MobileCRM.DTOs.Opportunities;
using MobileCRM.DTOs.People;

namespace MobileCRM.DTOs.Dashboard;

public class MyDataResponse
{
    public List<PersonResponse> People { get; set; } = new();
    public List<OpportunityResponse> Opportunities { get; set; } = new();
}
