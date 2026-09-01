using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.GoogleChat;
using MobileCRM.Services;
using MobileCRM.Services.GoogleChat;

namespace MobileCRM.Controllers;

/// <summary>
/// Self-service Google Chat opt-in. A user connects their own Google Chat here
/// (no admin/IT step) so the CRM can DM them a link when a deal becomes theirs.
/// No [RequireOrganization] — opting in is a per-user preference independent of
/// the active org. See Skills/googlechatdealnotifications.md.
/// </summary>
[ApiController]
[Route("api/google-chat")]
[Authorize]
public class GoogleChatController : ControllerBase
{
    private readonly IGoogleChatService _chat;
    private readonly ICurrentUser _currentUser;

    public GoogleChatController(IGoogleChatService chat, ICurrentUser currentUser)
    {
        _chat = chat;
        _currentUser = currentUser;
    }

    /// <summary>Is the feature available, and is this user opted in?</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var s = await _chat.GetStatusAsync(GetUserId(), ct);
        return Ok(new GoogleChatStatusResponse { Configured = s.Configured, Registered = s.Registered, Space = s.Space });
    }

    /// <summary>Opt in. Optionally pass a space; otherwise it's resolved from the
    /// caller's email (requires having messaged the bot once).</summary>
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterGoogleChatRequest request, CancellationToken ct)
    {
        var status = await _chat.GetStatusAsync(GetUserId(), ct);
        if (!status.Configured)
            return BadRequest(new { message = "Google Chat is not configured on the server yet." });

        var space = await _chat.RegisterAsync(GetUserId(), request?.Space, ct);
        if (space is null)
            return BadRequest(new { message = "Could not resolve your Google Chat. Message the CRM bot once, then try again — or provide your space." });

        return Ok(new GoogleChatStatusResponse { Configured = true, Registered = true, Space = space });
    }

    /// <summary>Opt out — stops deal DMs.</summary>
    [HttpPost("disconnect")]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        await _chat.DisconnectAsync(GetUserId(), ct);
        return Ok(new { ok = true });
    }

    private int GetUserId() => _currentUser.UserId;
}
