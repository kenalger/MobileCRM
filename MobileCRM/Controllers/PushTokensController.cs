using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Notifications;
using MobileCRM.Filters;
using MobileCRM.Repositories;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

/// <summary>
/// Per-device Expo push token registry. Mobile clients register their token
/// after login; the backend stores it against the user/org and uses it to send
/// notifications via Expo's push service.
/// </summary>
[ApiController]
[Route("api/push")]
[Authorize]
[RequireOrganization]
public class PushTokensController : ControllerBase
{
    private readonly IDevicePushTokenRepository _repo;
    private readonly ICurrentUser _currentUser;

    public PushTokensController(IDevicePushTokenRepository repo, ICurrentUser currentUser)
    {
        _repo = repo;
        _currentUser = currentUser;
    }

    /// <summary>POST /api/push/register — upsert the caller's Expo push token.</summary>
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterPushTokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(new { message = "Token is required." });

        await _repo.UpsertAsync(GetUserId(), GetOrgId(), request.Token, request.Platform ?? string.Empty);
        return Ok(new { message = "Registered." });
    }

    /// <summary>POST /api/push/unregister — remove a token (called on logout).</summary>
    [HttpPost("unregister")]
    public async Task<IActionResult> Unregister([FromBody] RegisterPushTokenRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Token))
            return BadRequest(new { message = "Token is required." });

        await _repo.DeleteByTokenAsync(request.Token);
        return Ok(new { message = "Unregistered." });
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
