using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.SuperAdmin;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

/// <summary>
/// Platform-wide monitoring and account suspension for the Super Admin space.
///
/// ⚠️ THE SHAPE OF THIS SURFACE IS THE SECURITY CONTROL. ⚠️
///
/// Five GET endpoints and two POST toggles. There is no DELETE, no PUT and no
/// PATCH here, and none should be added — "monitor and disable, never destroy"
/// is enforced by the absence of the verbs, not by a convention someone has to
/// remember. Anything that mutates business data belongs on the org-scoped
/// AdminController instead.
///
/// Note the missing [RequireOrganization]: that is deliberate. A super admin is
/// platform-wide and may belong to no organization at all, so requiring one
/// would lock them out of their own space.
/// </summary>
[ApiController]
[Route("api/super-admin")]
[Authorize]
[RequireSuperAdmin]
public class SuperAdminController : ControllerBase
{
    private readonly ISuperAdminService _superAdmin;
    private readonly ICurrentUser _currentUser;

    public SuperAdminController(ISuperAdminService superAdmin, ICurrentUser currentUser)
    {
        _superAdmin = superAdmin;
        _currentUser = currentUser;
    }

    /// <summary>GET /api/super-admin/stats — platform-wide counters.</summary>
    [HttpGet("stats")]
    public async Task<IActionResult> GetStats(CancellationToken ct)
    {
        return Ok(await _superAdmin.GetStatsAsync(ct));
    }

    /// <summary>
    /// GET /api/super-admin/users — paged, cross-organization user list.
    /// status: Active | Suspended | SelfDisabled | Disabled | Unverified
    /// </summary>
    [HttpGet("users")]
    public async Task<IActionResult> GetUsers(
        CancellationToken ct,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] int? organizationId = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        return Ok(await _superAdmin.GetUsersAsync(page, pageSize, search, status, organizationId, ct));
    }

    /// <summary>GET /api/super-admin/users/{id} — read-only detail + suspension history.</summary>
    [HttpGet("users/{id:int}")]
    public async Task<IActionResult> GetUser(int id, CancellationToken ct)
    {
        var user = await _superAdmin.GetUserAsync(id, ct);
        if (user == null) return NotFound(new { message = "User not found." });
        return Ok(user);
    }

    /// <summary>
    /// POST /api/super-admin/users/{id}/suspend — blocks login and kills the
    /// target's live sessions. Does not touch any of their data.
    /// </summary>
    [HttpPost("users/{id:int}/suspend")]
    public async Task<IActionResult> Suspend(int id, [FromBody] SuspendUserRequest request, CancellationToken ct)
    {
        try
        {
            var result = await _superAdmin.SuspendAsync(
                id, request.Reason, GetUserId(), GetIpAddress(), ct);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>POST /api/super-admin/users/{id}/reinstate — lifts a suspension.</summary>
    [HttpPost("users/{id:int}/reinstate")]
    public async Task<IActionResult> Reinstate(int id, CancellationToken ct)
    {
        try
        {
            var result = await _superAdmin.ReinstateAsync(id, GetUserId(), GetIpAddress(), ct);
            return Ok(result);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// POST /api/super-admin/users/{id}/force-signout — ends every active
    /// session without disabling the account. The user can sign straight back
    /// in; this is for a suspected compromised session, not a punishment.
    /// </summary>
    [HttpPost("users/{id:int}/force-signout")]
    public async Task<IActionResult> ForceSignOut(int id, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.ForceSignOutAsync(id, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>POST /api/super-admin/users/{id}/grant-super-admin</summary>
    [HttpPost("users/{id:int}/grant-super-admin")]
    public async Task<IActionResult> GrantSuperAdmin(int id, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.SetSuperAdminAsync(id, true, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>POST /api/super-admin/users/{id}/revoke-super-admin</summary>
    [HttpPost("users/{id:int}/revoke-super-admin")]
    public async Task<IActionResult> RevokeSuperAdmin(int id, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.SetSuperAdminAsync(id, false, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>
    /// POST /api/super-admin/users/{id}/send-password-reset — triggers the
    /// standard reset email to the user's own address. The caller never sees
    /// or sets the password.
    /// </summary>
    [HttpPost("users/{id:int}/send-password-reset")]
    public async Task<IActionResult> SendPasswordReset(int id, CancellationToken ct)
    {
        try
        {
            await _superAdmin.SendPasswordResetAsync(id, GetUserId(), GetIpAddress(), ct);
            return Ok(new { message = "A password reset code has been emailed to the user." });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>POST /api/super-admin/users/bulk-suspend</summary>
    [HttpPost("users/bulk-suspend")]
    public async Task<IActionResult> BulkSuspend([FromBody] BulkSuspendRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.BulkSuspendAsync(
                request.UserIds, request.Reason, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>POST /api/super-admin/users/bulk-reinstate</summary>
    [HttpPost("users/bulk-reinstate")]
    public async Task<IActionResult> BulkReinstate([FromBody] BulkReinstateRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.BulkReinstateAsync(
                request.UserIds, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>
    /// POST /api/super-admin/organizations/{id}/suspend — suspends every member.
    /// The organization and all its data are untouched; only sign-in is blocked.
    /// </summary>
    [HttpPost("organizations/{id:int}/suspend")]
    public async Task<IActionResult> SuspendOrganization(
        int id, [FromBody] SuspendOrganizationRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.SuspendOrganizationAsync(
                id, request.Reason, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>POST /api/super-admin/organizations/{id}/reinstate</summary>
    [HttpPost("organizations/{id:int}/reinstate")]
    public async Task<IActionResult> ReinstateOrganization(int id, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.ReinstateOrganizationAsync(
                id, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>GET /api/super-admin/jobs — background worker health.</summary>
    [HttpGet("jobs")]
    public async Task<IActionResult> GetJobs(CancellationToken ct)
    {
        return Ok(await _superAdmin.GetJobsAsync(ct));
    }

    /// <summary>GET /api/super-admin/maintenance — current lockout state.</summary>
    [HttpGet("maintenance")]
    public async Task<IActionResult> GetMaintenance(CancellationToken ct)
    {
        return Ok(await _superAdmin.GetMaintenanceAsync(ct));
    }

    /// <summary>
    /// POST /api/super-admin/maintenance — enable or disable the platform
    /// lockout. Super admins are exempt so you can always turn it back off.
    /// </summary>
    [HttpPost("maintenance")]
    public async Task<IActionResult> SetMaintenance(
        [FromBody] SetMaintenanceRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _superAdmin.SetMaintenanceAsync(
                request, GetUserId(), GetIpAddress(), ct));
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>GET /api/super-admin/organizations — read-only org roster.</summary>
    [HttpGet("organizations")]
    public async Task<IActionResult> GetOrganizations(CancellationToken ct)
    {
        return Ok(await _superAdmin.GetOrganizationsAsync(ct));
    }

    /// <summary>GET /api/super-admin/audit — paged suspend/reinstate log.</summary>
    [HttpGet("audit")]
    public async Task<IActionResult> GetAudit(
        CancellationToken ct,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] int? targetUserId = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        return Ok(await _superAdmin.GetAuditAsync(page, pageSize, targetUserId, ct));
    }

    private int GetUserId() => _currentUser.UserId;

    private string? GetIpAddress()
    {
        // Behind a reverse proxy RemoteIpAddress is the proxy, so prefer the
        // forwarded header's first hop when present.
        var forwarded = Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            return forwarded.Split(',')[0].Trim();
        }
        return HttpContext.Connection.RemoteIpAddress?.ToString();
    }
}
