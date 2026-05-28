using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Authorize]
[RequireOrganization]
public class DashboardController : ControllerBase
{
    private readonly IDashboardService _dashboardService;
    private readonly ICurrentUser _currentUser;

    public DashboardController(IDashboardService dashboardService, ICurrentUser currentUser)
    {
        _dashboardService = dashboardService;
        _currentUser = currentUser;
    }

    [HttpGet("api/dashboard/summary")]
    public async Task<IActionResult> GetSummary()
    {
        var result = await _dashboardService.GetSummaryAsync(GetOrgId(), GetUserId());
        return Ok(result);
    }

    [HttpGet("api/dashboard/my-data")]
    public async Task<IActionResult> GetMyData()
    {
        var result = await _dashboardService.GetMyDataAsync(GetOrgId(), GetUserId());
        return Ok(result);
    }

    [HttpGet("api/dashboard/insights")]
    public async Task<IActionResult> GetInsights([FromQuery] DateTime? startDate, [FromQuery] DateTime? endDate)
    {
        var result = await _dashboardService.GetInsightsAsync(GetOrgId(), startDate, endDate);
        return Ok(result);
    }

    /// <summary>
    /// Compact payload for the Admin/Supervisor dashboard landing — YTD/MTD
    /// revenue, total active deals, and top-10 leaderboard in one round-trip.
    /// </summary>
    [HttpGet("api/dashboard/admin-landing")]
    public async Task<IActionResult> GetAdminLanding()
    {
        var result = await _dashboardService.GetAdminLandingAsync(GetOrgId());
        return Ok(result);
    }

    [HttpGet("api/dashboard/member-performance/{userId:int}")]
    public async Task<IActionResult> GetMemberPerformance(
        int userId,
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate)
    {
        var result = await _dashboardService.GetMemberPerformanceAsync(GetOrgId(), userId, startDate, endDate);
        if (result == null) return NotFound();
        return Ok(result);
    }

    [HttpGet("api/activity/recent")]
    public async Task<IActionResult> GetRecentActivity([FromQuery] int limit = 5)
    {
        if (limit < 1 || limit > 50) limit = 5;
        var result = await _dashboardService.GetRecentActivityAsync(GetOrgId(), GetUserId(), limit);
        return Ok(result);
    }

    // Two "needs attention" deal lists for the current user:
    //   • noActivity — deals with zero activities logged
    //   • staleOpen  — Open deals with no activity movement in the last
    //                  ?staleDays days (default 3).
    [HttpGet("api/dashboard/stale-deals")]
    public async Task<IActionResult> GetStaleDeals([FromQuery] int staleDays = 3)
    {
        if (staleDays < 1 || staleDays > 90) staleDays = 3;
        var result = await _dashboardService.GetStaleDealsAsync(GetOrgId(), GetUserId(), staleDays);
        return Ok(result);
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
