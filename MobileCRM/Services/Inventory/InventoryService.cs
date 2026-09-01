using MobileCRM.DTOs.Inventory;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Models;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;

namespace MobileCRM.Services.Inventory;

public class InventoryService : IInventoryService
{
    private readonly IInventoryRepository _repo;
    private readonly IOrganizationRepository _orgRepo;
    private readonly IRemoteConnectionClient _remote;
    private readonly IConnectionCrypto _crypto;
    private readonly ILogger<InventoryService> _log;

    public InventoryService(
        IInventoryRepository repo,
        IOrganizationRepository orgRepo,
        IRemoteConnectionClient remote,
        IConnectionCrypto crypto,
        ILogger<InventoryService> log)
    {
        _repo = repo;
        _orgRepo = orgRepo;
        _remote = remote;
        _crypto = crypto;
        _log = log;
    }

    public async Task<InventoryStatusResponse> GetStatusAsync(int organizationId, CancellationToken ct)
    {
        var org = await _orgRepo.GetByIdAsync(organizationId);
        var isRealty = string.Equals(org?.OrganizationType, OrganizationTypes.Realty, StringComparison.OrdinalIgnoreCase);
        if (!isRealty)
        {
            return new InventoryStatusResponse { IsEnabled = false, DisabledReason = "not_realty" };
        }

        var connection = await _repo.GetActivePdmsConnectionAsync(organizationId, ct);
        if (connection is null)
        {
            return new InventoryStatusResponse { IsEnabled = false, DisabledReason = "no_active_connection" };
        }

        var lastSyncedAt = await _repo.GetLastSyncedAtAsync(connection.Id, ct);
        return new InventoryStatusResponse
        {
            IsEnabled = true,
            HasSnapshot = lastSyncedAt.HasValue,
            LastSyncedAtUtc = lastSyncedAt,
            DisabledReason = null,
        };
    }

    public async Task<List<InventoryProjectResponse>> ListProjectsAsync(int organizationId, bool includeInactive, CancellationToken ct)
    {
        var connection = await EnsureEnabledAsync(organizationId, ct);
        if (connection is null) return new();
        var rows = await _repo.ListProjectsForConnectionAsync(connection.Id, includeInactive, ct);
        return rows.Select(MapProject).ToList();
    }

    public async Task<List<InventoryUnitResponse>> ListUnitsAsync(int organizationId, Guid projectId, bool includeInactive, CancellationToken ct)
    {
        var connection = await EnsureEnabledAsync(organizationId, ct);
        if (connection is null) return new();
        var project = await _repo.GetProjectAsync(organizationId, projectId, ct);
        if (project is null) throw new KeyNotFoundException("Inventory project not found.");
        // Belt-and-braces: a project that survived its connection being
        // revoked is data corruption. Return empty rather than leak units.
        if (project.OrganizationConnectionId != connection.Id) return new();

        var rows = await _repo.ListUnitsForProjectAsync(projectId, includeInactive, ct);
        return rows.Select(MapUnit).ToList();
    }

