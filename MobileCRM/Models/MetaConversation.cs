using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// One Messenger thread on a connected Page: a single page-scoped sender
/// (PSID) talking to the Page. The PSID is the authoritative thread key —
/// it's the only stable identifier Meta gives us for the sender.
///
/// Each conversation is auto-linked to a CRM <see cref="Person"/> (the
/// contact the sender becomes) and to the <see cref="Opportunity"/> (deal)
/// their messages get logged against. See Skills/meta.md §4.
/// </summary>
public class MetaConversation
{
    public Guid Id { get; set; }

    public int OrganizationId { get; set; }

    public int MetaPageConnectionId { get; set; }

    /// <summary>The auto-converted CRM contact (null only momentarily before
    /// the first message is processed).</summary>
    public Guid? PersonId { get; set; }

    /// <summary>The deal this thread's messages are logged against. Set once
    /// the contact's open Opportunity is resolved/created.</summary>
    public Guid? OpportunityId { get; set; }

    /// <summary>Page-scoped sender id from Meta.</summary>
    [Required, MaxLength(64)]
    public string SenderPsid { get; set; } = string.Empty;

    /// <summary>Best-effort profile name (parsed from the chat, or a Graph
    /// profile lookup if implemented).</summary>
    [MaxLength(200)]
    public string? SenderName { get; set; }

    public DateTime LastMessageAtUtc { get; set; } = DateTime.UtcNow;

    [MaxLength(500)]
    public string? LastMessagePreview { get; set; }

    public int UnreadCount { get; set; } = 0;

    // ── Auto-reply bot state (Scripts/metaautoreply.md). Null = not yet done. ──
    /// <summary>When the lead-form PROMPT was auto-sent (once per thread).</summary>
    public DateTime? AutoReplyPromptedAtUtc { get; set; }
    /// <summary>When the "forwarded to engineer" CONFIRMATION was auto-sent (once per thread).</summary>
    public DateTime? AutoReplyConfirmedAtUtc { get; set; }
    /// <summary>The last inbound message id the bot replied to — prevents
    /// re-replying to the same message on every poll.</summary>
    [MaxLength(128)]
    public string? AutoReplyLastInboundMid { get; set; }
    /// <summary>Set when a real human agent replies from the Page. Once set, the
    /// bot goes silent on this thread permanently — the human has taken over.</summary>
    public DateTime? AutoReplyDisabledAtUtc { get; set; }

    /// <summary>The sales rep who introduced themselves in this thread
    /// ("This is Earl"), matched to an active non-admin member. Overrides the
    /// round-robin owner when the lead is created, and reassigns an already-created
    /// deal to them. Null = no rep has self-assigned; round-robin applies.</summary>
    public int? SelectedOwnerUserId { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Organization Organization { get; set; } = null!;
    public MetaPageConnection Connection { get; set; } = null!;
    public Person? Person { get; set; }
    public Opportunity? Opportunity { get; set; }
}
