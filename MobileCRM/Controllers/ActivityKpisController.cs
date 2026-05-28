using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.ActivityKpis;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/activity-kpis")]
[Authorize]
[RequireOrganization]
public class ActivityKpisController : ControllerBase
{
    private readonly IActivityKpiService _kpiService;
    private readonly ICurrentUser _currentUser;

    public ActivityKpisController(IActivityKpiService kpiService, ICurrentUser currentUser)
    {
        _kpiService = kpiService;
        _currentUser = currentUser;
    }

    // ── GET: admin/co-admin lists every KPI in the org ──
    [HttpGet]
    [RequireAdmin]
    public async Task<IActionResult> GetAll(
        [FromQuery] int? salesUserId = null,
        [FromQuery] bool includeDisabled = false)
    {
        var result = await _kpiService.GetAllAsync(GetOrgId(), salesUserId, includeDisabled);
        return Ok(result);
    }

    // ── GET: a sales user fetches their own KPIs ──
    [HttpGet("me")]
    public async Task<IActionResult> GetMine()
    {
        var result = await _kpiService.GetMineAsync(GetUserId(), GetOrgId());
        return Ok(result);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetById(int id)
    {
        var kpi = await _kpiService.GetByIdAsync(id, GetOrgId());
        if (kpi == null) return NotFound();

        // Non-admin-tier callers can only see their own KPI rows.
        var role = _currentUser.Role;
        var isAdminTier = role == "Admin" || role == "CoAdmin" || role == "Supervisor";
        if (!isAdminTier && kpi.SalesUserId != GetUserId())
            return Forbid();

        return Ok(kpi);
    }

    // ── GET: KPI report with variance ──
    // Admin-tier (Admin/CoAdmin/Supervisor) sees the whole org; sales users
    // see their own only.
    [HttpGet("report")]
    public async Task<IActionResult> GetReport(
        [FromQuery] int? salesUserId = null,
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        var role = _currentUser.Role;
        var isAdminTier = role == "Admin" || role == "CoAdmin" || role == "Supervisor";

        var effectiveUserId = isAdminTier ? salesUserId : GetUserId();
        var report = await _kpiService.GetReportAsync(GetOrgId(), effectiveUserId, from, to);
        return Ok(report);
    }

    // ── GET: contacts (persons) who have activities, via the Opportunity relationship ──
    [HttpGet("contact-activity-report")]
    [RequireAdmin]
    public async Task<IActionResult> GetContactActivityReport(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        var report = await _kpiService.GetContactActivityReportAsync(GetOrgId(), from, to);
        return Ok(report);
    }

    // ── POST: assign a KPI to a sales user (Admin/CoAdmin only) ──
    [HttpPost]
    [RequireAdmin]
    public async Task<IActionResult> Assign([FromBody] CreateActivityKpiRequest request)
    {
        try
        {
            var kpi = await _kpiService.CreateAsync(request, GetUserId(), GetOrgId());
            return CreatedAtAction(nameof(GetById), new { id = kpi.Id }, kpi);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // ── POST: update a KPI (Admin/CoAdmin only) ──
    [HttpPost("{id:int}/update")]
    [RequireAdmin]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateActivityKpiRequest request)
    {
        try
        {
            var kpi = await _kpiService.UpdateAsync(id, request, GetOrgId());
            if (kpi == null) return NotFound();
            return Ok(kpi);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    // ── POST: soft-delete (disable) a KPI (Admin/CoAdmin only) ──
    [HttpPost("{id:int}/disable")]
    [RequireAdmin]
    public async Task<IActionResult> Disable(int id)
    {
        var existing = await _kpiService.GetByIdAsync(id, GetOrgId());
        if (existing == null) return NotFound();

        var updated = await _kpiService.UpdateAsync(id, new UpdateActivityKpiRequest
        {
            TargetActivityCount = existing.TargetActivityCount,
            IsDisabled = true,
        }, GetOrgId());

        return Ok(updated);
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
