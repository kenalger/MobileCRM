using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Services;

/// <summary>
/// Singleton — the background workers that call it are singletons too, so it
/// resolves a scoped AppDbContext per call rather than holding one.
///
/// Every method swallows its own exceptions. Heartbeat recording is
/// observability: it must never be the reason a background job dies.
/// </summary>
public class JobHeartbeatService : IJobHeartbeatService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<JobHeartbeatService> _logger;

    public JobHeartbeatService(IServiceScopeFactory scopeFactory, ILogger<JobHeartbeatService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public Task RecordStartAsync(string jobName, CancellationToken ct = default)
        => UpdateAsync(jobName, row =>
        {
            row.LastStartedAtUtc = DateTime.UtcNow;
            row.LastStatus = "Running";
            row.RunCount += 1;
        }, ct);

    public Task RecordSuccessAsync(string jobName, CancellationToken ct = default)
        => UpdateAsync(jobName, row =>
        {
            var now = DateTime.UtcNow;
            row.LastCompletedAtUtc = now;
            row.LastStatus = "Success";
            row.LastError = null;
            row.ConsecutiveFailures = 0;
            row.LastDurationMs = DurationSince(row.LastStartedAtUtc, now);
        }, ct);

    public Task RecordFailureAsync(string jobName, Exception exception, CancellationToken ct = default)
        => UpdateAsync(jobName, row =>
        {
            var now = DateTime.UtcNow;
            row.LastCompletedAtUtc = now;
            row.LastStatus = "Failed";
            // Message + type only. A full stack trace would blow past the
            // column and isn't what the panel is for — the log has the detail.
            var text = $"{exception.GetType().Name}: {exception.Message}";
            row.LastError = text.Length > 2000 ? text[..2000] : text;
            row.ConsecutiveFailures += 1;
            row.LastDurationMs = DurationSince(row.LastStartedAtUtc, now);
        }, ct);

    private static int? DurationSince(DateTime? startedAt, DateTime completedAt)
    {
        if (startedAt == null) return null;
        var ms = (completedAt - startedAt.Value).TotalMilliseconds;
        // A negative or absurd value means the row was written by another
        // instance mid-run; reporting nothing beats reporting nonsense.
        if (ms < 0 || ms > int.MaxValue) return null;
        return (int)ms;
    }

    private async Task UpdateAsync(string jobName, Action<BackgroundJobHeartbeat> mutate, CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var row = await db.BackgroundJobHeartbeats
                .FirstOrDefaultAsync(h => h.JobName == jobName, ct);

            if (row == null)
            {
                row = new BackgroundJobHeartbeat { JobName = jobName };
                db.BackgroundJobHeartbeats.Add(row);
            }

            mutate(row);
            row.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record heartbeat for job {JobName}.", jobName);
        }
    }
}
