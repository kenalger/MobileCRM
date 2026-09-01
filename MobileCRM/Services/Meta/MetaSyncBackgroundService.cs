using MobileCRM.Repositories;
using MobileCRM.Services.Connections;

namespace MobileCRM.Services.Meta;

/// <summary>
/// Periodically pulls every active Page connection's Messenger conversations
/// from the Graph API and mirrors inbound messages into the CRM
/// (<see cref="IMetaGraphReader"/>). This is the "poll instead of webhook"
/// path (META_HANDOFF.md): it keeps the CRM in sync before Meta App Review
/// enables public webhook delivery, and is harmless once the webhook is live
/// because ingestion is idempotent on each message's Graph id.
///
/// Feature-flagged + configurable interval, with a scoped DI scope per tick
/// (mirrors <see cref="ConnectionCleanupService"/>). Disabled by default —
/// admins can sync on demand via POST /api/meta/page-connection/sync, and the
/// poller is opt-in via <c>Meta:Sync:Enabled</c>.
/// </summary>
public class MetaSyncBackgroundService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MetaSyncBackgroundService> _logger;

    public MetaSyncBackgroundService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<MetaSyncBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = _configuration.GetValue("Meta:Sync:Enabled", false);
        if (!enabled)
        {
            _logger.LogInformation("Meta conversation sync poller is disabled (Meta:Sync:Enabled=false). Use POST /api/meta/page-connection/sync for on-demand pulls.");
            return;
        }

        var intervalMinutes = _configuration.GetValue("Meta:Sync:IntervalMinutes", 15);
        if (intervalMinutes < 1) intervalMinutes = 1;
        _logger.LogInformation("Meta conversation sync poller started. Running every {Interval} minute(s).", intervalMinutes);

        // First pass on a short delay so startup migrations/seed finish first.
        try { await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            using (var heartbeatScope = _serviceProvider.CreateScope())
            {
                var heartbeat = heartbeatScope.ServiceProvider
                    .GetRequiredService<MobileCRM.Services.IJobHeartbeatService>();
                await heartbeat.RecordStartAsync(
                    MobileCRM.Services.JobNames.MetaSync, stoppingToken);

                try
                {
                    await SyncAllAsync(stoppingToken);
                    await heartbeat.RecordSuccessAsync(
                        MobileCRM.Services.JobNames.MetaSync, stoppingToken);
                }
                catch (Exception ex)
                {
                    await heartbeat.RecordFailureAsync(
                        MobileCRM.Services.JobNames.MetaSync, ex, stoppingToken);
                    _logger.LogError(ex, "Error during Meta conversation sync pass.");
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task SyncAllAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMetaRepository>();
        var crypto = scope.ServiceProvider.GetRequiredService<IConnectionCrypto>();
        var reader = scope.ServiceProvider.GetRequiredService<IMetaGraphReader>();

        var connections = await repo.GetActiveConnectionsAsync(ct);
        if (connections.Count == 0)
        {
            _logger.LogDebug("Meta sync poller: no active connections.");
            return;
        }

        foreach (var conn in connections)
        {
            if (ct.IsCancellationRequested) break;
            try
            {
                string token;
                try { token = crypto.Unprotect(conn.PageAccessTokenCiphertext); }
                catch
                {
                    _logger.LogWarning("Meta sync poller: token decrypt failed for page {PageId} — skipping.", conn.PageId);
                    continue;
                }

                await reader.SyncConnectionAsync(conn, token, ct);

                conn.LastSyncAtUtc = DateTime.UtcNow;
                await repo.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                // A bad/expired token on one org must not stop the others.
                _logger.LogError(ex, "Meta sync poller: failed for page {PageId}.", conn.PageId);
            }
        }
    }
}
