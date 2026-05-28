using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Account;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

/// <summary>
/// Self-service account state: disable + re-enable. Login blocking lives in
/// AuthController; this controller is intentionally thin and delegates to
/// IAccountService.
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class AccountController : ControllerBase
{
    private readonly IAccountService _account;
    private readonly ICurrentUser _currentUser;

    public AccountController(IAccountService account, ICurrentUser currentUser)
    {
        _account = account;
        _currentUser = currentUser;
    }

    private int? GetUserId() => _currentUser.UserId == 0 ? null : _currentUser.UserId;

    /// <summary>POST /api/account/disable — caller disables their own account.</summary>
    [Authorize]
    [HttpPost("disable")]
    public async Task<IActionResult> Disable()
    {
        var userId = GetUserId();
        if (userId == null) return Unauthorized();

        try
        {
            await _account.DisableAsync(userId.Value);
            return Ok(new { message = "Your account has been disabled." });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// POST /api/account/request-enable — issue a re-enable code by email.
    /// Always returns the same generic message (no account-existence leak).
    /// </summary>
    [HttpPost("request-enable")]
    public async Task<IActionResult> RequestEnable([FromBody] RequestEnableAccountRequest request)
    {
        try
        {
            await _account.RequestEnableAsync(request.Email);
        }
        catch
        {
            // Swallow — response shape is identical either way to prevent
            // enumeration. Service-side errors are logged inside AccountService.
        }
        return Ok(new { message = "If the account exists, a verification code has been sent." });
    }

    /// <summary>
    /// POST /api/account/verify-enable — exchange code for re-enabled status.
    /// </summary>
    [HttpPost("verify-enable")]
    public async Task<IActionResult> VerifyEnable([FromBody] VerifyEnableAccountRequest request)
    {
        try
        {
            await _account.VerifyEnableAsync(request.Email, request.Code);
            return Ok(new { message = "Your account has been re-enabled successfully." });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }
}
