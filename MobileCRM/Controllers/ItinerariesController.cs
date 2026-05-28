using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Itineraries;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[RequireOrganization]
public class ItinerariesController : ControllerBase
{
    private readonly IItineraryService _itineraryService;
    private readonly ICurrentUser _currentUser;

    public ItinerariesController(IItineraryService itineraryService, ICurrentUser currentUser)
    {
        _itineraryService = itineraryService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _itineraryService.GetPagedAsync(
            GetOrgId(), GetUserId(), page, pageSize, search, status);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var itinerary = await _itineraryService.GetByIdAsync(id, GetOrgId(), GetUserId());
        if (itinerary == null) return NotFound();
        return Ok(itinerary);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateItineraryRequest request)
    {
        var itinerary = await _itineraryService.CreateAsync(request, GetUserId(), GetOrgId());
        return CreatedAtAction(nameof(GetById), new { id = itinerary.Id }, itinerary);
    }

    [HttpPost("{id:guid}/update")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateItineraryRequest request)
    {
        var itinerary = await _itineraryService.UpdateAsync(id, request, GetOrgId(), GetUserId());
        if (itinerary == null) return NotFound();
        return Ok(itinerary);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, [FromBody] ChangeItineraryStatusRequest request)
    {
        var itinerary = await _itineraryService.ChangeStatusAsync(id, request.Status, GetOrgId(), GetUserId());
        if (itinerary == null) return NotFound();
        return Ok(itinerary);
    }

    [HttpPost("{id:guid}/delete")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var deleted = await _itineraryService.DeleteAsync(id, GetOrgId(), GetUserId());
        if (!deleted) return NotFound();
        return NoContent();
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
