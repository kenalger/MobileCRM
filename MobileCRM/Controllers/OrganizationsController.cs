using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class OrganizationsController : ControllerBase
{
    private readonly IOrganizationService _organizationService;
    private readonly ICurrentUser _currentUser;

    public OrganizationsController(IOrganizationService organizationService, ICurrentUser currentUser)
    {
        _organizationService = organizationService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// GET /api/organizations/mine
    /// List all organizations the current user belongs to.
    /// </summary>
    [HttpGet("mine")]
    public async Task<IActionResult> GetMyOrganizations()
    {
        var organizations = await _organizationService.GetUserOrganizationsAsync(GetUserId());
        return Ok(organizations);
    }

    /// <summary>
    /// GET /api/organizations/onboarding
    /// Check whether the current user belongs to an organization.
    /// </summary>
    [HttpGet("onboarding")]
    public async Task<IActionResult> GetOnboardingStatus()
    {
        var result = await _organizationService.GetOnboardingStatusAsync(GetUserId());
        return Ok(result);
    }

    /// <summary>
    /// POST /api/organizations
    /// Create a new organization. User must not already belong to one (409).
    /// Returns a fresh JWT with the real OrganizationId.
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateOrganizationRequest request)
    {
        try
        {
            var response = await _organizationService.CreateOrganizationAsync(GetUserId(), request);
            return Ok(response);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    /// <summary>
    /// POST /api/organizations/join
    /// Join an existing organization via invite code. User must not already belong to one (409).
    /// Returns a fresh JWT with the real OrganizationId.
    /// </summary>
    [HttpPost("join")]
    public async Task<IActionResult> Join([FromBody] JoinOrganizationRequest request)
    {
        try
        {
            var response = await _organizationService.JoinOrganizationAsync(GetUserId(), request);
            return Ok(response);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// GET /api/organizations/current
    /// Get the current user's organization details. Requires org membership.
    /// </summary>
    [HttpGet("current")]
    [RequireOrganization]
    public async Task<IActionResult> GetCurrent()
    {
        var org = await _organizationService.GetCurrentOrganizationAsync(GetUserId(), GetOrgId());
        if (org == null) return NotFound();
        return Ok(org);
    }

    /// <summary>
    /// GET /api/organizations/setup-status
    /// Returns whether the current organization has completed type setup and
    /// whether the calling user is allowed to choose the value. The web/mobile
    /// shells call this on app load to decide whether to render the blocking
    /// "Complete Organization Setup" modal.
    /// </summary>
    [HttpGet("setup-status")]
    [RequireOrganization]
    public async Task<IActionResult> GetSetupStatus()
    {
        try
        {
            var status = await _organizationService.GetSetupStatusAsync(GetUserId(), GetOrgId());
            return Ok(status);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
    }

    /// <summary>
    /// POST /api/organizations/type
    /// Set the organization type ("GENERAL" or "REALTY"). Admin / CoAdmin /
    /// Supervisor only. Idempotent if the same value is re-submitted; rejects
    /// attempts to flip an already-set value.
    /// </summary>
    [HttpPost("type")]
    [RequireOrganization]
    public async Task<IActionResult> SetOrganizationType([FromBody] SetOrganizationTypeRequest request)
    {
        try
        {
            var org = await _organizationService.SetOrganizationTypeAsync(GetUserId(), GetOrgId(), request);
            return Ok(org);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>
    /// GET /api/organizations/members
    /// Get all members of the current user's organization.
    /// </summary>
    [HttpGet("members")]
    [RequireOrganization]
    public async Task<IActionResult> GetMembers()
    {
        var members = await _organizationService.GetMembersAsync(GetOrgId());
        return Ok(members);
    }

    /// <summary>
    /// POST /api/organizations/members/{memberId}/remove
    /// Kick a member from the organization. Only Admin can do this.
    /// </summary>
    [HttpPost("members/{memberId}/remove")]
    [RequireOrganization]
    public async Task<IActionResult> KickMember(int memberId)
    {
        try
        {
            await _organizationService.KickMemberAsync(GetUserId(), GetOrgId(), memberId);
            return Ok(new { message = "Member has been removed from the organization." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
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
    /// POST /api/organizations/members/role
    /// Update a member's role. Admin and CoAdmin can do this.
    /// </summary>
    [HttpPost("members/role")]
    [RequireOrganization]
    public async Task<IActionResult> UpdateMemberRole([FromBody] UpdateMemberRoleRequest request)
    {
        try
        {
            await _organizationService.UpdateMemberRoleAsync(GetUserId(), GetOrgId(), request);
            return Ok(new { message = "Member role updated successfully." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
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

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
