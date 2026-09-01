using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Per-organization Facebook/Meta Page connection. One row binds a CRM
/// organization to a single Messenger-enabled Page, holding the encrypted
/// credentials needed to verify inbound webhooks and (best-effort) call the
/// Graph API. See Skills/meta.md.
///
/// Tenancy: a Page maps to exactly one CRM org. The inbound webhook is
/// org-agnostic — we resolve <see cref="OrganizationId"/> by matching the
/// incoming <see cref="PageId"/> against this table. Both PageId and
/// OrganizationId are unique (one page per org, one org per page).
///
/// Secrets (<see cref="PageAccessTokenCiphertext"/>,
/// <see cref="AppSecretCiphertext"/>) are encrypted at rest via the same
/// DataProtection seam the cross-project connection bridge uses
/// (<c>IConnectionCrypto.Protect</c>). Plaintext is never persisted or returned.
/// </summary>
public class MetaPageConnection
{
    public int Id { get; set; }

    /// <summary>The CRM organization that owns this Page connection.</summary>
    public int OrganizationId { get; set; }

    /// <summary>Admin (CRM user id) who connected the Page. Fallback deal owner
    /// when the round-robin pool of non-admin members is empty.</summary>
    public int CreatedByUserId { get; set; }

    /// <summary>Facebook Page id, e.g. "204323436089372". Unique across orgs.</summary>
    [Required, MaxLength(64)]
    public string PageId { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string PageName { get; set; } = string.Empty;

    /// <summary>Encrypted long-lived Page Access Token (DataProtection ciphertext).</summary>
    [Required]
    public string PageAccessTokenCiphertext { get; set; } = string.Empty;

    /// <summary>Encrypted Meta App Secret — used to verify X-Hub-Signature-256
    /// on inbound webhooks. Per-org (each org brings its own app).</summary>
    [Required]
    public string AppSecretCiphertext { get; set; } = string.Empty;

    /// <summary>Random token echoed back during the Meta webhook GET verify
    /// handshake (hub.verify_token). Shown to the admin to paste into the
    /// Meta App dashboard.</summary>
    [Required, MaxLength(128)]
    public string WebhookVerifyToken { get; set; } = string.Empty;

    /// <summary>active | revoked | error.</summary>
    [Required, MaxLength(20)]
    public string Status { get; set; } = "active";

    /// <summary>Round-robin pointer into the org's non-admin member pool.
    /// Advanced each time a new lead is auto-assigned.</summary>
    public int RrCursor { get; set; } = 0;

    public DateTime? LastSyncAtUtc { get; set; }

    /// <summary>
    /// Recency floor for auto-conversion. A Messenger message older than this is
    /// ignored entirely — no Person, Opportunity, Activity, or MetaMessage is
    /// created. Set to "now" when the Page is connected/reconnected so only chats
    /// that are active from that point forward become leads. This stops a Graph
    /// backfill of the Page's whole message archive from flooding the CRM with
    /// contacts/deals for long-dead threads (the 2026-06-24 502-deal incident).
    /// See META_HANDOFF.md "recent-chats-only".
    /// </summary>
    public DateTime LeadCutoffUtc { get; set; } = DateTime.UtcNow;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Organization Organization { get; set; } = null!;
}
