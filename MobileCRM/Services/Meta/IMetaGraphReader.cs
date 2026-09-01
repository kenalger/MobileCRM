using MobileCRM.Models;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Pull-side counterpart to the inbound webhook. Reads a connected Page's
/// Messenger conversations directly from the Graph API
/// (<c>GET /{pageId}/conversations?...messages{...}</c>) using the decrypted
/// Page Access Token, and funnels every inbound (customer → Page) message
/// through the same idempotent <see cref="IMetaLeadService"/> pipeline the
/// webhook uses. This is the "poll instead of webhook" path noted in
/// META_HANDOFF.md — it lets messages be mirrored into the CRM before Meta
/// App Review enables public webhook delivery.
///
/// Read-only: page-side replies (<c>from.id == pageId</c>) are skipped, in
/// keeping with the v1 read-only invariant. Re-running is safe — the pipeline
/// dedupes on each message's Graph id.
/// </summary>
public interface IMetaGraphReader
{
    /// <summary>
    /// Pulls conversations + messages for one connection and ingests inbound
    /// messages. <paramref name="pageAccessToken"/> is the decrypted token
    /// (callers own the <see cref="Services.Connections.IConnectionCrypto"/>
    /// seam). Throws <see cref="InvalidOperationException"/> with a decoded
    /// message on a Graph API error (e.g. expired token).
    /// </summary>
    Task<MetaSyncResult> SyncConnectionAsync(
        MetaPageConnection connection,
        string pageAccessToken,
        CancellationToken ct);
}

/// <summary>Outcome of one Graph pull pass for a single connection.</summary>
public record MetaSyncResult(int ConversationsScanned, int MessagesIngested);
