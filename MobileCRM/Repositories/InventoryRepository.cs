using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Connections;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class InventoryRepository : IInventoryRepository
{
    private readonly AppDbContext _db;
    public InventoryRepository(AppDbContext db) { _db = db; }

    public Task<OrganizationConnection?> GetActivePdmsConnectionAsync(int organizationId, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c =>
                c.OrganizationId == organizationId &&
                c.RemoteSystem == RemoteSystems.Pdms &&
                c.Status == ConnectionStatuses.Active, ct);

    public Task<List<InventoryProject>> ListProjectsForConnectionAsync(int connectionId, bool includeInactive, CancellationToken ct)
    {
        var q = _db.InventoryProjects.Where(p => p.OrganizationConnectionId == connectionId);
        if (!includeInactive) q = q.Where(p => p.IsActive);
        return q.OrderBy(p => p.Name).ToListAsync(ct);
    }

    public Task<InventoryProject?> GetProjectAsync(int organizationId, Guid projectId, CancellationToken ct) =>
        _db.InventoryProjects.FirstOrDefaultAsync(p => p.OrganizationId == organizationId && p.Id == projectId, ct);

    public Task<List<InventoryUnit>> ListUnitsForProjectAsync(Guid projectId, bool includeInactive, CancellationToken ct)
    {
        var q = _db.InventoryUnits.Where(u => u.InventoryProjectId == projectId);
        if (!includeInactive) q = q.Where(u => u.IsActive);
        return q.OrderBy(u => u.UnitNumber).ToListAsync(ct);
    }

    public async Task<DateTime?> GetLastSyncedAtAsync(int connectionId, CancellationToken ct)
    {
        // Project rows always exist when there's been at least one snapshot
        // pushed — a unit-only snapshot is not a valid input. Querying the
        // project table avoids a redundant union.
        var hasAny = await _db.InventoryProjects.AnyAsync(p => p.OrganizationConnectionId == connectionId, ct);
        if (!hasAny) return null;
        return await _db.InventoryProjects
            .Where(p => p.OrganizationConnectionId == connectionId)
            .MaxAsync(p => (DateTime?)p.SyncedAtUtc, ct);
    }

    public async Task ReplaceSnapshotAsync(
        int connectionId,
        IReadOnlyList<InventoryProject> projects,
        IReadOnlyList<InventoryUnit> units,
        CancellationToken ct)
    {
        // PDMS is the source of truth — wipe + rewrite the snapshot scoped to
        // this pairing. Cascade delete on InventoryProjects → InventoryUnits
        // means a single delete pass clears both, but we want explicit control
        // over the unit set in case the snapshot reorders project IDs (it
        // shouldn't, but the EF tracker doesn't know that).
        var existingUnits = await _db.InventoryUnits
            .Where(u => u.OrganizationConnectionId == connectionId)
            .ToListAsync(ct);
        if (existingUnits.Count > 0) _db.InventoryUnits.RemoveRange(existingUnits);

        var existingProjects = await _db.InventoryProjects
            .Where(p => p.OrganizationConnectionId == connectionId)
            .ToListAsync(ct);
        if (existingProjects.Count > 0) _db.InventoryProjects.RemoveRange(existingProjects);

        if (projects.Count > 0) await _db.InventoryProjects.AddRangeAsync(projects, ct);
        if (units.Count > 0) await _db.InventoryUnits.AddRangeAsync(units, ct);

        await _db.SaveChangesAsync(ct);
    }
}
