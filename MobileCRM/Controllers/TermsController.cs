using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Terms;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/terms")]
public class TermsController : ControllerBase
{
    private readonly ITermsService _termsService;
    private readonly ICurrentUser _currentUser;

    public TermsController(ITermsService termsService, ICurrentUser currentUser)
    {
        _termsService = termsService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Public endpoint — returns the current Terms &amp; Conditions document.
    /// Anonymous so registration screens can show the document before login.
    /// </summary>
    [HttpGet("current")]
    [AllowAnonymous]
    public IActionResult GetCurrent()
    {
        return Ok(_termsService.GetCurrent());
    }

    /// <summary>
    /// Returns whether the authenticated user has accepted the current version.
    /// Note: no <c>[RequireOrganization]</c> — users without an organization
    /// (fresh signups) still need to be gated by the T&amp;C check before they
    /// reach onboarding.
    /// </summary>
    [HttpGet("status")]
    [Authorize]
    public async Task<IActionResult> GetStatus()
    {
        var userId = GetUserId();
        if (userId == 0) return Unauthorized();

        var status = await _termsService.GetStatusAsync(userId);
        return Ok(status);
    }

    [HttpPost("accept")]
    [Authorize]
    public async Task<IActionResult> Accept([FromBody] AcceptTermsRequest request)
    {
        var userId = GetUserId();
        if (userId == 0) return Unauthorized();

        try
        {
            var result = await _termsService.AcceptAsync(userId, request.Version);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private int GetUserId() => _currentUser.UserId;
}
