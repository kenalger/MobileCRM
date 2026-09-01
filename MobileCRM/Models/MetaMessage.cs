using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// One message in a <see cref="MetaConversation"/>. This is the full-fidelity
/// source of truth for the thread (the projected deal <see cref="Activity"/>
/// only keeps a 200-char preview in its Subject). v1 is a read-only mirror,
/// so <see cref="Direction"/> is always "inbound".
///
/// <see cref="MetaMessageId"/> (Meta's <c>mid</c>) is unique so a redelivered
/// webhook never duplicates a message — Meta retries on non-200.
/// </summary>
public class MetaMessage
{
    public Guid Id { get; set; }

    public Guid ConversationId { get; set; }

    public int OrganizationId { get; set; }

    /// <summary>Meta's message id (<c>mid</c>). Unique when present — drives
    /// webhook idempotency.</summary>
    [MaxLength(128)]
    public string? MetaMessageId { get; set; }

    /// <summary>inbound | outbound. Always "inbound" in v1 (read-only mirror).</summary>
    [Required, MaxLength(10)]
    public string Direction { get; set; } = "inbound";

    [MaxLength(4000)]
    public string? Text { get; set; }

    /// <summary>Raw attachments payload from Meta (json), if any.</summary>
    public string? AttachmentsJson { get; set; }

    public DateTime SentAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public MetaConversation Conversation { get; set; } = null!;
}
