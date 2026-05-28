using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize]
[RequireOrganization]
[RequireAdmin]
public class ReportsController : ControllerBase
{
    private readonly IWeeklyReportService _reportService;
    private readonly ILogger<ReportsController> _logger;
    private readonly ICurrentUser _currentUser;

    public ReportsController(IWeeklyReportService reportService, ILogger<ReportsController> logger, ICurrentUser currentUser)
    {
        _reportService = reportService;
        _logger = logger;
        _currentUser = currentUser;
    }

    // ── Weekly: previous Mon–Sat work week, with week-over-week comparison ─

    [HttpGet("weekly/preview")]
    public async Task<IActionResult> PreviewWeeklyReport()
    {
        try
        {
            var report = await _reportService.GenerateWeeklyReportsAsync(GetOrgId());
            if (report == null) return NotFound(new { message = "Organization not found." });
            return Ok(report);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate weekly report preview for org {OrgId}", GetOrgId());
            return StatusCode(500, new { message = $"Failed to generate report: {ex.Message}" });
        }
    }

    [HttpPost("weekly/send")]
    public async Task<IActionResult> SendWeeklyReport()
    {
        try
        {
            var result = await _reportService.SendWeeklyReportsAsync(GetOrgId());
            return Ok(new { message = result });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send weekly report for org {OrgId}", GetOrgId());
            return StatusCode(500, new { message = $"Failed to send report: {ex.Message}" });
        }
    }

    // ── Monthly: month-to-date, no comparison (accumulates the month) ───────

    [HttpGet("monthly/preview")]
    public async Task<IActionResult> PreviewMonthlyReport()
    {
        try
        {
            var report = await _reportService.GenerateMonthlyReportsAsync(GetOrgId());
            if (report == null) return NotFound(new { message = "Organization not found." });
            return Ok(report);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to generate monthly report preview for org {OrgId}", GetOrgId());
            return StatusCode(500, new { message = $"Failed to generate report: {ex.Message}" });
        }
    }

    [HttpPost("monthly/send")]
    public async Task<IActionResult> SendMonthlyReport()
    {
        try
        {
            var result = await _reportService.SendMonthlyReportsAsync(GetOrgId());
            return Ok(new { message = result });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send monthly report for org {OrgId}", GetOrgId());
            return StatusCode(500, new { message = $"Failed to send report: {ex.Message}" });
        }
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}
