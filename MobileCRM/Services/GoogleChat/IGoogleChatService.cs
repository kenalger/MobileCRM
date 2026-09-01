using MobileCRM.Models;

namespace MobileCRM.Services.GoogleChat;

/// <summary>
/// Sends deal-ownership notifications to a user's Google Chat DM.
/// Every method is a safe no-op when the feature isn't configured
/// (<see cref="IsConfigured"/> is false) or the target user hasn't opted in
/// (<see cref="User.GoogleChatSpace"/> is null) — callers in the deal flow
/// never have to guard or catch. See Skills/googlechatdealnotifications.md.
/// </summary>
public interface IGoogleChatService
{
    /// <summary>True when a Google Chat bot service-account key is present on
    /// disk and the feature is enabled in config. Drives the /status endpoint
    /// so the client can show or hide the "Connect Google Chat" action.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// DM the deal's owner a card describing the event with a link to the deal.
    /// No-ops (logs at most) when the feature is off or the owner has no
    /// registered Chat space. Never throws — failures are swallowed + logged so
    /// a Chat outage can't break deal creation/reassignment.
    /// </summary>
    Task NotifyDealOwnerAsync(User? owner, Opportunity deal, string eventLabel, CancellationToken ct = default);

    /// <summary>
    /// Low-level transport: POST a pre-formatted text message (Google Chat text
    /// markup) to a space name ("spaces/..."). Backs the daily idle-lead digest.
    /// Returns false and no-ops when the feature isn't configured or the space is
    /// blank; never throws — a Chat outage must not crash the background job.
    /// </summary>
    Task<bool> SendToSpaceAsync(string? space, string text, CancellationToken ct = default);

    /// <summary>
    /// Resolve (find or create) the bot↔user DM space for a Workspace email,
    /// so a user can opt in without knowing their space id. Returns the space
    /// name ("spaces/...") or null when not configured / not resolvable.
    /// </summary>
    Task<string?> ResolveDirectMessageSpaceAsync(string email, CancellationToken ct = default);

    // ── Self-service opt-in (backs the /api/google-chat endpoints) ──────────

    /// <summary>Whether the feature is configured + whether this user is opted in.</summary>
    Task<GoogleChatStatus> GetStatusAsync(int userId, CancellationToken ct = default);

    /// <summary>
    /// Opt a user in. If <paramref name="explicitSpace"/> is given it's used
    /// verbatim; otherwise the bot↔user DM is resolved from the user's email.
    /// Returns the saved space, or null if nothing could be resolved (and
    /// nothing was changed). Persists to <see cref="User.GoogleChatSpace"/>.
    /// </summary>
    Task<string?> RegisterAsync(int userId, string? explicitSpace, CancellationToken ct = default);

    /// <summary>Clear a user's opt-in (stops their deal DMs).</summary>
    Task DisconnectAsync(int userId, CancellationToken ct = default);
}

/// <summary>Result of <see cref="IGoogleChatService.GetStatusAsync"/>.</summary>
public record GoogleChatStatus(bool Configured, bool Registered, string? Space);
