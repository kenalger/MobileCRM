namespace MobileCRM.Services;

/// <summary>
/// Hosted service that fires the daily idle-lead digest (see
/// <see cref="IIdleLeadDigestService"/>).
///
/// Schedule (PHT = UTC+8, default <c>IdleLeadDigest:HourUtc = 2</c> → 10:00 PHT):
///   fires <b>every day</b> at the configured UTC hour.
///
/// Same polling design as <see cref="WeeklyReportBackgroundService"/>: tick once
/// a minute and fire when (UTC hour == HourUtc) AND it hasn't already fired on
/// this UTC date. Polling (rather than a single long Task.Delay) survives hosts
/// that suspend idle apps; the in-memory "last fired" guard prevents a duplicate
/// send inside the same trigger hour. A process restart mid-hour could in theory
/// re-fire, but reps opting in is infrequent and the digest is idempotent enough
/// that a rare double-send is acceptable.
/// </summary>
public class IdleLeadDigestBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<IdleLeadDigestBackgroundService> _logger;

    private DateTime? _lastFiredUtcDate;

    public IdleLeadDigestBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<IdleLeadDigestBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue("IdleLeadDigest:Enabled", false))
        {
            _logger.LogInformation("Idle-lead digest service is disabled.");
            return;
        }

        var hourUtc = _configuration.GetValue("IdleLeadDigest:HourUtc", 2);
        var phtHour = ((hourUtc % 24) + 8) % 24;
        _logger.LogInformation(
            "Idle-lead digest scheduler started. Fires daily at {Hour:D2}:00 UTC ({PhtHour:D2}:00 PHT). Polling every {Poll}s.",
            hourUtc, phtHour, (int)PollInterval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAndRunAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Idle-lead digest scheduler check failed.");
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

    private async Task CheckAndRunAsync(CancellationToken ct)
    {
        var hourUtc = _configuration.GetValue("IdleLeadDigest:HourUtc", 2);
        var nowUtc = DateTime.UtcNow;

        if (nowUtc.Hour != hourUtc) return;
        if (_lastFiredUtcDate == nowUtc.Date) return;

        _lastFiredUtcDate = nowUtc.Date;

        using var scope = _serviceProvider.CreateScope();
        var heartbeat = scope.ServiceProvider.GetRequiredService<IJobHeartbeatService>();
        await heartbeat.RecordStartAsync(JobNames.IdleLeadDigest, ct);

        try
        {
            var digest = scope.ServiceProvider.GetRequiredService<IIdleLeadDigestService>();
            await digest.SendDailyDigestsAsync(ct);
            await heartbeat.RecordSuccessAsync(JobNames.IdleLeadDigest, ct);
        }
        catch (Exception ex)
        {
            // Record, then rethrow so the caller's existing log line still fires.
            await heartbeat.RecordFailureAsync(JobNames.IdleLeadDigest, ex, ct);
            throw;
        }
    }
}
