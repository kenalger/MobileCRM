using System.Net.Http.Json;
using System.Text.Json;
using MobileCRM.Models;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Graph Send API client. Mirrors <see cref="MetaGraphReader"/>'s token handling
/// (token as query param, same Graph version) and error decoding
/// (Scripts/meta-send-test.mjs). See <see cref="IMetaSendService"/>.
/// </summary>
public class MetaSendService : IMetaSendService
{
    private const string GraphVersion = "v21.0"; // keep in lockstep with MetaGraphReader
    private const string BaseUrl = "https://graph.facebook.com/" + GraphVersion;

    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<MetaSendService> _logger;

    public MetaSendService(IHttpClientFactory httpFactory, ILogger<MetaSendService> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
    }

    public async Task<string?> SendTextAsync(
        MetaPageConnection connection, string pageAccessToken, string recipientPsid, string text, CancellationToken ct)
    {
        var http = _httpFactory.CreateClient("Meta");
        var url = $"{BaseUrl}/{connection.PageId}/messages?access_token={Uri.EscapeDataString(pageAccessToken)}";
        var payload = new
        {
            recipient = new { id = recipientPsid },
            messaging_type = "RESPONSE", // a reply within the 24h window
            message = new { text },
        };

        try
        {
            using var res = await http.PostAsJsonAsync(url, payload, ct);
            var body = await res.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);

            if (!res.IsSuccessStatusCode || doc.RootElement.TryGetProperty("error", out _))
            {
                _logger.LogWarning(
                    "Meta send failed: page {PageId} psid {Psid} — {Error}",
                    connection.PageId, recipientPsid, ExplainGraphError(doc.RootElement, (int)res.StatusCode));
                return null;
            }

            return doc.RootElement.TryGetProperty("message_id", out var midEl) ? midEl.GetString() : null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Meta send error: page {PageId} psid {Psid}", connection.PageId, recipientPsid);
            return null;
        }
    }

    private static string ExplainGraphError(JsonElement root, int status)
    {
        if (!root.TryGetProperty("error", out var err))
            return $"Graph API error (HTTP {status}).";

        var code = err.TryGetProperty("code", out var c) && c.TryGetInt32(out var ci) ? ci : 0;
        var sub = err.TryGetProperty("error_subcode", out var s) && s.TryGetInt32(out var si) ? si : 0;
        var msg = err.TryGetProperty("message", out var mEl) ? mEl.GetString() : null;

        var hint = code switch
        {
            190 => " — Page token invalid/expired. Re-paste it via CRM → Facebook Page → Update credentials.",
            100 when sub == 2018001 => " — 'No matching user': PSID is not from this Page.",
            10 when sub == 2018278 => " — Outside the 24h window: the customer hasn't messaged within 24h (needs a message tag).",
            10 or 200 => " — Permissions: can only message admins/devs/testers until pages_messaging gets Advanced Access (App Review).",
            _ => string.Empty,
        };

        return $"Graph API error (code {code}{(sub != 0 ? $"/{sub}" : "")}): {msg}{hint}";
    }
}
