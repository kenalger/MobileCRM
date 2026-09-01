using MobileCRM.Models;

namespace MobileCRM.Services.Meta;

/// <summary>
/// The inbound auto-convert pipeline (Skills/meta.md §4): persist a Messenger
/// message, then upsert the Person, link the deal, round-robin assign, and
/// (if the org has a "message" activity type) log the message as a deal
/// Activity. Idempotent on Meta's message id.
/// </summary>
public interface IMetaLeadService
{
    /// <summary>
    /// Ingest one inbound Messenger message for a connected Page. Safe to call
    /// for redelivered webhooks — a duplicate <paramref name="mid"/> is a no-op.
    /// Shared by the inbound webhook (push) and the Graph conversations sync
    /// (pull, <see cref="IMetaGraphReader"/>).
    /// </summary>
    /// <param name="senderName">
    /// Optional Facebook display name for the sender (the Graph sync can read
    /// it from the conversation participants; the webhook cannot). Fills
    /// <c>MetaConversation.SenderName</c> once if blank — never overwrites.
    /// </param>
    Task IngestInboundMessageAsync(
        MetaPageConnection connection,
        string senderPsid,
        string? mid,
        string? text,
        string? attachmentsJson,
        DateTime sentAtUtc,
        CancellationToken ct,
        string? senderName = null);

    /// <summary>
    /// Mirror an OUTBOUND message — a reply the Page (sales side) sent to a
    /// customer. Stored on the existing conversation as <c>Direction="outbound"</c>
    /// and, if the thread already has a linked deal, logged as a deal Activity
    /// attributed to the Page. Unlike the inbound path this never creates or
    /// edits a Person and never opens a deal — an outbound reply is not a lead.
    /// Idempotent on <paramref name="mid"/>.
    /// </summary>
    /// <param name="senderPsid">The CUSTOMER's PSID (the conversation key) — NOT the Page id.</param>
    /// <param name="pageName">Display name for the Page, used to label the activity.</param>
    /// <param name="isAutoReply">
    /// True when this is the auto-reply bot mirroring its OWN reply. False (default)
    /// for everything else — a genuine human/agent reply pulled from Graph. A newly
    /// ingested outbound with <c>isAutoReply=false</c> flips the thread to
    /// human-handled (<c>MetaConversation.AutoReplyDisabledAtUtc</c>), silencing the bot.
    /// </param>
    Task IngestOutboundMessageAsync(
        MetaPageConnection connection,
        string senderPsid,
        string? mid,
        string? text,
        string? attachmentsJson,
        DateTime sentAtUtc,
        CancellationToken ct,
        string? pageName = null,
        bool isAutoReply = false);
}
