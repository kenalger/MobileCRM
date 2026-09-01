using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;
using MobileCRM.Services.Meta;

namespace MobileCRM.Controllers;

/// <summary>
/// Inbound Meta (Messenger) webhook. Anonymous — Meta is unauthenticated, so
/// we verify the GET subscription handshake against a known verify token and
/// every POST against X-Hub-Signature-256 (per-org App Secret). Always returns
/// 200 fast on the happy path so Meta doesn't disable the webhook on retries.
/// See Skills/meta.md §3.
/// </summary>
[ApiController]
[Route("api/meta/webhook")]
[AllowAnonymous]
public class MetaWebhookController : ControllerBase
{
    private readonly IMetaRepository _repo;
    private readonly IMetaLeadService _leadService;
    private readonly IMetaAutoReplyService _autoReply;
    private readonly IConnectionCrypto _crypto;
    private readonly ILogger<MetaWebhookController> _logger;

    public MetaWebhookController(
        IMetaRepository repo,
        IMetaLeadService leadService,
        IMetaAutoReplyService autoReply,
        IConnectionCrypto crypto,
        ILogger<MetaWebhookController> logger)
    {
        _repo = repo;
        _leadService = leadService;
        _autoReply = autoReply;
        _crypto = crypto;
        _logger = logger;
    }

    /// <summary>Meta subscription verification handshake.</summary>
    [HttpGet]
    public async Task<IActionResult> Verify(CancellationToken ct)
    {
        var mode = Request.Query["hub.mode"].ToString();
        var verifyToken = Request.Query["hub.verify_token"].ToString();
        var challenge = Request.Query["hub.challenge"].ToString();

        if (mode != "subscribe" || string.IsNullOrEmpty(verifyToken))
            return Forbid();

        var conn = await _repo.GetConnectionByVerifyTokenAsync(verifyToken, ct);
        if (conn == null)
            return Forbid();

        return Content(challenge, "text/plain");
    }

    /// <summary>Inbound message delivery.</summary>
    [HttpPost]
    public async Task<IActionResult> Receive(CancellationToken ct)
    {
        // Read the RAW body — the HMAC must be computed over the exact bytes
        // Meta signed, before any model binding.
        string body;
        using (var reader = new StreamReader(Request.Body, Encoding.UTF8))
            body = await reader.ReadToEndAsync();

        if (string.IsNullOrWhiteSpace(body))
            return Ok();

        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException) { return Ok(); }

        using (doc)
        {
            if (!doc.RootElement.TryGetProperty("entry", out var entries) ||
                entries.ValueKind != JsonValueKind.Array || entries.GetArrayLength() == 0)
                return Ok();

            // Resolve the connection from the first entry's Page id, then verify
            // the signature against that connection's App Secret.
            var firstPageId = entries[0].TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            if (string.IsNullOrEmpty(firstPageId))
                return Ok();

            var conn = await _repo.GetConnectionByPageIdAsync(firstPageId, ct);
            if (conn == null || conn.Status != "active")
                return Ok(); // not our page (or disconnected) — acknowledge & ignore.

            if (!VerifySignature(conn.AppSecretCiphertext, body))
            {
                _logger.LogWarning("Meta webhook: signature mismatch for page {PageId}", firstPageId);
                return Unauthorized();
            }

            foreach (var entry in entries.EnumerateArray())
            {
                var pageId = entry.TryGetProperty("id", out var pid) ? pid.GetString() : null;
                if (string.IsNullOrEmpty(pageId)) continue;

                // Each entry could (in theory) target a different page; resolve
                // per entry but reuse the already-verified connection when same.
                var entryConn = pageId == conn.PageId
                    ? conn
                    : await _repo.GetConnectionByPageIdAsync(pageId, ct);
                if (entryConn == null || entryConn.Status != "active") continue;

                if (!entry.TryGetProperty("messaging", out var messaging) ||
                    messaging.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var ev in messaging.EnumerateArray())
                {
                    try { await ProcessEvent(entryConn, ev, ct); }
                    catch (Exception ex)
                    {
                        // Never fail the whole webhook on one bad event — Meta
                        // would retry the entire batch.
                        _logger.LogError(ex, "Meta webhook: failed to process an event for page {PageId}", pageId);
                    }
                }
            }
        }

