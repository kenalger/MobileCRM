using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.TaskRelationItineraries;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[RequireOrganization]
public class TaskRelationItinerariesController : ControllerBase
{
    private readonly ITaskRelationItineraryService _service;
    private readonly ICurrentUser _currentUser;

    public TaskRelationItinerariesController(ITaskRelationItineraryService service, ICurrentUser currentUser)
    {
        _service = service;
        _currentUser = currentUser;
    }

    [HttpGet("itinerary/{itineraryId:guid}")]
    public async Task<IActionResult> GetByItineraryId(Guid itineraryId)
    {
        var tasks = await _service.GetTasksByItineraryIdAsync(itineraryId, GetOrgId());
        return Ok(tasks);
    }

    [HttpGet("task/{taskId:int}")]
    public async Task<IActionResult> GetByTaskId(int taskId)
    {
        var relations = await _service.GetByTaskIdAsync(taskId);
        return Ok(relations);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateTaskRelationItineraryRequest request)
    {
        var relation = await _service.CreateAsync(request);
        return Created($"/api/taskrelationitineraries/{relation.Id}", relation);
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var deleted = await _service.DeleteAsync(id);
        if (!deleted) return NotFound();
        return NoContent();
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}
