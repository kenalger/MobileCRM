using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IInventoryRepository
{
    /// <summary>
    /// Active <see cref="OrganizationConnection"/> for this CRM org that
    /// points at a PDMS remote. Used to gate the inventory feature and to
    /// scope all snapshot reads/writes.
    /// </summary>
    Task<OrganizationConnection?> GetActivePdmsConnectionAsync(int organizationId, CancellationToken ct);

    Task<List<InventoryProject>> ListProjectsForConnectionAsync(int connectionId, bool includeInactive, CancellationToken ct);

    Task<InventoryProject?> GetProjectAsync(int organizationId, Guid projectId, CancellationToken ct);

    Task<List<InventoryUnit>> ListUnitsForProjectAsync(Guid projectId, bool includeInactive, CancellationToken ct);

    /// <summary>Latest <see cref="InventoryProject.SyncedAtUtc"/> in this
    /// connection — used by the UI to render "data may be stale" hints.</summary>
    Task<DateTime?> GetLastSyncedAtAsync(int connectionId, CancellationToken ct);

    /// <summary>
    /// Replace the entire snapshot for this connection in one transaction:
    /// delete existing rows, insert the new ones. Caller has already filled
    /// in OrganizationId / OrganizationConnectionId on every row.
    /// </summary>
    Task ReplaceSnapshotAsync(
        int connectionId,
        IReadOnlyList<InventoryProject> projects,
        IReadOnlyList<InventoryUnit> units,
        CancellationToken ct);
}
