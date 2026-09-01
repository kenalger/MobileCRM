using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly ICurrentUser _currentUser;

    public AuthController(IAuthService authService, ICurrentUser currentUser)
    {
        _authService = authService;
        _currentUser = currentUser;
    }

    [HttpPost("register")]
    public async Task<ActionResult> Register([FromBody] RegisterRequest request)
    {
        try
        {
            await _authService.Register(request);
            return Ok(new
            {
                message = "Account created. Please check your email for a verification link to activate your account."
            });
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("already exists"))
        {
            return Conflict(new { message = ex.Message });
        }
        catch (Exception ex)
        {
            return StatusCode(500, new { message = ex.Message });
        }
    }

    [HttpGet("verify-email")]
    public async Task<ContentResult> VerifyEmail([FromQuery] string token)
    {
        var success = await _authService.VerifyEmailAsync(token);
        var (status, html) = success
            ? (200, BuildVerificationPage(
                title: "Email Verified",
                heading: "Email Verified!",
                message: "Your account has been activated. Please refresh the VANT app or web page to continue.",
                accent: "#1F8EAA"))
            : (400, BuildVerificationPage(
                title: "Verification Failed",
                heading: "Verification Failed",
                message: "This link is invalid or has expired. Please request a new verification email.",
                accent: "#DC2626"));

        return new ContentResult
        {
            ContentType = "text/html",
            StatusCode = status,
            Content = html
        };
    }

    [HttpPost("resend-verification")]
    public async Task<ActionResult> ResendVerification([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.ResendVerificationEmailAsync(request.Email);
        }
        catch
        {
            // Swallow — response shape is identical either way to prevent enumeration.
        }
        return Ok(new { message = "If an unverified account exists for that email, a new verification link has been sent." });
    }

    private static string BuildVerificationPage(string title, string heading, string message, string accent) => $@"<!DOCTYPE html>
<html lang=""en"">
<head>
    <meta charset=""UTF-8"" />
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"" />
    <title>{title} - VANT</title>
</head>
<body style=""margin:0;padding:0;background:#F3F4F6;font-family:Arial,sans-serif;"">
    <div style=""max-width:480px;margin:80px auto;background:#fff;padding:40px 32px;border-radius:12px;box-shadow:0 1px 3px rgba(0,0,0,.08);text-align:center;"">
        <div style=""display:inline-block;background:{accent};border-radius:10px;padding:10px 14px;margin-bottom:24px;"">
            <span style=""color:#fff;font-size:18px;font-weight:bold;"">VANT</span>
        </div>
        <h1 style=""color:#0f172a;font-size:24px;margin:0 0 12px;"">{heading}</h1>
        <p style=""color:#6b7280;font-size:15px;line-height:1.5;margin:0;"">{message}</p>
    </div>
</body>
</html>";

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request)
    {
        try
        {
            var response = await _authService.Login(request, GetIpAddress());
            return Ok(response);
        }
        catch (MaintenanceModeException ex)
        {
            // 503 + a distinct code so the client shows a maintenance screen
            // rather than treating this as a bad-credentials 401.
            return StatusCode(503, new { code = "maintenance", message = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { message = ex.Message });
        }
    }

    // Behind a reverse proxy RemoteIpAddress is the proxy, so prefer the
    // forwarded header's first hop when present.
    private string? GetIpAddress()
    {
        var forwarded = Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            return forwarded.Split(',')[0].Trim();
        }
        return HttpContext.Connection.RemoteIpAddress?.ToString();
    }

    [HttpPost("forgot-password")]
    public async Task<ActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        try
        {
            await _authService.ForgotPasswordAsync(request);
            return Ok(new { message = "If an account with that email exists, a reset code has been sent." });
        }
        catch (Exception)
        {
            // Always return success to prevent email enumeration
            return Ok(new { message = "If an account with that email exists, a reset code has been sent." });
        }
    }

    [HttpPost("reset-password")]
    public async Task<ActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        try
        {
            await _authService.ResetPasswordAsync(request);
            return Ok(new { message = "Password has been reset successfully." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [HttpPost("change-password")]
    public async Task<ActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userId = _currentUser.UserId;
        if (userId == 0) return Unauthorized();

        try
        {
            await _authService.ChangePassword(userId, request);
            return Ok(new { message = "Password changed successfully." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [HttpPost("select-organization")]
    public async Task<ActionResult<AuthResponse>> SelectOrganization([FromBody] SelectOrganizationRequest request)
    {
        var userId = _currentUser.UserId;
        if (userId == 0) return Unauthorized();

        try
        {
            var response = await _authService.SelectOrganizationAsync(userId, request.OrganizationId);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<ActionResult<UserDto>> GetCurrentUser()
    {
        var userId = _currentUser.UserId;
        if (userId == 0) return Unauthorized();

        var user = await _authService.GetUserById(userId);
        if (user == null)
        {
            return NotFound();
        }

        return Ok(user);
    }
}
