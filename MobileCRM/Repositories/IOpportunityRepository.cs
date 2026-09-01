using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IOpportunityRepository
{
    Task<Opportunity?> GetByIdAsync(Guid id, int organizationId);
    Task<(List<Opportunity> Items, int TotalCount, decimal TotalAmount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        int? ownerUserId = null,
        IReadOnlyList<int>? salesStageIds = null,
        IReadOnlyList<string>? statuses = null,
        IReadOnlyList<string>? ratings = null,
        IReadOnlyList<int>? ownerUserIds = null,
        IReadOnlyList<Guid>? personIds = null,
        bool releasedOnly = false);
    Task<Opportunity> CreateAsync(Opportunity opportunity);
    Task<Opportunity> UpdateAsync(Opportunity opportunity);

    /// <summary>
    /// Open, un-released deals owned by the given users whose most recent
    /// activity (or, if none, whose creation) is older than <paramref name="cutoffUtc"/>.
    /// Scoped by <b>owner</b> rather than organization on purpose: this backs the
    /// per-rep daily idle-lead DM digest, where the isolation boundary is the
    /// individual owner, not the tenant (a rep only ever sees their own deals).
    /// </summary>
    Task<List<IdleOpenDeal>> GetIdleOpenDealsForOwnersAsync(
        IReadOnlyCollection<int> ownerUserIds, DateTime cutoffUtc, CancellationToken ct = default);

    /// <summary>
    /// Deals in this org that have been pushed to the General Trading ERP as a
    /// sales order and are still awaiting the approval notification: a stamped
    /// <c>TradingSalesOrderId</c>, no <c>TradingSoApprovalNotifiedAtUtc</c>, and
    /// still open (a deal already closed Won/Lost has nothing to prompt about).
    /// Tracked entities — the caller stamps and saves them.
    /// See TRADING_SO_STATUS_HANDOFF.md.
    /// </summary>
    Task<List<Opportunity>> GetPushedAwaitingApprovalAsync(int organizationId, CancellationToken ct = default);
}

/// <summary>A single stale open deal, flattened for the idle-lead digest.</summary>
/// <param name="LastTouchUtc">Most recent activity timestamp, or the deal's
/// creation time when it has never had an activity.</param>
public record IdleOpenDeal(
    Guid Id, int OwnerUserId, int OrganizationId, string Name, decimal Amount, DateTime LastTouchUtc);
