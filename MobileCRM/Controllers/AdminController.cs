using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Opportunities;
using MobileCRM.DTOs.TaskItineraries;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize]
[RequireOrganization]
[RequireAdmin]
public class AdminController : ControllerBase
{
    private readonly IPeopleService _peopleService;
    private readonly IOpportunityService _opportunityService;
    private readonly ITaskItineraryService _taskService;
    private readonly IOrganizationService _organizationService;
    private readonly ICurrentUser _currentUser;

    public AdminController(
        IPeopleService peopleService,
        IOpportunityService opportunityService,
        ITaskItineraryService taskService,
        IOrganizationService organizationService,
        ICurrentUser currentUser)
    {
        _peopleService = peopleService;
        _opportunityService = opportunityService;
        _taskService = taskService;
        _organizationService = organizationService;
        _currentUser = currentUser;
    }

    [HttpGet("contacts")]
    public async Task<IActionResult> GetAllContacts(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _peopleService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, status, null, null);
        return Ok(result);
    }

    [HttpGet("prospects")]
    public async Task<IActionResult> GetAllProspects(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _opportunityService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, null);
        return Ok(result);
    }

    [HttpGet("tasks")]
    public async Task<IActionResult> GetAllTasks(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _taskService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, null, status);
        return Ok(result);
    }

    [HttpPost("prospects/{id:guid}/reassign")]
    public async Task<IActionResult> ReassignProspect(Guid id, [FromBody] ReassignOpportunityRequest request)
    {
        try
        {
            var result = await _opportunityService.ReassignAsync(
                id, request.NewOwnerUserId, request.Reason, GetUserId(), GetOrgId());
            if (result == null) return NotFound();
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("prospects/{id:guid}/reassignment-history")]
    public async Task<IActionResult> GetReassignmentHistory(Guid id)
    {
        var history = await _opportunityService.GetReassignmentHistoryAsync(id, GetOrgId());
        return Ok(history);
    }

    [HttpPost("tasks")]
    public async Task<IActionResult> CreateTaskForMember([FromBody] AdminCreateTaskRequest request)
    {
        var members = await _organizationService.GetMembersAsync(GetOrgId());
        if (members.All(m => m.UserId != request.AssignToUserId))
            return BadRequest(new { message = "User is not a member of this organization." });

        var createRequest = new CreateTaskItineraryRequest
        {
            Description = request.Description,
            OpportunityId = request.OpportunityId,
            Priority = request.Priority,
            CompleteAt = request.CompleteAt
        };

        var task = await _taskService.CreateAsync(createRequest, request.AssignToUserId, GetUserId(), GetOrgId());
        return CreatedAtAction(nameof(GetAllTasks), task);
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
