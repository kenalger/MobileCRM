using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.Filters;
using MobileCRM.Services.Inventory;

namespace MobileCRM.Controllers;

/// <summary>
/// Read-only views over the CRM-side snapshot of PDMS inventory. Endpoints
/// degrade silently to empty lists when the feature is disabled (org type
/// not REALTY, or no active PDMS connection). The /status endpoint is the
/// authoritative signal — frontends should hit it once and gate the deal
/// form's pickers on the response.
/// </summary>
[ApiController]
[Route("api/inventory")]
[Authorize]
[RequireOrganization]
public class InventoryController : ControllerBase
{
    private readonly IInventoryService _service;

    public InventoryController(IInventoryService service)
    {
        _service = service;
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
    {
        var res = await _service.GetStatusAsync(GetOrgId(), ct);
        return Ok(res);
    }

    [HttpGet("projects")]
    public async Task<IActionResult> Projects([FromQuery] bool includeInactive = false, CancellationToken ct = default)
    {
        var res = await _service.ListProjectsAsync(GetOrgId(), includeInactive, ct);
        return Ok(res);
    }

    [HttpGet("projects/{projectId:guid}/units")]
    public async Task<IActionResult> Units(Guid projectId, [FromQuery] bool includeInactive = false, CancellationToken ct = default)
    {
        try
        {
            var res = await _service.ListUnitsAsync(GetOrgId(), projectId, includeInactive, ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Pull-direction sync. CRM calls PDMS's <c>dump-inventory</c> Edge
    /// Function, receives the snapshot inline, and applies it locally. Use
    /// this when CRM is not publicly reachable (dev laptops, NAT) so the
    /// push path can't fire. Idempotent — every call replaces the snapshot.
    /// </summary>
    [HttpPost("pull")]
    public async Task<IActionResult> Pull(CancellationToken ct)
    {
        try
        {
            var (projects, units) = await _service.PullFromRemoteAsync(GetOrgId(), ct);
            return Ok(new { ok = true, projects, units });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    private int GetOrgId()
    {
        var raw = User.FindFirst("OrganizationId")?.Value ?? "0";
        return int.TryParse(raw, out var id) ? id : 0;
    }
}
