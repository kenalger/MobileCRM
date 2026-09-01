namespace MobileCRM.Services;

/// <summary>
/// Hosted service that fires the daily "new contacts &amp; deals" digest (see
/// <see cref="INewLeadsDailyDigestService"/>).
///
/// Schedule (PHT = UTC+8, default <c>NewLeadsDigest:HourUtc = 2</c> → 10:00 PHT):
///   fires <b>every day</b> at the configured UTC hour.
///
/// Same polling design as <see cref="IdleLeadDigestBackgroundService"/>: tick
/// once a minute and fire when (UTC hour == HourUtc) AND it hasn't already fired
/// on this UTC date. Polling (rather than a single long Task.Delay) survives
/// hosts that suspend idle apps; the in-memory "last fired" guard prevents a
/// duplicate send inside the same trigger hour.
/// </summary>
public class NewLeadsDailyDigestBackgroundService : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(1);

    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<NewLeadsDailyDigestBackgroundService> _logger;

    private DateTime? _lastFiredUtcDate;

    public NewLeadsDailyDigestBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<NewLeadsDailyDigestBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue("NewLeadsDigest:Enabled", false))
        {
            _logger.LogInformation("New-leads digest service is disabled.");
            return;
        }

        var hourUtc = _configuration.GetValue("NewLeadsDigest:HourUtc", 2);
        var phtHour = ((hourUtc % 24) + 8) % 24;
        _logger.LogInformation(
            "New-leads digest scheduler started. Fires daily at {Hour:D2}:00 UTC ({PhtHour:D2}:00 PHT). Polling every {Poll}s.",
            hourUtc, phtHour, (int)PollInterval.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAndRunAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "New-leads digest scheduler check failed.");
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
        var hourUtc = _configuration.GetValue("NewLeadsDigest:HourUtc", 2);
        var nowUtc = DateTime.UtcNow;

        if (nowUtc.Hour != hourUtc) return;
        if (_lastFiredUtcDate == nowUtc.Date) return;

        _lastFiredUtcDate = nowUtc.Date;

        using var scope = _serviceProvider.CreateScope();
        var heartbeat = scope.ServiceProvider.GetRequiredService<IJobHeartbeatService>();
        await heartbeat.RecordStartAsync(JobNames.NewLeadsDigest, ct);

        try
        {
            var digest = scope.ServiceProvider.GetRequiredService<INewLeadsDailyDigestService>();
            await digest.SendDailyDigestsAsync(ct);
            await heartbeat.RecordSuccessAsync(JobNames.NewLeadsDigest, ct);
        }
        catch (Exception ex)
        {
            // Record, then rethrow so the caller's existing log line still fires.
            await heartbeat.RecordFailureAsync(JobNames.NewLeadsDigest, ex, ct);
            throw;
        }
    }
}
