using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.ClaudeInsights;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/claude-insights")]
[Authorize]
[RequireOrganization]
public class ClaudeInsightsController : ControllerBase
{
    private readonly IClaudeService _claudeService;
    private readonly ICurrentUser _currentUser;

    public ClaudeInsightsController(IClaudeService claudeService, ICurrentUser currentUser)
    {
        _claudeService = claudeService;
        _currentUser = currentUser;
    }

    /// <summary>Summarize a prospect/opportunity.</summary>
    [HttpPost("summarize/{opportunityId:guid}")]
    public async Task<IActionResult> Summarize(Guid opportunityId)
    {
        var result = await _claudeService.SummarizeOpportunityAsync(opportunityId, GetOrgId());
        return Ok(new ClaudeInsightsResponse { Result = result });
    }

    /// <summary>Draft a follow-up email for a prospect.</summary>
    [HttpPost("draft-email/{opportunityId:guid}")]
    public async Task<IActionResult> DraftEmail(Guid opportunityId)
    {
        var result = await _claudeService.DraftEmailAsync(opportunityId, GetOrgId());
        return Ok(new ClaudeInsightsResponse { Result = result });
    }

    /// <summary>Auto-score and categorize a prospect as a lead.</summary>
    [HttpPost("score-lead/{opportunityId:guid}")]
    public async Task<IActionResult> ScoreLead(Guid opportunityId)
    {
        var result = await _claudeService.ScoreLeadAsync(opportunityId, GetOrgId());
        return Ok(new ClaudeInsightsResponse { Result = result });
    }

    /// <summary>Sales chatbot — general AI assistant for the sales team.</summary>
    [HttpPost("chat")]
    public async Task<IActionResult> Chat([FromBody] ChatRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            return BadRequest(new { message = "Message is required." });

        var result = await _claudeService.ChatAsync(request.Message, request.History, GetOrgId());
        return Ok(new ClaudeInsightsResponse { Result = result });
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}
