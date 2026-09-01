using MobileCRM.Models;

namespace MobileCRM.Services.GoogleChat;

/// <summary>
/// Posts a "new lead" card to a Google Chat SPACE via an incoming-webhook URL
/// (no bot, no service account, no OAuth) — the path Ken chose over the DM bot.
/// Fired in-flow the moment a Messenger lead's Opportunity is created, so the
/// forwarding "just works" as part of the deployed API. Distinct from the
/// per-owner DM bot <see cref="IGoogleChatService"/>.
///
/// Safe no-op (logged) when <c>GoogleChat:WebhookUrl</c> is unset, and never
/// throws into the caller — a Chat outage must not break lead ingestion.
/// See Skills/googlechatdealnotifications.md.
/// </summary>
public interface IGoogleChatWebhookNotifier
{
    /// <summary>True when a Google Chat incoming-webhook URL is configured.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Post a formatted new-lead card (deal, contact, phone/email, owner, amount,
    /// + the deal deep link) to the configured Google Chat space webhook. No-ops
    /// (logs at most) when the webhook isn't configured. Never throws.
    /// </summary>
    Task PostNewLeadAsync(Opportunity deal, Person person, string? ownerName, string source, CancellationToken ct = default);
}
