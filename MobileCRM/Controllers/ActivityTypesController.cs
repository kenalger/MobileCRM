using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.ActivityTypes;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

/// <summary>
/// Organization-maintainable Activity Types catalog.
/// POST-only by design (no PUT/PATCH/DELETE) — soft-delete via /disable.
/// </summary>
[ApiController]
[Route("api/activity-type")]
[Authorize]
[RequireOrganization]
public class ActivityTypesController : ControllerBase
{
    private readonly IActivityTypeService _service;
    private readonly ICurrentUser _currentUser;

    public ActivityTypesController(IActivityTypeService service, ICurrentUser currentUser)
    {
        _service = service;
        _currentUser = currentUser;
    }

    // POST /api/activity-type/list — list (with optional search/category/isActive filters)
    [HttpPost("list")]
    public async Task<IActionResult> List([FromBody] ListActivityTypeRequest? request = null)
    {
        var result = await _service.ListAsync(GetOrgId(), request ?? new ListActivityTypeRequest());
        return Ok(result);
    }

    // GET fallback for clients that prefer a simple read — same data as POST /list with no filters.
    // Kept GET for compatibility with dropdown consumers; not a mutation.
    [HttpGet]
    public async Task<IActionResult> ListGet(
        [FromQuery] string? search = null,
        [FromQuery] string? category = null,
        [FromQuery] bool? isActive = null)
    {
        var result = await _service.ListAsync(GetOrgId(), new ListActivityTypeRequest
        {
            Search = search,
            Category = category,
            IsActive = isActive,
        });
        return Ok(result);
    }

    // GET /api/activity-type/active — active types only (for dropdowns)
    [HttpGet("active")]
    public async Task<IActionResult> GetActive()
    {
        var result = await _service.GetActiveAsync(GetOrgId());
        return Ok(result);
    }

    // GET /api/activity-type/{id}
    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var result = await _service.GetByIdAsync(id, GetOrgId());
        if (result == null) return NotFound();
        return Ok(result);
    }

    // POST /api/activity-type/create
    [HttpPost("create")]
    [RequireAdmin]
    public async Task<IActionResult> Create([FromBody] CreateActivityTypeRequest request)
    {
        try
        {
            var result = await _service.CreateAsync(request, GetUserId(), GetOrgId());
            return CreatedAtAction(nameof(GetById), new { id = result.Id }, result);
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                ? Conflict(new { message = ex.Message })
                : BadRequest(new { message = ex.Message });
        }
    }

    // POST /api/activity-type/edit
    [HttpPost("edit")]
    [RequireAdmin]
    public async Task<IActionResult> Edit([FromBody] EditActivityTypeRequest request)
    {
        try
        {
            var result = await _service.EditAsync(request, GetUserId(), GetOrgId());
            if (result == null) return NotFound();
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                ? Conflict(new { message = ex.Message })
                : BadRequest(new { message = ex.Message });
        }
    }

    // POST /api/activity-type/disable
    [HttpPost("disable")]
    [RequireAdmin]
    public async Task<IActionResult> Disable([FromBody] DisableActivityTypeRequest request)
    {
        var result = await _service.DisableAsync(request.Id, GetUserId(), GetOrgId());
        if (result == null) return NotFound();
        return Ok(result);
    }

    // POST /api/activity-type/enable
    [HttpPost("enable")]
    [RequireAdmin]
    public async Task<IActionResult> Enable([FromBody] DisableActivityTypeRequest request)
    {
        var result = await _service.EnableAsync(request.Id, GetUserId(), GetOrgId());
        if (result == null) return NotFound();
        return Ok(result);
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
