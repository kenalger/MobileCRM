namespace MobileCRM.Services.Trading;

/// <summary>
/// Hosted service that polls the General Trading ERP for the status of sales orders the
/// CRM pushed, and notifies deal owners when one is approved (see
/// <see cref="ITradingSoStatusService"/> and TRADING_SO_STATUS_HANDOFF.md).
///
/// <para>Interval-based rather than clock-based — unlike the digests, there is no natural
/// time of day for this; it just needs to be reasonably fresh. Default 15 minutes.
/// Polling (rather than one long Task.Delay) matches the other workers and survives hosts
/// that suspend idle apps.</para>
///
/// <para><b>Disabled by default.</b> The sweep decrypts a stored connection key on every
/// tick, unattended. Until DataProtection persists its key ring
/// (<c>SESSION_HANDOFF_2026-08-24.md</c> §4/§10), a container restart leaves every stored
/// ciphertext undecryptable and this worker would do nothing but log failures. Turn it on
/// with <c>TradingSoStatus:Enabled</c> once that fix has landed.</para>
/// </summary>
public class TradingSoStatusBackgroundService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TradingSoStatusBackgroundService> _logger;

    public TradingSoStatusBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<TradingSoStatusBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue("TradingSoStatus:Enabled", false))
        {
            _logger.LogInformation("Trading sales-order status sync is disabled.");
            return;
        }

        var interval = TimeSpan.FromMinutes(
            Math.Clamp(_configuration.GetValue("TradingSoStatus:IntervalMinutes", 15), 1, 1440));

        _logger.LogInformation(
            "Trading sales-order status sync started. Sweeping every {Minutes} minute(s).",
            (int)interval.TotalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Trading sales-order status sweep failed.");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var heartbeat = scope.ServiceProvider.GetRequiredService<IJobHeartbeatService>();
        await heartbeat.RecordStartAsync(JobNames.TradingSoStatus, ct);

        try
        {
            var sync = scope.ServiceProvider.GetRequiredService<ITradingSoStatusService>();
            var result = await sync.SyncAllAsync(ct);

            // Only worth a line when something actually happened — this ticks every
            // 15 minutes and is silent on the overwhelming majority of them.
            if (result.NotificationsSent > 0 || result.OrganizationsFailed > 0)
            {
                _logger.LogInformation(
                    "Trading SO status sweep: {Orgs} org(s), {Deals} deal(s), {Found} approved, " +
                    "{Sent} notified, {Failed} org(s) failed.",
                    result.OrganizationsScanned, result.DealsChecked, result.ApprovalsFound,
                    result.NotificationsSent, result.OrganizationsFailed);
            }

            await heartbeat.RecordSuccessAsync(JobNames.TradingSoStatus, ct);
        }
        catch (Exception ex)
        {
            // Record, then rethrow so the caller's log line still fires.
            await heartbeat.RecordFailureAsync(JobNames.TradingSoStatus, ex, ct);
            throw;
        }
    }
}