        return Ok();
    }

    private async Task ProcessEvent(Models.MetaPageConnection conn, JsonElement ev, CancellationToken ct)
    {
        // Handle message events only (skip delivery/read receipts, postbacks).
        if (!ev.TryGetProperty("message", out var msg)) return;

        // is_echo = the Page's OWN reply (sales side). We record these as
        // outbound so the deal activity shows both sides — but only when the
        // app is subscribed to the `message_echoes` field in the Meta dashboard.
        var isEcho = msg.TryGetProperty("is_echo", out var echo) && echo.ValueKind == JsonValueKind.True;

        var mid = msg.TryGetProperty("mid", out var midEl) ? midEl.GetString() : null;
        var text = msg.TryGetProperty("text", out var textEl) ? textEl.GetString() : null;
        string? attachmentsJson = null;
        if (msg.TryGetProperty("attachments", out var att) && att.ValueKind == JsonValueKind.Array)
            attachmentsJson = att.GetRawText();

        var sentAtUtc = ev.TryGetProperty("timestamp", out var tsEl) && tsEl.TryGetInt64(out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime
            : DateTime.UtcNow;

        if (isEcho)
        {
            // On an echo, the customer is the RECIPIENT (sender is the Page).
            var recipientPsid = ev.TryGetProperty("recipient", out var recipient) &&
                                 recipient.TryGetProperty("id", out var rid)
                ? rid.GetString()
                : null;
            if (string.IsNullOrEmpty(recipientPsid)) return;

            await _leadService.IngestOutboundMessageAsync(
                conn, recipientPsid, mid, text, attachmentsJson, sentAtUtc, ct, conn.PageName);
            return;
        }

        // Inbound user message: the customer is the SENDER.
        var psid = ev.TryGetProperty("sender", out var sender) && sender.TryGetProperty("id", out var sid)
            ? sid.GetString()
            : null;
        if (string.IsNullOrEmpty(psid)) return;

        await _leadService.IngestInboundMessageAsync(conn, psid, mid, text, attachmentsJson, sentAtUtc, ct);

        // Reply in real time on this live inbound message (instead of waiting for
        // the 15-min Graph poller). MaybeReplyAsync is self-contained: it re-checks
        // its own gates (enabled, human-takeover, 24h window, idempotency by mid)
        // and never throws into the webhook. Skipped if the token can't be decrypted.
        string? token = null;
        try { token = _crypto.Unprotect(conn.PageAccessTokenCiphertext); }
        catch { _logger.LogWarning("Meta webhook: token decrypt failed for page {PageId} — auto-reply skipped.", conn.PageId); }
        if (token != null)
        {
            await _autoReply.MaybeReplyAsync(
                conn, token, psid, null,
                new MetaLastMessage(IsInbound: true, mid, text, sentAtUtc), ct);
        }
    }

    /// <summary>Constant-time verify of X-Hub-Signature-256 = sha256=HMAC(appSecret, rawBody).</summary>
    private bool VerifySignature(string appSecretCiphertext, string body)
    {
        var header = Request.Headers["X-Hub-Signature-256"].ToString();
        if (string.IsNullOrEmpty(header) || !header.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase))
            return false;

        string appSecret;
        try { appSecret = _crypto.Unprotect(appSecretCiphertext); }
        catch { return false; }

        var key = Encoding.UTF8.GetBytes(appSecret);
        var data = Encoding.UTF8.GetBytes(body);
        var hash = new HMACSHA256(key).ComputeHash(data);
        var computed = Convert.ToHexString(hash).ToLowerInvariant();
        var provided = header["sha256=".Length..].Trim();

        return _crypto.FixedTimeEquals(computed, provided);
    }
}
