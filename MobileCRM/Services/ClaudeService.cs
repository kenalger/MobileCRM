using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.ClaudeInsights;

namespace MobileCRM.Services;

public class ClaudeService : IClaudeService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IConfiguration _configuration;
    private readonly AppDbContext _context;

    private const string ApiUrl = "https://api.anthropic.com/v1/messages";
    private const string ModelId = "claude-sonnet-4-6";

    public ClaudeService(IHttpClientFactory httpClientFactory, IConfiguration configuration, AppDbContext context)
    {
        _httpClientFactory = httpClientFactory;
        _configuration = configuration;
        _context = context;
    }

    public async Task<string> SummarizeOpportunityAsync(Guid opportunityId, int organizationId)
    {
        var context = await BuildOpportunityContextAsync(opportunityId, organizationId);
        if (context == null) return "Prospect not found.";

        var prompt = "You are a CRM sales assistant. Summarize the following prospect/opportunity in 3-5 concise bullet points.\n" +
            "Focus on: deal value, current status, key contact details, recent activity, and next recommended action.\n\n" +
            context + "\n\n" +
            "Provide a clear, actionable summary for the salesperson.";

        return await SendMessageAsync(prompt);
    }

    public async Task<string> DraftEmailAsync(Guid opportunityId, int organizationId)
    {
        var context = await BuildOpportunityContextAsync(opportunityId, organizationId);
        if (context == null) return "Prospect not found.";

        var prompt = "You are a professional sales email writer. Draft a concise follow-up email for this prospect.\n" +
            "The email should be friendly, personalized based on the prospect details, and include a clear call-to-action.\n" +
            "Keep it under 150 words. Output only the email (subject line + body), no explanations.\n\n" +
            context;

        return await SendMessageAsync(prompt);
    }

    public async Task<string> ScoreLeadAsync(Guid opportunityId, int organizationId)
    {
        var context = await BuildOpportunityContextAsync(opportunityId, organizationId);
        if (context == null) return "Prospect not found.";

        var prompt = "You are a sales intelligence analyst. Based on the prospect data below, provide:\n" +
            "1. A lead score from 0-100 with brief justification\n" +
            "2. A category: Hot / Warm / Cold — with reasoning\n" +
            "3. Top 2-3 risk factors\n" +
            "4. Top 2-3 buying signals\n" +
            "5. Recommended next action\n\n" +
            "Be concise and data-driven.\n\n" +
            context;

        return await SendMessageAsync(prompt);
    }

    public async Task<string> ChatAsync(string message, List<ChatMessage>? history, int organizationId)
    {
        var systemPrompt = "You are an intelligent CRM sales assistant for a sales team.\n" +
            "You help salespeople with prospect management, deal strategy, email writing, and sales coaching.\n" +
            "You have access to this organization's CRM data. Be concise, practical, and helpful.\n" +
            $"Today's date is {DateTime.UtcNow:yyyy-MM-dd}.";

        return await SendMessageAsync(message, systemPrompt, history);
    }

    // ── Private helpers ──────────────────────────────────────────────────────

    private async Task<string?> BuildOpportunityContextAsync(Guid opportunityId, int organizationId)
    {
        var opp = await _context.Opportunities
            .Include(o => o.Person)
            .Include(o => o.SalesStageNav)
            .Include(o => o.OwnerUser)
            .FirstOrDefaultAsync(o => o.Id == opportunityId && o.OrganizationId == organizationId);

        if (opp == null) return null;

        // Same union as the deal timeline — the AI context should see the
        // contact's pre-deal history, which is often the only interaction
        // record on a freshly created deal.
        var activities = await _context.Activities
            .Where(a => a.OpportunityId == opportunityId
                || (opp.PersonId != null && a.OpportunityId == null && a.PersonId == opp.PersonId))
            .OrderByDescending(a => a.Timestamp)
            .Take(5)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("PROSPECT DETAILS:");
        sb.AppendLine($"- Name: {opp.Name}");
        sb.AppendLine($"- Product/Service: {opp.Item}");
        sb.AppendLine($"- Deal Value: ₱{opp.Amount:N2}");
        sb.AppendLine($"- Status: {opp.Status}");
        sb.AppendLine($"- Rating: {opp.Rating}");
        sb.AppendLine($"- Sales Stage: {opp.SalesStageNav?.Name ?? "Not set"}");
        sb.AppendLine($"- Owner: {opp.OwnerUser?.FirstName} {opp.OwnerUser?.LastName}");

        if (!string.IsNullOrWhiteSpace(opp.Description))
            sb.AppendLine($"- Description: {opp.Description}");

        if (opp.ExpectedCloseDateUtc.HasValue)
            sb.AppendLine($"- Expected Close: {opp.ExpectedCloseDateUtc.Value:yyyy-MM-dd}");

        if (!string.IsNullOrWhiteSpace(opp.CloseReason))
            sb.AppendLine($"- Close Reason: {opp.CloseReason}");

        sb.AppendLine($"- Created: {opp.CreatedAtUtc:yyyy-MM-dd}");
        sb.AppendLine($"- Last Updated: {opp.UpdatedAtUtc:yyyy-MM-dd}");

        if (opp.Person != null)
        {
            sb.AppendLine();
            sb.AppendLine("CONTACT:");
            sb.AppendLine($"- Name: {opp.Person.FirstName} {opp.Person.LastName}");
            sb.AppendLine($"- Email: {opp.Person.Email}");
            if (!string.IsNullOrWhiteSpace(opp.Person.Phone))
                sb.AppendLine($"- Phone: {opp.Person.Phone}");
            if (!string.IsNullOrWhiteSpace(opp.Person.CompanyName))
                sb.AppendLine($"- Company: {opp.Person.CompanyName}");
        }

        if (activities.Any())
        {
            sb.AppendLine();
            sb.AppendLine("RECENT ACTIVITIES (latest 5):");
            foreach (var a in activities)
                sb.AppendLine($"- [{a.Timestamp:yyyy-MM-dd}] {a.Type}: {a.Subject}");
        }

        return sb.ToString();
    }

    private async Task<string> SendMessageAsync(
        string userMessage,
        string? systemPrompt = null,
        List<ChatMessage>? history = null)
    {
        var apiKey = _configuration["AnthropicSettings:ApiKey"];
        if (string.IsNullOrWhiteSpace(apiKey))
            return "Anthropic API key is not configured. Please add it to appsettings.";

        var client = _httpClientFactory.CreateClient("Anthropic");

        // Build messages array
        var messages = new List<object>();
        if (history != null)
        {
            foreach (var h in history)
                messages.Add(new { role = h.Role, content = h.Content });
        }
        messages.Add(new { role = "user", content = userMessage });

        var requestBody = new Dictionary<string, object>
        {
            ["model"] = ModelId,
            ["max_tokens"] = 1024,
            ["messages"] = messages
        };

        if (!string.IsNullOrWhiteSpace(systemPrompt))
            requestBody["system"] = systemPrompt;

        var json = JsonSerializer.Serialize(requestBody);
        var request = new HttpRequestMessage(HttpMethod.Post, ApiUrl)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("x-api-key", apiKey);
        request.Headers.Add("anthropic-version", "2023-06-01");

        var response = await client.SendAsync(request);
        var responseBody = await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
            return $"AI service error: {response.StatusCode}. Please try again.";

        using var doc = JsonDocument.Parse(responseBody);
        var text = doc.RootElement
            .GetProperty("content")[0]
            .GetProperty("text")
            .GetString();

        return text ?? "No response from AI.";
    }
}
