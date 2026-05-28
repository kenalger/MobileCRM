using MobileCRM.DTOs.ClaudeInsights;

namespace MobileCRM.Services;

public interface IClaudeService
{
    Task<string> SummarizeOpportunityAsync(Guid opportunityId, int organizationId);
    Task<string> DraftEmailAsync(Guid opportunityId, int organizationId);
    Task<string> ScoreLeadAsync(Guid opportunityId, int organizationId);
    Task<string> ChatAsync(string message, List<ChatMessage>? history, int organizationId);
}
