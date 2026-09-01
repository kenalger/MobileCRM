using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Connections;

namespace MobileCRM.Services.Connections;

/// <summary>
/// Daily janitor for dead cross-project connections. Deletes
/// <see cref="Models.OrganizationConnection"/> rows whose status is
/// <c>revoked</c> or <c>expired</c> (which covers both explicit revokes and
/// failed pairings — <see cref="ConnectionService.AcceptAsync"/> flips a row
/// to <c>expired</c> when remote confirm fails) and that haven't moved in
/// 7 days. <see cref="Models.ConnectionEvent"/> rows cascade-delete via the
/// FK configured in <see cref="AppDbContext"/>, so audit history goes with
/// the parent row.
///
/// Rows in <c>pending_outbound</c> / <c>pending_inbound</c> are left alone:
/// they may still pair, and stale ones get reaped naturally as soon as the
/// 15-minute verification code TTL flips them to <c>expired</c>.
///
/// Feature-flag + configurable interval + a scoped DbContext per tick so
/// the worker stays out of the long-lived DI scope.
/// </summary>
public class ConnectionCleanupService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ConnectionCleanupService> _logger;

    public ConnectionCleanupService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<ConnectionCleanupService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = _configuration.GetValue("ConnectionCleanup:Enabled", true);
        if (!enabled)
        {
            _logger.LogInformation("Connection cleanup service is disabled.");
            return;
        }

        var intervalHours = _configuration.GetValue("ConnectionCleanup:IntervalHours", 24);
        var retentionDays = _configuration.GetValue("ConnectionCleanup:RetentionDays", 7);
        _logger.LogInformation(
            "Connection cleanup service started. Running every {Interval}h, retaining dead rows for {Days} day(s).",
            intervalHours, retentionDays);

        while (!stoppingToken.IsCancellationRequested)
        {
            using (var heartbeatScope = _serviceProvider.CreateScope())
            {
                var heartbeat = heartbeatScope.ServiceProvider
                    .GetRequiredService<MobileCRM.Services.IJobHeartbeatService>();
                await heartbeat.RecordStartAsync(
                    MobileCRM.Services.JobNames.ConnectionCleanup, stoppingToken);

                try
                {
                    await PurgeExpiredAsync(retentionDays, stoppingToken);
                    await heartbeat.RecordSuccessAsync(
                        MobileCRM.Services.JobNames.ConnectionCleanup, stoppingToken);
                }
                catch (Exception ex)
                {
                    await heartbeat.RecordFailureAsync(
                        MobileCRM.Services.JobNames.ConnectionCleanup, ex, stoppingToken);
                    _logger.LogError(ex, "Error during connection cleanup pass.");
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromHours(intervalHours), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task PurgeExpiredAsync(int retentionDays, CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);

        var doomed = await context.OrganizationConnections
            .Where(c => (c.Status == ConnectionStatuses.Revoked
                         || c.Status == ConnectionStatuses.Expired)
                        && c.UpdatedAtUtc < cutoff)
            .ToListAsync(ct);

        if (doomed.Count == 0)
        {
            _logger.LogDebug("Connection cleanup: no rows past retention.");
            return;
        }

        context.OrganizationConnections.RemoveRange(doomed);
        await context.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Connection cleanup: deleted {Count} connection row(s) older than {Cutoff:O} (status revoked/expired).",
            doomed.Count, cutoff);
    }
}
