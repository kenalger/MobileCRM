using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.TaskItineraries;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[RequireOrganization]
public class TaskItinerariesController : ControllerBase
{
    private readonly ITaskItineraryService _taskService;
    private readonly IOrganizationService _organizationService;
    private readonly ICurrentUser _currentUser;

    public TaskItinerariesController(ITaskItineraryService taskService, IOrganizationService organizationService, ICurrentUser currentUser)
    {
        _taskService = taskService;
        _organizationService = organizationService;
        _currentUser = currentUser;
    }

    // Tasks are STRICTLY PRIVATE: only visible to creator OR assignee
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _taskService.GetPagedByUserInvolvementAsync(
            GetUserId(), page, pageSize, search, status);
        return Ok(result);
    }

    // Access check: user must be creator or assignee
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var task = await _taskService.GetByIdForUserAsync(id, GetUserId());
        if (task == null) return NotFound();
        return Ok(task);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTaskItineraryRequest request)
    {
        try
        {
            var task = await _taskService.CreateAsync(request, GetUserId(), GetOrgId());
            return CreatedAtAction(nameof(GetById), new { id = task.Id }, task);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Access check: user must be creator or assignee
    [HttpPost("{id:int}/update")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateTaskItineraryRequest request)
    {
        var task = await _taskService.UpdateForUserAsync(id, request, GetUserId());
        if (task == null) return NotFound();
        return Ok(task);
    }

    // Access check: user must be creator or assignee
    [HttpPost("{id:int}/status")]
    public async Task<IActionResult> ChangeStatus(int id, [FromBody] ChangeTaskStatusRequest request)
    {
        var task = await _taskService.ChangeStatusForUserAsync(id, request.Status, GetUserId());
        if (task == null) return NotFound();
        return Ok(task);
    }

    // Access check: user must be creator or assignee
    [HttpPost("{id:int}/reassign")]
    public async Task<IActionResult> Reassign(int id, [FromBody] ReassignTaskRequest request)
    {
        try
        {
            var members = await _organizationService.GetMembersAsync(GetOrgId());
            if (members.All(m => m.UserId != request.NewOwnerUserId))
                return BadRequest(new { message = "User is not a member of this organization." });

            var task = await _taskService.ReassignForUserAsync(id, request.NewOwnerUserId, GetUserId());
            if (task == null) return NotFound();
            return Ok(task);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Access check: user must be creator or assignee
    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _taskService.DeleteForUserAsync(id, GetUserId());
        if (!deleted) return NotFound();
        return NoContent();
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
