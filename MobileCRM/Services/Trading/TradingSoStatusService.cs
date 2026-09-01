using MobileCRM.Data;
using MobileCRM.DTOs.Trading;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services.Trading;

/// <inheritdoc cref="ITradingSoStatusService"/>
public class TradingSoStatusService : ITradingSoStatusService
{
    /// <summary>
    /// ERP statuses that mean "the order was accepted". Approved is the trigger, but an
    /// order can move Draft → Approved → Delivered between two polls, so anything past
    /// Approved counts too — otherwise a fast-moving order is silently missed.
    /// Cancelled / Rejected are deliberately absent: they are no-ops for now, because
    /// nothing here should imply a deal is Lost. See TRADING_SO_STATUS_HANDOFF.md §5.
    /// </summary>
    private static readonly HashSet<string> ApprovedOrBeyond =
        new(StringComparer.OrdinalIgnoreCase) { "Approved", "Partial", "Delivered", "Closed" };

    /// <summary>Notification.Type for the approval prompt (column is MaxLength 30).</summary>
    public const string NotificationType = "TradingSoApproved";

    private readonly IConnectionRepository _connections;
    private readonly IOpportunityRepository _opportunities;
    private readonly ITradingErpService _erp;
    private readonly AppDbContext _context;
    private readonly ILogger<TradingSoStatusService> _log;

    public TradingSoStatusService(
        IConnectionRepository connections,
        IOpportunityRepository opportunities,
        ITradingErpService erp,
        AppDbContext context,
        ILogger<TradingSoStatusService> log)
    {
        _connections = connections;
        _opportunities = opportunities;
        _erp = erp;
        _context = context;
        _log = log;
    }

    public async Task<TradingSoSyncResult> SyncAllAsync(CancellationToken ct)
    {
        var connections = await _connections.ListActiveTradingConnectionsAsync(ct);
        var total = new TradingSoSyncResult();

        foreach (var connection in connections)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var one = await SyncOrgAsync(connection.OrganizationId, ct);
                total.OrganizationsScanned += one.OrganizationsScanned;
                total.DealsChecked += one.DealsChecked;
                total.ApprovalsFound += one.ApprovalsFound;
                total.NotificationsSent += one.NotificationsSent;
            }
            catch (Exception ex)
            {
                // One org's ERP being unreachable (or its stored key being
                // undecryptable) must not stop the rest of the sweep.
                total.OrganizationsFailed++;
                _log.LogError(ex,
                    "Trading SO status sync failed for organization {OrgId}.",
                    connection.OrganizationId);
            }
        }

        return total;
    }

    public async Task<TradingSoSyncResult> SyncOrgAsync(int organizationId, CancellationToken ct)
    {
        var result = new TradingSoSyncResult();

        var status = await _erp.GetStatusAsync(organizationId, ct);
        if (!status.IsEnabled) return result;   // not GENERAL, or no active connection
        result.OrganizationsScanned = 1;

        var deals = await _opportunities.GetPushedAwaitingApprovalAsync(organizationId, ct);
        if (deals.Count == 0) return result;
        result.DealsChecked = deals.Count;

        // Last-SO-wins: the deal carries only the most recent push, so that is the
        // order we check. The notification names the soNo so a human can tell which
        // one approved if a deal has several. See TRADING_SO_STATUS_HANDOFF.md §4.
        var soIds = deals.Select(d => d.TradingSalesOrderId!.Value).ToList();
        var statuses = await _erp.GetSalesOrderStatusesAsync(organizationId, soIds, ct);
        if (statuses.Count == 0) return result;

        var byId = statuses
            .GroupBy(s => s.Id)
            .ToDictionary(g => g.Key, g => g.First());

        var now = DateTime.UtcNow;
        var today = now.Date;
        var newNotifications = new List<Notification>();

        foreach (var deal in deals)
        {
            if (!byId.TryGetValue(deal.TradingSalesOrderId!.Value, out var so)) continue;
            if (string.IsNullOrWhiteSpace(so.Status) || !ApprovedOrBeyond.Contains(so.Status)) continue;

            result.ApprovalsFound++;

            // Stamp the observation and the notification separately — see the
            // Opportunity model comment on why these are two columns.
            deal.TradingSoApprovedStatus = so.Status;
            deal.TradingSoApprovedAtUtc = now;
            deal.TradingSoApprovalNotifiedAtUtc = now;
            deal.UpdatedAtUtc = now;

            var soNo = string.IsNullOrWhiteSpace(so.SoNo) ? $"#{so.Id}" : so.SoNo!;
            var company = string.IsNullOrWhiteSpace(status.CompanyName) ? "the ERP" : status.CompanyName!;

            newNotifications.Add(new Notification
            {
                UserId = deal.OwnerUserId,
                OrganizationId = organizationId,
                ProspectId = deal.Id,
                Type = NotificationType,
                Message = Truncate(
                    $"Sales order {soNo} for \"{deal.Name}\" is {so.Status!.ToLowerInvariant()} in {company}. " +
                    "Mark this deal as Won?", 500),
                IsRead = false,
                CreatedAtUtc = now,
                NotificationDateUtc = today,
            });

            // Audit only — this is an observation, NOT a status change. The deal
            // stays Open until a human confirms.
            _context.OpportunityHistories.Add(new OpportunityHistory
            {
                Id = Guid.NewGuid(),
                OpportunityId = deal.Id,
                OrganizationId = organizationId,
                Type = "TradingSoApproved",
                OldValue = $"SO:{soNo}",
                NewValue = Truncate($"ERP status:{so.Status}", 500),
                ChangedByUserId = null,   // system
                CreatedAtUtc = now,
            });
        }

        if (newNotifications.Count == 0) return result;

        // Added to the context directly rather than via INotificationRepository so the
        // stamps, the history rows and the notifications land in ONE SaveChanges — a
        // deal must never be marked notified without its notification existing — and so
        // the CancellationToken is honoured (the repo's CreateRangeAsync takes none).
        _context.Notifications.AddRange(newNotifications);
        await _context.SaveChangesAsync(ct);

        result.NotificationsSent = newNotifications.Count;
        _log.LogInformation(
            "Trading SO status sync: org {OrgId} — {Checked} checked, {Found} approved, {Sent} notified.",
            organizationId, result.DealsChecked, result.ApprovalsFound, result.NotificationsSent);

        return result;
    }

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value.Substring(0, max);
}
