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

    // ── Monthly: full calendar month (defaults to previous month) ───────────
    // Optional ?year=YYYY&month=M lets admins back-fill any historical month.
    // Both must be supplied together; otherwise the service falls back to the
    // previous calendar month.

    [HttpGet("monthly/preview")]
    public async Task<IActionResult> PreviewMonthlyReport([FromQuery] int? year = null, [FromQuery] int? month = null)
    {
        if (ValidateMonth(year, month) is { } badRequest) return badRequest;

        try
        {
            var report = await _reportService.GenerateMonthlyReportsAsync(GetOrgId(), year, month);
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
    public async Task<IActionResult> SendMonthlyReport([FromQuery] int? year = null, [FromQuery] int? month = null)
    {
        if (ValidateMonth(year, month) is { } badRequest) return badRequest;

        try
        {
            var result = await _reportService.SendMonthlyReportsAsync(GetOrgId(), year, month);
            return Ok(new { message = result });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send monthly report for org {OrgId}", GetOrgId());
            return StatusCode(500, new { message = $"Failed to send report: {ex.Message}" });
        }
    }

    // Both year and month must be supplied together. Rejects future months so
    // admins can't accidentally email a "report" for a window that hasn't
    // happened yet.
    private IActionResult? ValidateMonth(int? year, int? month)
    {
        if (!year.HasValue && !month.HasValue) return null; // both omitted → service default
        if (!year.HasValue || !month.HasValue)
            return BadRequest(new { message = "Both 'year' and 'month' must be supplied together." });
        if (month is < 1 or > 12)
            return BadRequest(new { message = "'month' must be between 1 and 12." });
        if (year is < 2000 or > 9999)
            return BadRequest(new { message = "'year' is out of range." });

        var now = DateTime.UtcNow;
        if (year.Value > now.Year || (year.Value == now.Year && month.Value > now.Month))
            return BadRequest(new { message = "Cannot report on a future month." });

        return null;
    }

    private int GetOrgId() => _currentUser.OrganizationId;
}
