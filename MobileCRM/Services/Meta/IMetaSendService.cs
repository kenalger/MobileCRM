using MobileCRM.Models;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Outbound Graph Send API — POST /{pageId}/messages. The CRM's first
/// message-sending path (the rest of the integration is read-only). Used by the
/// auto-reply bot (<see cref="IMetaAutoReplyService"/>). No webhook needed; it
/// reuses the Page token the Graph pull already uses.
/// </summary>
public interface IMetaSendService
{
    /// <summary>
    /// Sends a plain-text message to a customer PSID with messaging_type=RESPONSE
    /// (must be within the 24h window). Returns the Meta message id (mid) on
    /// success, or null on any failure (logged) so the caller can retry later.
    /// </summary>
    Task<string?> SendTextAsync(
        MetaPageConnection connection,
        string pageAccessToken,
        string recipientPsid,
        string text,
        CancellationToken ct);
}
