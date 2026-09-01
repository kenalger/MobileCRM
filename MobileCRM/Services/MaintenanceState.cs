using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;

namespace MobileCRM.Services;

public record MaintenanceSnapshot(bool IsEnabled, string? Message, DateTime? ScheduledEndUtc);

/// <summary>
/// Cached view of the platform maintenance flag.
///
/// Both the login path and every authenticated request consult this, so it
/// cannot be a database read each time. A short TTL bounds staleness if the API
/// is ever scaled out; on a single instance
/// <see cref="Invalidate"/> from SuperAdminService makes the toggle immediate.
/// </summary>
public interface IMaintenanceState
{
    Task<MaintenanceSnapshot> GetAsync(CancellationToken ct = default);
    void Invalidate();
}

public class MaintenanceStateCache : IMaintenanceState
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(15);
    private static readonly MaintenanceSnapshot Off = new(false, null, null);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<MaintenanceStateCache> _logger;

    private MaintenanceSnapshot _cached = Off;
    private DateTime _cachedAtUtc = DateTime.MinValue;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public MaintenanceStateCache(IServiceScopeFactory scopeFactory, ILogger<MaintenanceStateCache> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task<MaintenanceSnapshot> GetAsync(CancellationToken ct = default)
    {
        if (DateTime.UtcNow - _cachedAtUtc < Ttl) return _cached;

        await _lock.WaitAsync(ct);
        try
        {
            // Re-check: another caller may have refreshed while we waited.
            if (DateTime.UtcNow - _cachedAtUtc < Ttl) return _cached;

            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var row = await db.PlatformMaintenances
                .AsNoTracking()
                .OrderBy(m => m.Id)
                .FirstOrDefaultAsync(ct);

            _cached = row == null
                ? Off
                : new MaintenanceSnapshot(row.IsEnabled, row.Message, row.ScheduledEndUtc);
            _cachedAtUtc = DateTime.UtcNow;

            return _cached;
        }
        catch (Exception ex)
        {
            // Fail OPEN. A database hiccup must not lock every user out of the
            // platform — that would turn a transient blip into a full outage.
            _logger.LogWarning(ex, "Could not read platform maintenance state; treating it as off.");
            return Off;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Invalidate() => _cachedAtUtc = DateTime.MinValue;
}
