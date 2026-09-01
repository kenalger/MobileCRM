namespace MobileCRM.DTOs.GoogleChat;

/// <summary>Self-service opt-in payload. <c>Space</c> is optional — when omitted
/// the server resolves the bot↔user DM from the caller's email.</summary>
public class RegisterGoogleChatRequest
{
    /// <summary>Optional. A "spaces/{id}" name, a bare id, or a chat.google.com link.</summary>
    public string? Space { get; set; }
}

/// <summary>Response for the status + register endpoints.</summary>
public class GoogleChatStatusResponse
{
    /// <summary>Feature is configured server-side (bot key present + enabled).</summary>
    public bool Configured { get; set; }

    /// <summary>This user has opted in (has a stored Chat space).</summary>
    public bool Registered { get; set; }

    /// <summary>The stored space name, when registered.</summary>
    public string? Space { get; set; }
}
