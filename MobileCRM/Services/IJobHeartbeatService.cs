namespace MobileCRM.Services;

/// <summary>
/// Records background-worker runs so the Super Admin space can show whether
/// each one is alive. Registered as a singleton because the workers are
/// singletons — it opens its own scoped DbContext per call.
/// </summary>
public interface IJobHeartbeatService
{
    /// <summary>Marks a run as started. Safe to call before any work happens.</summary>
    Task RecordStartAsync(string jobName, CancellationToken ct = default);

    /// <summary>Marks the current run successful and resets the failure streak.</summary>
    Task RecordSuccessAsync(string jobName, CancellationToken ct = default);

    /// <summary>Marks the current run failed and increments the failure streak.</summary>
    Task RecordFailureAsync(string jobName, Exception exception, CancellationToken ct = default);
}

/// <summary>
/// Stable job identifiers. Kept as constants so the worker, the heartbeat row,
/// and the manual-trigger endpoint can never drift apart on spelling.
/// </summary>
public static class JobNames
{
    public const string MetaSync = "MetaSync";
    public const string IdleLeadDigest = "IdleLeadDigest";
    public const string NewLeadsDigest = "NewLeadsDigest";
    public const string WeeklyReport = "WeeklyReport";
    public const string ConnectionCleanup = "ConnectionCleanup";
    public const string TradingSoStatus = "TradingSoStatus";

    /// <summary>Every worker the Super Admin jobs page expects to see.</summary>
    public static readonly string[] All =
    {
        MetaSync, IdleLeadDigest, NewLeadsDigest, WeeklyReport, ConnectionCleanup, TradingSoStatus,
    };

    public static string DisplayName(string jobName) => jobName switch
    {
        MetaSync => "Meta / Facebook sync",
        IdleLeadDigest => "Idle lead digest",
        NewLeadsDigest => "New leads daily digest",
        WeeklyReport => "Weekly AI report",
        ConnectionCleanup => "Connection cleanup",
        TradingSoStatus => "Trading sales-order status sync",
        _ => jobName,
    };
}