    public async Task<(int projects, int units)> PullFromRemoteAsync(int organizationId, CancellationToken ct)
    {
        // Pull-direction sync. CRM initiates, PDMS responds with the snapshot
        // inline. This is the only viable path when CRM is on a private
        // network — push fails as soon as PDMS tries to dial back into
        // localhost.
        var org = await _orgRepo.GetByIdAsync(organizationId);
        if (!string.Equals(org?.OrganizationType, OrganizationTypes.Realty, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Inventory pull is only available for REALTY organizations.");

        var connection = await _repo.GetActivePdmsConnectionAsync(organizationId, ct)
            ?? throw new InvalidOperationException("No active PDMS connection. Pair with a PDMS workspace first.");

        if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
            throw new InvalidOperationException("This connection has no outbound key stored. Revoke and re-pair.");

        var outboundKey = _crypto.Unprotect(connection.OutboundKeyCiphertext);
        var dump = await _remote.DumpInventoryAsync(
            connection.RemoteSystem, connection.RemoteFunctionsUrl, outboundKey, ct);

        if (!dump.Ok || dump.Snapshot is null)
        {
            throw new InvalidOperationException(
                $"Remote dump failed ({dump.StatusCode}): {dump.Error ?? "no snapshot returned"}");
        }

        return await ApplySnapshotAsync(organizationId, connection.Id, dump.Snapshot, ct);
    }

    public async Task<(int projects, int units)> ApplySnapshotAsync(int organizationId, int connectionId, InventorySnapshotPayload payload, CancellationToken ct)
    {
        // Project + unit lists are validated independently — a unit referring to
        // a project we don't see in the snapshot is dropped (logged, not thrown)
        // so a half-corrupt push never wipes the cache.
        var now = DateTime.UtcNow;

        var projects = new List<InventoryProject>(payload.Projects.Count);
        var projectMap = new Dictionary<string, InventoryProject>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in payload.Projects)
        {
            if (string.IsNullOrWhiteSpace(p.RemoteProjectId) || string.IsNullOrWhiteSpace(p.Name)) continue;
            var projectType = NormalizeProjectType(p.ProjectType);
            var row = new InventoryProject
            {
                Id = Guid.NewGuid(),
                OrganizationId = organizationId,
                OrganizationConnectionId = connectionId,
                RemoteProjectId = p.RemoteProjectId,
                Name = p.Name,
                ProjectType = projectType,
                IsActive = p.IsActive,
                SyncedAtUtc = now,
            };
            projects.Add(row);
            projectMap[p.RemoteProjectId] = row;
        }

        var units = new List<InventoryUnit>(payload.Units.Count);
        var orphanCount = 0;
        foreach (var u in payload.Units)
        {
            if (string.IsNullOrWhiteSpace(u.RemoteUnitId) || string.IsNullOrWhiteSpace(u.RemoteProjectId)) continue;
            if (!projectMap.TryGetValue(u.RemoteProjectId, out var owningProject))
            {
                orphanCount++;
                continue;
            }
            units.Add(new InventoryUnit
            {
                Id = Guid.NewGuid(),
                OrganizationId = organizationId,
                OrganizationConnectionId = connectionId,
                InventoryProjectId = owningProject.Id,
                RemoteUnitId = u.RemoteUnitId,
                UnitType = NormalizeUnitType(u.UnitType),
                UnitNumber = u.UnitNumber,
                UnitTypeCodeName = u.UnitTypeCodeName,
                UnitStatus = u.UnitStatus,
                ListPrice = u.ListPrice,
                FloorAreaSqm = u.FloorAreaSqm,
                LotAreaSqm = u.LotAreaSqm,
                IsActive = u.IsActive,
                SyncedAtUtc = now,
            });
        }

        if (orphanCount > 0)
        {
            _log.LogWarning("Inventory snapshot for connection {ConnectionId} contained {Count} unit(s) referencing unknown projects — dropped.",
                connectionId, orphanCount);
        }

        await _repo.ReplaceSnapshotAsync(connectionId, projects, units, ct);
        return (projects.Count, units.Count);
    }

    // ─── helpers ───

    /// <summary>Returns the active PDMS connection when the feature is enabled,
    /// or null when the org isn't REALTY or has no active pairing. Read endpoints
    /// degrade silently to empty lists rather than 4xx — the frontend already
    /// gates on /status.</summary>
    private async Task<OrganizationConnection?> EnsureEnabledAsync(int organizationId, CancellationToken ct)
    {
        var org = await _orgRepo.GetByIdAsync(organizationId);
        if (!string.Equals(org?.OrganizationType, OrganizationTypes.Realty, StringComparison.OrdinalIgnoreCase))
            return null;
        return await _repo.GetActivePdmsConnectionAsync(organizationId, ct);
    }

    private static string NormalizeProjectType(string? value)
    {
        if (string.Equals(value, "Vertical", StringComparison.OrdinalIgnoreCase)) return "Vertical";
        return "Horizontal";
    }

    private static string NormalizeUnitType(string? value)
    {
        if (string.Equals(value, "vertical", StringComparison.OrdinalIgnoreCase)) return "vertical";
        return "horizontal";
    }

    private static InventoryProjectResponse MapProject(InventoryProject p) => new()
    {
        Id = p.Id,
        Name = p.Name,
        ProjectType = p.ProjectType,
        IsActive = p.IsActive,
        SyncedAtUtc = p.SyncedAtUtc,
    };

    private static InventoryUnitResponse MapUnit(InventoryUnit u) => new()
    {
        Id = u.Id,
        ProjectId = u.InventoryProjectId,
        UnitType = u.UnitType,
        UnitNumber = u.UnitNumber,
        UnitTypeCodeName = u.UnitTypeCodeName,
        UnitStatus = u.UnitStatus,
        ListPrice = u.ListPrice,
        FloorAreaSqm = u.FloorAreaSqm,
        LotAreaSqm = u.LotAreaSqm,
        IsActive = u.IsActive,
    };
}
