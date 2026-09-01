using MobileCRM.Models;

namespace MobileCRM.Services.Meta;

/// <summary>A thread's most recent message, as seen by the Graph pull.</summary>
/// <param name="IsInbound">True if the customer sent it; false if the Page did.</param>
public readonly record struct MetaLastMessage(bool IsInbound, string? Mid, string? Text, DateTime SentAtUtc);

/// <summary>
/// The auto-reply bot's per-conversation decision: prompt → FAQ → confirmation,
/// with once-per-thread guards, a 24h-window check, and a human-takeover stop.
/// Runs inside the Graph sync poll (<see cref="IMetaGraphReader"/>), so it works
/// with NO webhook. Opt-in via <c>Meta:AutoReply:Enabled</c>.
/// </summary>
public interface IMetaAutoReplyService
{
    /// <summary>
    /// Evaluate the conversation after its messages were ingested and, if
    /// warranted, send one auto-reply. Best-effort and self-contained — never
    /// throws into the sync loop.
    /// </summary>
    Task MaybeReplyAsync(
        MetaPageConnection connection,
        string pageAccessToken,
        string senderPsid,
        string? senderName,
        MetaLastMessage last,
        CancellationToken ct);
}
