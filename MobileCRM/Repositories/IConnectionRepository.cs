using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IConnectionRepository
{
    Task<List<OrganizationConnection>> ListForOrgAsync(int organizationId, CancellationToken ct);
    Task<OrganizationConnection?> GetForOrgAsync(int organizationId, int connectionId, CancellationToken ct);
    Task<OrganizationConnection?> GetByVerificationHashAsync(string hash, CancellationToken ct);
    Task<OrganizationConnection?> GetByInboundKeyHashAsync(string hash, CancellationToken ct);
    /// <summary>Returns the active PDMS connection for an org, or null. Used
    /// by anything pushing to PDMS (inventory, reservations, …).</summary>
    Task<OrganizationConnection?> GetActivePdmsConnectionAsync(int organizationId, CancellationToken ct);
    /// <summary>Returns the active Movere connection for an org, or null. Used
    /// by the Convert-to-Dispatch push.</summary>
    Task<OrganizationConnection?> GetActiveMovereConnectionAsync(int organizationId, CancellationToken ct);
    /// <summary>Returns the active General Trading ERP connection for an org, or
    /// null. Used by the sales-order push / inventory reads (GENERAL orgs).</summary>
    Task<OrganizationConnection?> GetActiveTradingConnectionAsync(int organizationId, CancellationToken ct);
    /// <summary>
    /// Every active General Trading ERP connection, across all tenants. This is
    /// **deliberately not filtered by OrganizationId** — it is consumed only by the
    /// sales-order status background worker, which has no ambient tenant and must
    /// iterate every connected org, exactly like the other hosted services.
    /// It returns connection rows (which org is bound to which ERP company), never
    /// business data; the per-org work it drives is tenant-scoped normally.
    /// Do not call this from a request-scoped path. See TRADING_SO_STATUS_HANDOFF.md.
    /// </summary>
    Task<List<OrganizationConnection>> ListActiveTradingConnectionsAsync(CancellationToken ct);
    Task<OrganizationConnection> AddAsync(OrganizationConnection connection, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
    Task<List<ConnectionEvent>> ListEventsAsync(int connectionId, int take, CancellationToken ct);
    Task AddEventAsync(ConnectionEvent ev, CancellationToken ct);
}
