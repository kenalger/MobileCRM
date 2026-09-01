namespace MobileCRM.Services;

/// <summary>
/// Background hosted service that triggers weekly and monthly report generation.
///
/// Schedule (PHT = UTC+8, default <c>WeeklyReport:HourUtc = 0</c> → 08:00 PHT):
///   • Weekly digest — fires <b>only on Monday</b> at the configured UTC hour.
///     The report covers the previous completed Mon–Sat work week.
///   • Monthly digest — fires only on the <b>1st Monday of the month</b> at the
///     same hour, covering the full previous calendar month.
///
/// Implementation: polls once per minute and fires when (UTC day-of-week ==
/// Monday) AND (UTC hour == HourUtc) AND it hasn't already fired on this UTC
/// date. The polling design replaces the previous single-Task.Delay approach
/// which scheduled a multi-day delay and could silently lose fires on hosts
/// that suspend idle apps. The in-memory "last fired" guard prevents duplicate
/// sends within the same UTC date; process restarts are infrequent enough that
/// the rare double-send risk is acceptable.
/// </summary>
public class WeeklyReportBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<WeeklyReportBackgroundService> _logger;

    // UTC date of the most recent successful fire — prevents duplicate sends
    // within the same day if the polling loop ticks more than once inside the
    // trigger hour.
    private DateTime? _lastFiredUtcDate;

    public WeeklyReportBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<WeeklyReportBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = _configuration.GetValue<bool>("WeeklyReport:Enabled");
        if (!enabled)
        {
            _logger.LogInformation("Weekly report service is disabled.");
            return;
        }

        var hourUtc = _configuration.GetValue<int>("WeeklyReport:HourUtc");
        var phtHour = ((hourUtc % 24) + 8) % 24;
        _logger.LogInformation(
            "Weekly-report scheduler started. Fires Monday at {Hour:D2}:00 UTC ({PhtHour:D2}:00 PHT). Polling every {Poll}s.",
            hourUtc, phtHour, (int)PollInterval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAndRunAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Daily report scheduler check failed.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task CheckAndRunAsync()
    {
        var hourUtc = _configuration.GetValue<int>("WeeklyReport:HourUtc");
        var nowUtc = DateTime.UtcNow;

        // Only fire on Monday. With HourUtc=0 the UTC day-of-week == PHT day-of-week
        // at trigger time (00:00 UTC == 08:00 PHT same date), so Monday in UTC
        // corresponds to Monday 08:00 PHT.
        if (nowUtc.DayOfWeek != DayOfWeek.Monday) return;
        if (nowUtc.Hour != hourUtc) return;
        if (_lastFiredUtcDate == nowUtc.Date) return;

        _lastFiredUtcDate = nowUtc.Date;
        await RunReportsAsync();
    }

    private async Task RunReportsAsync()
    {
        var nowUtc = DateTime.UtcNow;
        var isFirstMonday = IsFirstMondayOfMonth(nowUtc);

        _logger.LogInformation(
            "Triggering reports at {Time} UTC. Weekly=YES, Monthly={Monthly} (1st-Monday-of-month: {Flag})",
            nowUtc,
            isFirstMonday ? "YES" : "NO",
            isFirstMonday);

        using var heartbeatScope = _serviceProvider.CreateScope();
        var heartbeat = heartbeatScope.ServiceProvider.GetRequiredService<IJobHeartbeatService>();
        await heartbeat.RecordStartAsync(JobNames.WeeklyReport);

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var reportService = scope.ServiceProvider.GetRequiredService<IWeeklyReportService>();

            // Weekly digest fires every Monday — covers the previous Mon–Sat week.
            await reportService.SendWeeklyReportsAsync();

            // Monthly digest only on the 1st Monday — covers the previous full month.
            if (isFirstMonday)
            {
                await reportService.SendMonthlyReportsAsync();
            }

            await heartbeat.RecordSuccessAsync(JobNames.WeeklyReport);
            _logger.LogInformation("Reports completed successfully.");
        }
        catch (Exception ex)
        {
            await heartbeat.RecordFailureAsync(JobNames.WeeklyReport, ex);
            _logger.LogError(ex, "Weekly/monthly report generation failed.");
        }
    }

    /// <summary>
    /// Returns true when the given UTC instant is on a Monday whose day-of-month
    /// is between 1 and 7 — i.e. the first Monday of that calendar month.
    /// </summary>
    private static bool IsFirstMondayOfMonth(DateTime utcNow)
        => utcNow.DayOfWeek == DayOfWeek.Monday && utcNow.Day <= 7;
}
