using MobileCRM.DTOs.Reports;

namespace MobileCRM.Services;

public interface IWeeklyReportService
{
    // ── Weekly (previous Mon–Sat work week, with week-over-week comparison) ─
    Task SendWeeklyReportsAsync();
    Task<string> SendWeeklyReportsAsync(int organizationId);
    Task<WeeklyReportsResponse?> GenerateWeeklyReportsAsync(int organizationId);

    // ── Monthly (full calendar month — defaults to previous month) ──
    // year/month let admins back-fill any historical month. When null, the
    // service falls back to the previous calendar month (the scheduler path).
    /// <summary>All-orgs monthly send. Called by the background scheduler.</summary>
    Task SendMonthlyReportsAsync();
    Task<string> SendMonthlyReportsAsync(int organizationId, int? year = null, int? month = null);
    Task<WeeklyReportsResponse?> GenerateMonthlyReportsAsync(int organizationId, int? year = null, int? month = null);
}
