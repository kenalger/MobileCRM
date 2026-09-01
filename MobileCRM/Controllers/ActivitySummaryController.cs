using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Activities;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

/// <summary>
/// Organization-wide activity rollups. Distinct from ActivitiesController,
/// which is scoped to a single opportunity (/api/opportunities/{id}/activities).
/// </summary>
[ApiController]
[Route("api/activities")]
[Authorize]
[RequireOrganization]
public class ActivitySummaryController : ControllerBase
{
    private readonly IActivityService _activityService;
    private readonly ICurrentUser _currentUser;

    public ActivitySummaryController(IActivityService activityService, ICurrentUser currentUser)
    {
        _activityService = activityService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// GET /api/activities/summary?from=2025-01-01&amp;to=2025-02-01
    /// Returns { totalActivities, callCount, messageCount, meetingCount } for
    /// the caller's organization. Backed by a single GROUP BY query filtered
    /// on Activity.OrganizationId — which includes contact-level activities
    /// that have no deal.
    /// </summary>
    [HttpGet("summary")]
    public async Task<IActionResult> GetSummary(
        [FromQuery] DateTime? from = null,
        [FromQuery] DateTime? to = null)
    {
        // If `to` is date-only (no time component), interpret it as end-of-day
        // exclusive so "to=2025-02-01" includes all activities on Feb 1.
        DateTime? effectiveTo = null;
        if (to.HasValue)
        {
            effectiveTo = to.Value.TimeOfDay == TimeSpan.Zero
                ? to.Value.AddDays(1)
                : to.Value;
        }

        var summary = await _activityService.GetSummaryAsync(GetOrgId(), from, effectiveTo);
        return Ok(summary);
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}
