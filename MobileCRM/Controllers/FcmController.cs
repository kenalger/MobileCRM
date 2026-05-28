using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/fcm")]
[Authorize]
[RequireOrganization]
public class FcmController : ControllerBase
{
    private readonly IFcmService _fcm;
    private readonly ICurrentUser _currentUser;

    public FcmController(IFcmService fcm, ICurrentUser currentUser)
    {
        _fcm = fcm;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Register a device token and subscribe to the org's admin report topic.
    /// Called by the frontend when notification permission is granted.
    /// </summary>
    [HttpPost("subscribe")]
    public async Task<IActionResult> Subscribe([FromBody] FcmTokenRequest request)
    {
        var orgId = GetOrgId();
        var role = _currentUser.Role;

        // Subscribe to org-wide notifications
        await _fcm.SubscribeToTopicAsync(request.Token, $"org_{orgId}");

        // Admin-tier roles (Admin / CoAdmin / Supervisor) also get report
        // notifications. Supervisor is included here even though they are
        // excluded from per-rep KPI rows — they still receive the digest.
        if (role == "Admin" || role == "CoAdmin" || role == "Supervisor")
            await _fcm.SubscribeToTopicAsync(request.Token, $"org_{orgId}_reports");

        return Ok(new { message = "Subscribed successfully." });
    }

    /// <summary>
    /// Unsubscribe a device token (e.g. on logout).
    /// </summary>
    [HttpPost("unsubscribe")]
    public async Task<IActionResult> Unsubscribe([FromBody] FcmTokenRequest request)
    {
        var orgId = GetOrgId();

        await _fcm.UnsubscribeFromTopicAsync(request.Token, $"org_{orgId}");
        await _fcm.UnsubscribeFromTopicAsync(request.Token, $"org_{orgId}_reports");

        return Ok(new { message = "Unsubscribed successfully." });
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}

public class FcmTokenRequest
{
    public string Token { get; set; } = string.Empty;
}
