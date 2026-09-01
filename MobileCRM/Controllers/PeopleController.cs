using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.People;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[RequireOrganization]
public class PeopleController : ControllerBase
{
    private readonly IPeopleService _peopleService;
    private readonly ICurrentUser _currentUser;

    public PeopleController(IPeopleService peopleService, ICurrentUser currentUser)
    {
        _peopleService = peopleService;
        _currentUser = currentUser;
    }

    // All contacts in the org. Set unowned=true to restrict to only contacts
    // with no current owner (powers the "Unowned" tab on the contacts page).
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] int? sourceId = null,
        [FromQuery] bool unowned = false)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 500) pageSize = 500;

        // Contacts are visible to ALL users within the same organization
        var result = await _peopleService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, status, sourceId,
            ownerUserId: null, includeUnowned: false, unownedOnly: unowned);
        return Ok(result);
    }

    // "My Contacts" view: contacts owned by the current user PLUS unowned
    // contacts they can claim. Set unowned=true to see only the unowned ones.
    [HttpGet("my-contacts")]
    public async Task<IActionResult> GetMyContacts(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? status = null,
        [FromQuery] int? sourceId = null,
        [FromQuery] bool unowned = false)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _peopleService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, status, sourceId,
            ownerUserId: GetUserId(), includeUnowned: true, unownedOnly: unowned);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var person = await _peopleService.GetByIdAsync(id, GetOrgId());
        if (person == null) return NotFound();
        return Ok(person);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePersonRequest request)
    {
        var person = await _peopleService.CreateAsync(request, GetUserId(), GetOrgId());
        return CreatedAtAction(nameof(GetById), new { id = person.Id }, person);
    }

    [HttpPost("{id:guid}/update")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdatePersonRequest request)
    {
        var person = await _peopleService.UpdateAsync(id, request, GetOrgId());
        if (person == null) return NotFound();
        return Ok(person);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, [FromBody] ChangeStatusRequest request)
    {
        var person = await _peopleService.ChangeStatusAsync(id, request.Status, GetOrgId());
        if (person == null) return NotFound();
        return Ok(person);
    }

    // Reassign a contact to another user, OR release it (newOwnerUserId = null)
    // so any member of the org can claim it. Claiming is just a reassign-to-self.
    [HttpPost("{id:guid}/reassign")]
    public async Task<IActionResult> Reassign(Guid id, [FromBody] ReassignPersonRequest request)
    {
        try
        {
            var person = await _peopleService.ReassignAsync(id, request.NewOwnerUserId, GetOrgId());
            if (person == null) return NotFound();
            return Ok(person);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
