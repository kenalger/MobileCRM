using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Opportunities;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
[RequireOrganization]
public class OpportunitiesController : ControllerBase
{
    private readonly IOpportunityService _opportunityService;
    private readonly ICurrentUser _currentUser;

    public OpportunitiesController(IOpportunityService opportunityService, ICurrentUser currentUser)
    {
        _opportunityService = opportunityService;
        _currentUser = currentUser;
    }

    // All deals within the current user's organization. Released deals are
    // excluded — they live exclusively on the Released tab. Restricted to
    // Admin / CoAdmin / Supervisor — regular sales users must hit /by-user
    // (or /by-organization-and-user) to see only their own deals.
    // The optional ownerUserId query param is a comma-separated list of seller
    // IDs used by the "filter by owner" checkbox group on the All Deals view.
    // Set released=true to show ONLY released deals (powers the Released tab).
    [HttpGet("by-organization")]
    [RequireAdmin]
    public async Task<IActionResult> GetByOrganization(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? status = null,
        [FromQuery] string? rating = null,
        [FromQuery] string? ownerUserId = null,
        [FromQuery] string? personId = null,
        [FromQuery] bool released = false)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 500) pageSize = 500;

        var result = await _opportunityService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, null,
            ParseInts(stage), ParseStrings(status), ParseStrings(rating),
            ParseInts(ownerUserId), ParseGuids(personId), releasedOnly: released);
        return Ok(result);
    }

    // "My Deals" view — strictly owned-by-me. Released deals are NOT mixed in;
    // the claim pool lives on the Released tab. Set released=true to restrict
    // the response to the org-wide released pool (powers the Released tab —
    // the userId filter is ignored server-side when released=true).
    [HttpGet("by-user")]
    public async Task<IActionResult> GetByUser(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? status = null,
        [FromQuery] string? rating = null,
        [FromQuery] string? personId = null,
        [FromQuery] bool released = false)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 500) pageSize = 500;

        var result = await _opportunityService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, GetUserId(),
            ParseInts(stage), ParseStrings(status), ParseStrings(rating),
            null, ParseGuids(personId), releasedOnly: released);
        return Ok(result);
    }

    // Same shape as /by-user — kept for the existing web client. Released
    // visibility rules match /by-user.
    [HttpGet("by-organization-and-user")]
    public async Task<IActionResult> GetByOrganizationAndUser(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] string? stage = null,
        [FromQuery] string? status = null,
        [FromQuery] string? rating = null,
        [FromQuery] string? personId = null,
        [FromQuery] bool released = false)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 500) pageSize = 500;

        var result = await _opportunityService.GetPagedAsync(
            GetOrgId(), page, pageSize, search, GetUserId(),
            ParseInts(stage), ParseStrings(status), ParseStrings(rating),
            null, ParseGuids(personId), releasedOnly: released);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var opportunity = await _opportunityService.GetByIdAsync(id, GetOrgId());
        if (opportunity == null) return NotFound();
        return Ok(opportunity);
    }

    // Reassignment audit trail for a single deal. Available to any member of
    // the deal's organization — the service layer enforces tenant scope by
    // filtering on OrganizationId. Always returns 200 with an empty list when
    // the deal has never been reassigned (no separate 404 path — clients treat
    // "no history" as a normal state, not an error).
    [HttpGet("{id:guid}/reassignment-history")]
    public async Task<IActionResult> GetReassignmentHistory(Guid id)
    {
        var history = await _opportunityService.GetReassignmentHistoryAsync(id, GetOrgId());
        return Ok(history);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateOpportunityRequest request)
    {
        try
        {
            var opportunity = await _opportunityService.CreateAsync(request, GetUserId(), GetOrgId());
            return CreatedAtAction(nameof(GetById), new { id = opportunity.Id }, opportunity);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpPost("{id:guid}/update")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateOpportunityRequest request)
    {
        var opportunity = await _opportunityService.UpdateAsync(id, request, GetOrgId(), GetUserId());
        if (opportunity == null) return NotFound();
        return Ok(opportunity);
    }

    [HttpPost("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, [FromBody] ChangeOpportunityStatusRequest request)
    {
        var opportunity = await _opportunityService.ChangeStatusAsync(id, request.Status, request.CloseReason, GetOrgId(), GetUserId());
        if (opportunity == null) return NotFound();
        return Ok(opportunity);
    }

    [HttpPost("{id:guid}/rating")]
    public async Task<IActionResult> ChangeRating(Guid id, [FromBody] ChangeRatingRequest request)
    {
        var opportunity = await _opportunityService.ChangeRatingAsync(id, request.Rating, GetOrgId(), GetUserId());
        if (opportunity == null) return NotFound();
        return Ok(opportunity);
    }

    [HttpPost("{id:guid}/sales-stage")]
    public async Task<IActionResult> ChangeSalesStage(Guid id, [FromBody] ChangeSalesStageRequest request)
    {
        var opportunity = await _opportunityService.ChangeSalesStageAsync(id, request.SalesStageId, GetOrgId(), GetUserId());
        if (opportunity == null) return NotFound();
        return Ok(opportunity);
    }

    // Reassign a deal to another member of the same org. Mirrors the contact
    // reassign flow — IsReleased is left untouched so release/claim semantics
    // are unaffected. Service layer verifies the target user is a member.
    [HttpPost("{id:guid}/reassign")]
    public async Task<IActionResult> Reassign(Guid id, [FromBody] ReassignOpportunityRequest request)
    {
        try
        {
            var opportunity = await _opportunityService.ReassignAsync(
                id, request.NewOwnerUserId, request.Reason, GetUserId(), GetOrgId());
            if (opportunity == null) return NotFound();
            return Ok(opportunity);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Mark the deal as released to the org. Available to any member — the
    // common path is the current owner releasing their own deal; admins can
    // also release any deal in the org. Closed deals are rejected by the
    // service layer.
    [HttpPost("{id:guid}/release")]
    public async Task<IActionResult> Release(Guid id, [FromBody] ReleaseOpportunityRequest? request)
    {
        try
        {
            var opportunity = await _opportunityService.ReleaseAsync(id, GetUserId(), GetOrgId(), request?.Reason);
            if (opportunity == null) return NotFound();
            return Ok(opportunity);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Claim a released deal — reassigns to the calling user and flips
    // IsReleased back to false.
    [HttpPost("{id:guid}/claim")]
    public async Task<IActionResult> Claim(Guid id)
    {
        try
        {
            var opportunity = await _opportunityService.ClaimAsync(id, GetUserId(), GetOrgId());
            if (opportunity == null) return NotFound();
            return Ok(opportunity);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // Push a Won deal to Movere as a dispatch record. Manufacturing orgs only
    // (OrganizationType == MANUFACTURING, enforced by [RequireManufacturingOrg]).
    // Idempotent: re-calling returns the cached remote dispatch id unless
    // ?force=true is passed. See Skills/connectiontoacs.md.
    [HttpPost("{id:guid}/convert-to-dispatch")]
    [RequireManufacturingOrg]
    public async Task<IActionResult> ConvertToDispatch(Guid id, [FromQuery] bool force, CancellationToken ct)
    {
        try
        {
            var res = await _opportunityService.ConvertToDispatchAsync(GetOrgId(), GetUserId(), id, force, ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;

    // Comma-separated list query parsers. Empty/whitespace inputs collapse to
    // null so the service layer can treat "no filter" uniformly. Bad integer
    // tokens are dropped silently rather than 400-ing — list endpoints prefer
    // a usable result over rejecting the request.
    private static List<int>? ParseInts(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var ids = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, out var i) ? (int?)i : null)
            .Where(i => i.HasValue)
            .Select(i => i!.Value)
            .Distinct()
            .ToList();
        return ids.Count == 0 ? null : ids;
    }

    private static List<string>? ParseStrings(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var values = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return values.Count == 0 ? null : values;
    }

    private static List<Guid>? ParseGuids(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var ids = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => Guid.TryParse(s, out var g) ? (Guid?)g : null)
            .Where(g => g.HasValue)
            .Select(g => g!.Value)
            .Distinct()
            .ToList();
        return ids.Count == 0 ? null : ids;
    }
}
