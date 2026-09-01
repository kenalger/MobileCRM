using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MobileCRM.Models;

namespace MobileCRM.Services.GoogleChat;

/// <summary>
/// Incoming-webhook notifier for Google Chat (path ① in
/// Skills/googlechatdealnotifications.md). Posts as a generic webhook to ONE
/// team space — no bot, no service account, no App Review. This is the in-API
/// equivalent of <c>Scripts/googlechat-new-leads.mjs</c>: same card format, but
/// fired synchronously from the Messenger lead flow instead of a polling script,
/// so it runs as part of the normal API deploy.
///
/// Card format mirrors the script's <c>formatLead()</c> and uses Google Chat
/// text markup (<c>*bold*</c>, <c>&lt;url|label&gt;</c> links).
/// </summary>
public class GoogleChatWebhookNotifier : IGoogleChatWebhookNotifier
{
    private static readonly Regex Placeholder = new(@"^(n/?a|none|null|-|—)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<GoogleChatWebhookNotifier> _log;
    private readonly string? _webhookUrl;
    private readonly string _webBaseUrl;

    public GoogleChatWebhookNotifier(IHttpClientFactory httpFactory, IConfiguration config, ILogger<GoogleChatWebhookNotifier> log)
    {
        _httpFactory = httpFactory;
        _log = log;
        _webhookUrl = config["GoogleChat:WebhookUrl"];
        _webBaseUrl = (config["GoogleChat:CrmWebBaseUrl"] ?? "https://crm.myvancloud.com").TrimEnd('/');
    }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(_webhookUrl);

    public async Task PostNewLeadAsync(Opportunity deal, Person person, string? ownerName, string source, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            _log.LogDebug("Google Chat webhook not configured — skipping new-lead post for deal {DealId}.", deal.Id);
            return;
        }

        try
        {
            var text = BuildCard(deal, person, ownerName, source);
            var client = _httpFactory.CreateClient("GoogleChat");
            var content = new StringContent(JsonSerializer.Serialize(new { text }), Encoding.UTF8, "application/json");

            var resp = await client.PostAsync(_webhookUrl, content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                _log.LogWarning("Google Chat webhook post failed ({Status}): {Body}", (int)resp.StatusCode, Trunc(body, 500));
            }
            else
            {
                _log.LogInformation("Google Chat webhook: posted new lead for deal {DealId}.", deal.Id);
            }
        }
        catch (Exception ex)
        {
            // Never let a Chat failure break the Messenger ingestion that triggered it.
            _log.LogWarning(ex, "Google Chat webhook post for deal {DealId} threw — ignored.", deal.Id);
        }
    }

    private string BuildCard(Opportunity deal, Person person, string? ownerName, string source)
    {
        var contact = $"{Clean(person.FirstName)} {Clean(person.LastName)}".Trim();
        if (string.IsNullOrWhiteSpace(contact)) contact = "Unknown contact";
        var owner = string.IsNullOrWhiteSpace(ownerName) ? "Unassigned" : ownerName!.Trim();

        var sb = new StringBuilder();
        sb.Append("🟢 *New lead* — ").Append(string.IsNullOrWhiteSpace(source) ? "Facebook / Messenger" : source).Append('\n');
        sb.Append("*Deal:* ").Append(string.IsNullOrWhiteSpace(deal.Name) ? "(untitled)" : deal.Name).Append('\n');

        var who = "*Contact:* " + contact;
        var company = Clean(person.CompanyName);
        if (company != null) who += $" ({company})";
        sb.Append(who).Append('\n');

        var reach = new List<string>();
        var phone = Clean(person.Phone);
        var email = Clean(person.Email);
        if (phone != null) reach.Add("📞 " + phone);
        if (email != null) reach.Add("✉️ " + email);
        if (reach.Count > 0) sb.Append(string.Join("   ", reach)).Append('\n');

        sb.Append("*Owner:* ").Append(owner);
        if (deal.Amount != 0) sb.Append("   *Amount:* ₱").Append(deal.Amount.ToString("N2"));
        sb.Append('\n');

        sb.Append($"<{_webBaseUrl}/opportunities/{deal.Id}|Open deal in CRM>");
        return sb.ToString();
    }

    // Treat blanks and common placeholder strings ("N/A", "-", "none") as empty
    // (same rule as the script's clean()).
    private static string? Clean(string? v)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        var s = v.Trim();
        return Placeholder.IsMatch(s) ? null : s;
    }

    private static string Trunc(string? s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max]);
}
