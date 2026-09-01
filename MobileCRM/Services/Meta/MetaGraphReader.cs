using System.Text.Json;
using MobileCRM.Models;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Graph API conversation reader. See <see cref="IMetaGraphReader"/>.
///
/// The token is passed as a query-string parameter (never a header) to match
/// the Send-API test script and keep it out of header logs. Pagination is
/// followed at both levels — conversations (<c>paging.next</c>) and messages
/// within a conversation — bounded by the caps below so a very large Page
/// can't fan out unbounded in a single pass. Idempotency lives in the
/// pipeline (each message's stable Graph id), so a truncated pass is simply
/// finished by the next sync.
/// </summary>
public class MetaGraphReader : IMetaGraphReader
{
    // Matches Scripts/meta-send-test.mjs. Bump in lockstep if the API version moves.
    private const string GraphVersion = "v21.0";
    private const string BaseUrl = "https://graph.facebook.com/" + GraphVersion;

    private const int ConversationPageSize = 50;
    private const int MessagePageSize = 50;
    private const int MaxConversations = 500;          // safety cap per pass
    private const int MaxMessagesPerConversation = 1000;

    private readonly IHttpClientFactory _httpFactory;
    private readonly IMetaLeadService _leadService;
    private readonly IMetaAutoReplyService _autoReply;
    private readonly ILogger<MetaGraphReader> _logger;

    public MetaGraphReader(
        IHttpClientFactory httpFactory,
        IMetaLeadService leadService,
        IMetaAutoReplyService autoReply,
        ILogger<MetaGraphReader> logger)
    {
        _httpFactory = httpFactory;
        _leadService = leadService;
        _autoReply = autoReply;
        _logger = logger;
    }

    public async Task<MetaSyncResult> SyncConnectionAsync(
        MetaPageConnection connection, string pageAccessToken, CancellationToken ct)
    {
        var http = _httpFactory.CreateClient("Meta");

        var conversationsScanned = 0;
        var messagesIngested = 0;

        // Nested-field expansion: pull the first page of messages inline with
        // each conversation, plus the participant list (for the PSID + name).
        var fields =
            $"participants,updated_time,messages.limit({MessagePageSize})" +
            "{id,message,from,created_time,attachments}";
        var url =
            $"{BaseUrl}/{connection.PageId}/conversations" +
            $"?platform=messenger&limit={ConversationPageSize}" +
            $"&fields={Uri.EscapeDataString(fields)}" +
            $"&access_token={Uri.EscapeDataString(pageAccessToken)}";

        while (!string.IsNullOrEmpty(url) && conversationsScanned < MaxConversations)
        {
            using var doc = await GetAsync(http, url, ct);
            var root = doc.RootElement;

            if (!root.TryGetProperty("data", out var conversations) ||
                conversations.ValueKind != JsonValueKind.Array)
                break;

            foreach (var conv in conversations.EnumerateArray())
            {
                if (conversationsScanned >= MaxConversations) break;
                conversationsScanned++;

                var (psid, senderName) = ResolveSender(conv, connection.PageId);
                messagesIngested += await IngestConversationMessagesAsync(
                    http, connection, pageAccessToken, conv, psid, senderName, ct);
            }

            url = NextPageUrl(root);
        }

        _logger.LogInformation(
            "Meta sync: org {OrgId} page {PageId} — scanned {Convos} conversation(s), ingested {Msgs} inbound message(s).",
            connection.OrganizationId, connection.PageId, conversationsScanned, messagesIngested);

        return new MetaSyncResult(conversationsScanned, messagesIngested);
    }

    /// <summary>
    /// Ingests inbound messages for one conversation, following message-level
    /// paging up to the per-conversation cap. Messages are sorted oldest-first
    /// so the conversation's "last message" metadata ends on the newest one.
    /// </summary>
    private async Task<int> IngestConversationMessagesAsync(
        HttpClient http, MetaPageConnection connection, string pageAccessToken, JsonElement conv,
        string? psid, string? senderName, CancellationToken ct)
    {
        // Collect raw message elements (with their next-page URL) up to the cap.
        var collected = new List<JsonElement>();
        string? messagesUrl = null;

        if (conv.TryGetProperty("messages", out var messages))
        {
            AppendMessages(messages, collected);
            messagesUrl = NextPageUrl(messages);
        }

        while (!string.IsNullOrEmpty(messagesUrl) && collected.Count < MaxMessagesPerConversation)
        {
            using var page = await GetAsync(http, messagesUrl, ct);
            AppendMessages(page.RootElement, collected);
            messagesUrl = NextPageUrl(page.RootElement);
        }

        // Oldest first so each ingest advances LastMessageAtUtc monotonically.
        // Recency gate: drop anything older than the connection's lead cutoff so a
        // full-history backfill doesn't flood the CRM (the pipeline enforces this
        // too; filtering here also avoids the per-message DB round-trips).
        var ordered = collected
            .Select(ParseMessage)
            .Where(m => m != null)
            .Select(m => m!.Value)
            .Where(m => m.SentAtUtc >= connection.LeadCutoffUtc)
            .OrderBy(m => m.SentAtUtc)
            .ToList();

        var ingested = 0;
        foreach (var m in ordered)
        {
            var isOutbound = m.FromId == connection.PageId;

            // The conversation key is ALWAYS the customer's PSID (the non-Page
            // participant). Inbound: that's also the message sender. Outbound:
            // `from` is the Page, so use the resolved conversation PSID.
            var convoPsid = psid ?? (isOutbound ? null : m.FromId);
            if (string.IsNullOrEmpty(convoPsid))
                continue; // can't attribute this message to a customer thread

            try
            {
                if (isOutbound)
                {
                    // The Page's own reply (sales side) — mirror it, attributed
                    // to the Page; never creates a Person/deal.
                    await _leadService.IngestOutboundMessageAsync(
                        connection, convoPsid, m.Id, m.Text, m.AttachmentsJson, m.SentAtUtc, ct,
                        m.FromName ?? connection.PageName);
                }
                else
                {
                    await _leadService.IngestInboundMessageAsync(
                        connection, convoPsid, m.Id, m.Text, m.AttachmentsJson, m.SentAtUtc, ct,
                        senderName ?? m.FromName);
                }
                ingested++;
            }
            catch (Exception ex)
            {
                // One bad message must not abort the whole sync.
                _logger.LogError(ex,
                    "Meta sync: failed to ingest message {Mid} for page {PageId}.",
                    m.Id, connection.PageId);
            }
        }

        // After mirroring the thread, let the auto-reply bot decide whether to
        // respond to the customer's most recent message. No-op unless enabled;
        // self-contained and never throws into the sync.
        if (ordered.Count > 0 && !string.IsNullOrEmpty(psid))
        {
            var lm = ordered[^1];
            await _autoReply.MaybeReplyAsync(
                connection, pageAccessToken, psid!, senderName,
                new MetaLastMessage(lm.FromId != connection.PageId, lm.Id, lm.Text, lm.SentAtUtc), ct);
        }

        return ingested;
    }

