using MobileCRM.DTOs.Reports;

namespace MobileCRM.Services;

public interface IWeeklyReportService
{
    // ── Weekly (previous Mon–Sat work week, with week-over-week comparison) ─
    Task SendWeeklyReportsAsync();
    Task<string> SendWeeklyReportsAsync(int organizationId);
    Task<WeeklyReportsResponse?> GenerateWeeklyReportsAsync(int organizationId);

    // ── Monthly (1st of current month → today, accumulates for the month) ──
    /// <summary>All-orgs monthly send. Called by the background scheduler.</summary>
    Task SendMonthlyReportsAsync();
    Task<string> SendMonthlyReportsAsync(int organizationId);
    Task<WeeklyReportsResponse?> GenerateMonthlyReportsAsync(int organizationId);
}
