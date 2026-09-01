using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Connections;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class ConnectionRepository : IConnectionRepository
{
    private readonly AppDbContext _db;
    public ConnectionRepository(AppDbContext db) { _db = db; }

    public Task<List<OrganizationConnection>> ListForOrgAsync(int organizationId, CancellationToken ct) =>
        _db.OrganizationConnections
            .Where(c => c.OrganizationId == organizationId)
            .OrderByDescending(c => c.CreatedAtUtc)
            .ToListAsync(ct);

    public Task<OrganizationConnection?> GetForOrgAsync(int organizationId, int connectionId, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c => c.OrganizationId == organizationId && c.Id == connectionId, ct);

    public Task<OrganizationConnection?> GetByVerificationHashAsync(string hash, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c =>
                c.VerificationCodeHash == hash &&
                c.Status == "pending_outbound", ct);

    public Task<OrganizationConnection?> GetByInboundKeyHashAsync(string hash, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c =>
                c.InboundKeyHash == hash &&
                c.Status == "active", ct);

    public Task<OrganizationConnection?> GetActivePdmsConnectionAsync(int organizationId, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c =>
                c.OrganizationId == organizationId &&
                c.RemoteSystem == RemoteSystems.Pdms &&
                c.Status == ConnectionStatuses.Active, ct);

    public Task<OrganizationConnection?> GetActiveMovereConnectionAsync(int organizationId, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c =>
                c.OrganizationId == organizationId &&
                c.RemoteSystem == RemoteSystems.Movere &&
                c.Status == ConnectionStatuses.Active, ct);

    public Task<OrganizationConnection?> GetActiveTradingConnectionAsync(int organizationId, CancellationToken ct) =>
        _db.OrganizationConnections
            .FirstOrDefaultAsync(c =>
                c.OrganizationId == organizationId &&
                c.RemoteSystem == RemoteSystems.GenTrade &&
                c.Status == ConnectionStatuses.Active, ct);

    // Cross-tenant by design — see the interface comment. Background worker only.
    public Task<List<OrganizationConnection>> ListActiveTradingConnectionsAsync(CancellationToken ct) =>
        _db.OrganizationConnections
            .Where(c =>
                c.RemoteSystem == RemoteSystems.GenTrade &&
                c.Status == ConnectionStatuses.Active)
            .OrderBy(c => c.OrganizationId)
            .ToListAsync(ct);

    public async Task<OrganizationConnection> AddAsync(OrganizationConnection connection, CancellationToken ct)
    {
        _db.OrganizationConnections.Add(connection);
        await _db.SaveChangesAsync(ct);
        return connection;
    }

    public Task SaveAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);

    public Task<List<ConnectionEvent>> ListEventsAsync(int connectionId, int take, CancellationToken ct) =>
        _db.ConnectionEvents
            .Where(e => e.OrganizationConnectionId == connectionId)
            .OrderByDescending(e => e.CreatedAtUtc)
            .Take(take)
            .ToListAsync(ct);

    public async Task AddEventAsync(ConnectionEvent ev, CancellationToken ct)
    {
        _db.ConnectionEvents.Add(ev);
        await _db.SaveChangesAsync(ct);
    }
}
