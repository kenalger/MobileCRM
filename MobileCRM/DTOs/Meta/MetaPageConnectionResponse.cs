namespace MobileCRM.DTOs.Meta;

/// <summary>Safe view of a Page connection — secrets are masked. The webhook
/// callback URL + verify token are returned so the admin can finish the
/// Meta App dashboard setup.</summary>
public class MetaPageConnectionResponse
{
    public int Id { get; set; }
    public string PageId { get; set; } = string.Empty;
    public string PageName { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;

    /// <summary>Last 4 chars of the Page token (display only).</summary>
    public string TokenTail { get; set; } = string.Empty;

    /// <summary>hub.verify_token to paste into the Meta webhook config.</summary>
    public string WebhookVerifyToken { get; set; } = string.Empty;

    /// <summary>The callback URL Meta should POST to.</summary>
    public string WebhookCallbackUrl { get; set; } = string.Empty;

    public DateTime? LastSyncAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
