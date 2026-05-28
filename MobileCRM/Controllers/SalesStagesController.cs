using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.SalesStages;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/sales-stages")]
[Authorize]
[RequireOrganization]
public class SalesStagesController : ControllerBase
{
    private readonly ISalesStageService _salesStageService;
    private readonly ICurrentUser _currentUser;

    public SalesStagesController(ISalesStageService salesStageService, ICurrentUser currentUser)
    {
        _salesStageService = salesStageService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? search = null,
        [FromQuery] bool? isActive = null)
    {
        var result = await _salesStageService.GetAllAsync(GetOrgId(), search, isActive);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var stage = await _salesStageService.GetByIdAsync(id, GetOrgId());
        if (stage == null) return NotFound();
        return Ok(stage);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSalesStageRequest request)
    {
        try
        {
            var stage = await _salesStageService.CreateAsync(request, GetOrgId());
            return CreatedAtAction(nameof(GetById), new { id = stage.Id }, stage);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPost("reorder")]
    public async Task<IActionResult> Reorder([FromBody] ReorderRequest request)
    {
        try
        {
            var result = await _salesStageService.ReorderAsync(request.StageIds, GetOrgId());
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/update")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateSalesStageRequest request)
    {
        try
        {
            var stage = await _salesStageService.UpdateAsync(id, request, GetOrgId());
            if (stage == null) return NotFound();
            return Ok(stage);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _salesStageService.DeleteAsync(id, GetOrgId());
        if (!deleted) return NotFound();
        return NoContent();
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}

public class ReorderRequest
{
    public List<int> StageIds { get; set; } = new();
}
