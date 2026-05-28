using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Sources;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[RequireOrganization]
public class SourcesController : ControllerBase
{
    private readonly ISourceService _sourceService;
    private readonly ICurrentUser _currentUser;

    public SourcesController(ISourceService sourceService, ICurrentUser currentUser)
    {
        _sourceService = sourceService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? search = null,
        [FromQuery] bool? isActive = null)
    {
        var result = await _sourceService.GetAllAsync(GetOrgId(), search, isActive);
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var source = await _sourceService.GetByIdAsync(id, GetOrgId());
        if (source == null) return NotFound();
        return Ok(source);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateSourceRequest request)
    {
        try
        {
            var source = await _sourceService.CreateAsync(request, GetOrgId());
            return CreatedAtAction(nameof(GetById), new { id = source.Id }, source);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/update")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateSourceRequest request)
    {
        try
        {
            var source = await _sourceService.UpdateAsync(id, request, GetOrgId());
            if (source == null) return NotFound();
            return Ok(source);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    [HttpPost("{id:int}/delete")]
    public async Task<IActionResult> Delete(int id)
    {
        var deleted = await _sourceService.DeleteAsync(id, GetOrgId());
        if (!deleted) return NotFound();
        return NoContent();
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}
