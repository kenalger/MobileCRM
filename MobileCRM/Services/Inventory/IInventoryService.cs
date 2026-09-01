using MobileCRM.DTOs.Inventory;

namespace MobileCRM.Services.Inventory;

public interface IInventoryService
{
    /// <summary>Whether the deal-form inventory pickers should render for this
    /// org (REALTY org type + active PDMS connection), plus snapshot freshness.</summary>
    Task<InventoryStatusResponse> GetStatusAsync(int organizationId, CancellationToken ct);

    Task<List<InventoryProjectResponse>> ListProjectsAsync(int organizationId, bool includeInactive, CancellationToken ct);

    /// <summary>
    /// Units belonging to a project. <paramref name="unitType"/> defaults to
    /// the project's own type — passing it explicitly is only useful when the
    /// frontend has stale state.
    /// </summary>
    Task<List<InventoryUnitResponse>> ListUnitsAsync(int organizationId, Guid projectId, bool includeInactive, CancellationToken ct);

    /// <summary>
    /// Inbound from /api/connections/ingest when payload.kind ==
    /// "inventory.snapshot". Validates the payload, wipes the snapshot for
    /// the connection, and inserts the new one. Returns counts for the event log.
    /// </summary>
    Task<(int projects, int units)> ApplySnapshotAsync(int organizationId, int connectionId, InventorySnapshotPayload payload, CancellationToken ct);

    /// <summary>
    /// Pull-direction sync: ask the remote (PDMS) for its current snapshot
    /// and apply it locally. Used when CRM is not publicly reachable so
    /// the push path can't fire (dev laptops, NAT). Returns counts on success
    /// or throws InvalidOperationException with the remote error.
    /// </summary>
    Task<(int projects, int units)> PullFromRemoteAsync(int organizationId, CancellationToken ct);
}