    private static void AppendMessages(JsonElement messagesEnvelope, List<JsonElement> sink)
    {
        if (messagesEnvelope.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in data.EnumerateArray())
                sink.Add(m.Clone()); // clone — the owning JsonDocument is disposed per page
        }
    }

    /// <summary>The PSID + display name of the non-Page participant.</summary>
    private static (string? Psid, string? Name) ResolveSender(JsonElement conv, string pageId)
    {
        if (conv.TryGetProperty("participants", out var participants) &&
            participants.TryGetProperty("data", out var pData) &&
            pData.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in pData.EnumerateArray())
            {
                var id = p.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
                if (string.IsNullOrEmpty(id) || id == pageId) continue;
                var name = p.TryGetProperty("name", out var nameEl) ? nameEl.GetString() : null;
                return (id, string.IsNullOrWhiteSpace(name) ? null : name);
            }
        }
        return (null, null);
    }

    private static ParsedMessage? ParseMessage(JsonElement m)
    {
        var id = m.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        if (string.IsNullOrEmpty(id)) return null;

        var text = m.TryGetProperty("message", out var txtEl) ? txtEl.GetString() : null;

        string? fromId = null, fromName = null;
        if (m.TryGetProperty("from", out var from))
        {
            fromId = from.TryGetProperty("id", out var fid) ? fid.GetString() : null;
            fromName = from.TryGetProperty("name", out var fname) ? fname.GetString() : null;
        }

        string? attachmentsJson = null;
        if (m.TryGetProperty("attachments", out var att) && att.ValueKind != JsonValueKind.Null)
            attachmentsJson = att.GetRawText();

        var sentAtUtc = DateTime.UtcNow;
        if (m.TryGetProperty("created_time", out var ctEl) &&
            ctEl.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(ctEl.GetString(), out var dto))
            sentAtUtc = dto.UtcDateTime;

        return new ParsedMessage(id, text, fromId, fromName, attachmentsJson, sentAtUtc);
    }

    private static string? NextPageUrl(JsonElement envelope) =>
        envelope.TryGetProperty("paging", out var paging) &&
        paging.TryGetProperty("next", out var next) &&
        next.ValueKind == JsonValueKind.String
            ? next.GetString()
            : null;

    /// <summary>GET + parse, decoding Graph error bodies into a clear message.</summary>
    private static async Task<JsonDocument> GetAsync(HttpClient http, string url, CancellationToken ct)
    {
        using var res = await http.GetAsync(url, ct);
        var body = await res.Content.ReadAsStringAsync(ct);

        JsonDocument doc;
        try { doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body); }
        catch (JsonException) { throw new InvalidOperationException($"Graph API returned non-JSON (HTTP {(int)res.StatusCode})."); }

        if (!res.IsSuccessStatusCode || doc.RootElement.TryGetProperty("error", out _))
        {
            var message = ExplainGraphError(doc.RootElement, (int)res.StatusCode);
            doc.Dispose();
            throw new InvalidOperationException(message);
        }

        return doc;
    }

    /// <summary>Mirrors the error decoding in Scripts/meta-send-test.mjs.</summary>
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
            10 or 200 => " — Permissions: reading conversations needs an admin/dev/tester role until pages_messaging gets Advanced Access (App Review).",
            100 when sub == 2018001 => " — 'No matching user': PSID is not from this Page.",
            _ => string.Empty,
        };

        return $"Graph API error (code {code}{(sub != 0 ? $"/{sub}" : "")}): {msg}{hint}";
    }

    private readonly record struct ParsedMessage(
        string Id, string? Text, string? FromId, string? FromName, string? AttachmentsJson, DateTime SentAtUtc);
}
