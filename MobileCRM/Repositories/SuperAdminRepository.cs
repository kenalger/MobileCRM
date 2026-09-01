using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.SuperAdmin;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

/// <summary>
/// ⚠️ READ THIS BEFORE EDITING ⚠️
///
/// Multi-tenancy in this codebase is a hard invariant: every domain row carries
/// an OrganizationId and every repository query filters by it, because tenant
/// isolation lives entirely in the query layer (there is no row-level security).
///
/// This repository is the single, deliberate exception. The Super Admin space
/// exists to monitor the platform *across* organizations, so an OrganizationId
/// filter here would defeat the feature. Access is gated upstream by
/// <c>RequireSuperAdminAttribute</c>, which checks Users.IsSuperAdmin against
/// the database on every request.
///
/// Do not copy this pattern into any other repository, and do not add one here
/// that returns business data (opportunities, contacts, activities). The scope
/// is accounts and organizations only.
/// </summary>
public class SuperAdminRepository : ISuperAdminRepository
{
    private readonly AppDbContext _db;

    public SuperAdminRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<PlatformStatsResponse> GetStatsAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var sevenDaysAgo = now.AddDays(-7);
        var thirtyDaysAgo = now.AddDays(-30);
        var ninetyDaysAgo = now.AddDays(-90);

        // One grouped pass over Users instead of eight COUNT round-trips —
        // this runs on every Super Admin dashboard load.
        var userStats = await _db.Users
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Active = g.Count(u => !u.IsDisabled),
                Suspended = g.Count(u => u.IsDisabled && u.DisabledBySuperAdmin),
                SelfDisabled = g.Count(u => u.IsDisabled && !u.DisabledBySuperAdmin),
                Unverified = g.Count(u => !u.IsEmailVerified),
                SuperAdmins = g.Count(u => u.IsSuperAdmin),
                New7 = g.Count(u => u.CreatedAt >= sevenDaysAgo),
                New30 = g.Count(u => u.CreatedAt >= thirtyDaysAgo),
                Orphaned = g.Count(u => !u.OrganizationMemberships.Any()),
                ActiveLast7 = g.Count(u => u.LastSeenAtUtc != null && u.LastSeenAtUtc >= sevenDaysAgo),
                ActiveLast30 = g.Count(u => u.LastSeenAtUtc != null && u.LastSeenAtUtc >= thirtyDaysAgo),
                NeverSignedIn = g.Count(u => u.LastSeenAtUtc == null && u.LastLoginAtUtc == null),
                Dormant = g.Count(u => u.LastSeenAtUtc != null && u.LastSeenAtUtc < ninetyDaysAgo),
            })
            .FirstOrDefaultAsync(ct);

        var orgCount = await _db.Organizations.CountAsync(ct);

        return new PlatformStatsResponse
        {
            TotalUsers = userStats?.Total ?? 0,
            ActiveUsers = userStats?.Active ?? 0,
            SuspendedUsers = userStats?.Suspended ?? 0,
            SelfDisabledUsers = userStats?.SelfDisabled ?? 0,
            UnverifiedUsers = userStats?.Unverified ?? 0,
            SuperAdmins = userStats?.SuperAdmins ?? 0,
            TotalOrganizations = orgCount,
            NewUsersLast7Days = userStats?.New7 ?? 0,
            NewUsersLast30Days = userStats?.New30 ?? 0,
            UsersWithoutOrganization = userStats?.Orphaned ?? 0,
            ActiveLast7Days = userStats?.ActiveLast7 ?? 0,
            ActiveLast30Days = userStats?.ActiveLast30 ?? 0,
            NeverSignedIn = userStats?.NeverSignedIn ?? 0,
            DormantUsers = userStats?.Dormant ?? 0,
        };
    }

    public async Task<(List<SuperAdminUserListItem> items, int totalCount)> GetUsersPagedAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        int? organizationId,
        CancellationToken ct = default)
    {
        var query = _db.Users.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(u =>
                u.Email.ToLower().Contains(term) ||
                u.FirstName.ToLower().Contains(term) ||
                u.LastName.ToLower().Contains(term));
        }

        // Dormancy thresholds are evaluated against a captured instant so the
        // filter and the returned DaysSinceLastSeen can't disagree.
        var now = DateTime.UtcNow;
        var dormantCutoff = now.AddDays(-90);

        query = status?.Trim().ToLowerInvariant() switch
        {
            "active" => query.Where(u => !u.IsDisabled),
            "suspended" => query.Where(u => u.IsDisabled && u.DisabledBySuperAdmin),
            "selfdisabled" => query.Where(u => u.IsDisabled && !u.DisabledBySuperAdmin),
            "disabled" => query.Where(u => u.IsDisabled),
            "unverified" => query.Where(u => !u.IsEmailVerified),
            "superadmin" => query.Where(u => u.IsSuperAdmin),
            // Never recorded any activity. Note this includes accounts created
            // before activity tracking shipped — the UI says so.
            "neversignedin" => query.Where(u => u.LastSeenAtUtc == null && u.LastLoginAtUtc == null),
            "dormant" => query.Where(u => u.LastSeenAtUtc != null && u.LastSeenAtUtc < dormantCutoff),
            _ => query,
        };

        if (organizationId is int orgId)
        {
            query = query.Where(u => u.OrganizationMemberships.Any(m => m.OrganizationId == orgId));
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(u => u.CreatedAt)
            .ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(u => new SuperAdminUserListItem
            {
                Id = u.Id,
                Email = u.Email,
                FirstName = u.FirstName,
                LastName = u.LastName,
                IsEmailVerified = u.IsEmailVerified,
                IsSuperAdmin = u.IsSuperAdmin,
                IsDisabled = u.IsDisabled,
                DisabledBySuperAdmin = u.DisabledBySuperAdmin,
                DisabledDate = u.DisabledDate,
                SuspensionReason = u.SuspensionReason,
                OrganizationCount = u.OrganizationMemberships.Count,
                Organizations = u.OrganizationMemberships
                    .Select(m => new SuperAdminUserOrganization
                    {
                        OrganizationId = m.OrganizationId,
                        OrganizationName = m.Organization.Name,
                        Role = m.Role,
                        JoinedAt = m.JoinedAt,
                    })
                    .ToList(),
                LastLoginAtUtc = u.LastLoginAtUtc,
                LastSeenAtUtc = u.LastSeenAtUtc,
                LastLoginIp = u.LastLoginIp,
                CreatedAt = u.CreatedAt,
                UpdatedAt = u.UpdatedAt,
            })
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task<SuperAdminUserDetail?> GetUserDetailAsync(int userId, CancellationToken ct = default)
    {
        var detail = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new SuperAdminUserDetail
            {
                Id = u.Id,
                Email = u.Email,
                FirstName = u.FirstName,
                LastName = u.LastName,
                IsEmailVerified = u.IsEmailVerified,
                IsSuperAdmin = u.IsSuperAdmin,
                IsDisabled = u.IsDisabled,
                DisabledBySuperAdmin = u.DisabledBySuperAdmin,
                DisabledDate = u.DisabledDate,
                SuspensionReason = u.SuspensionReason,
                DisabledByUserId = u.DisabledByUserId,
                SessionsInvalidAfterUtc = u.SessionsInvalidAfterUtc,
                AuthSub = u.AuthSub,
                CurrentOrganizationId = u.CurrentOrganizationId,
                OrganizationCount = u.OrganizationMemberships.Count,
                Organizations = u.OrganizationMemberships
                    .Select(m => new SuperAdminUserOrganization
                    {
                        OrganizationId = m.OrganizationId,
                        OrganizationName = m.Organization.Name,
                        Role = m.Role,
                        JoinedAt = m.JoinedAt,
                    })
                    .ToList(),
                LastLoginAtUtc = u.LastLoginAtUtc,
                LastSeenAtUtc = u.LastSeenAtUtc,
                LastLoginIp = u.LastLoginIp,
                CreatedAt = u.CreatedAt,
                UpdatedAt = u.UpdatedAt,
            })
            .FirstOrDefaultAsync(ct);

        if (detail == null) return null;

        if (detail.DisabledByUserId is int actorId)
        {
            detail.DisabledByEmail = await _db.Users
                .AsNoTracking()
                .Where(u => u.Id == actorId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync(ct);
        }

        detail.SuspensionHistory = await _db.SuperAdminAuditLogs
            .AsNoTracking()
            .Where(l => l.TargetUserId == userId)
            .OrderByDescending(l => l.CreatedAtUtc)
            .Select(l => new SuperAdminAuditEntry
            {
                Id = l.Id,
                ActorUserId = l.ActorUserId,
                ActorEmail = l.ActorEmail,
                Action = l.Action,
                TargetUserId = l.TargetUserId,
                TargetEmail = l.TargetEmail,
                TargetOrganizationId = l.TargetOrganizationId,
                TargetOrganizationName = l.TargetOrganizationName,
                Reason = l.Reason,
                IpAddress = l.IpAddress,
                CreatedAtUtc = l.CreatedAtUtc,
            })
            .ToListAsync(ct);

        return detail;
    }

    /// <summary>Tracked entity — the caller mutates and saves it.</summary>
    public Task<User?> GetUserForSuspensionAsync(int userId, CancellationToken ct = default)
        => _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);

    public Task<List<SuperAdminOrgListItem>> GetOrganizationsAsync(CancellationToken ct = default)
        => _db.Organizations
            .AsNoTracking()
            .OrderBy(o => o.Name)
            .Select(o => new SuperAdminOrgListItem
            {
                Id = o.Id,
                Name = o.Name,
                OrganizationType = o.OrganizationType,
                MemberCount = _db.OrganizationMembers.Count(m => m.OrganizationId == o.Id),
                SuspendedMemberCount = _db.OrganizationMembers
                    .Count(m => m.OrganizationId == o.Id && m.User.IsDisabled && m.User.DisabledBySuperAdmin),
                CreatedAt = o.CreatedAt,
            })
            .ToListAsync(ct);

    public async Task<(List<SuperAdminAuditEntry> items, int totalCount)> GetAuditPagedAsync(
        int page,
        int pageSize,
        int? targetUserId,
        CancellationToken ct = default)
    {
        var query = _db.SuperAdminAuditLogs.AsNoTracking().AsQueryable();

        if (targetUserId is int target)
        {
            query = query.Where(l => l.TargetUserId == target);
        }

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(l => new SuperAdminAuditEntry
            {
                Id = l.Id,
                ActorUserId = l.ActorUserId,
                ActorEmail = l.ActorEmail,
                Action = l.Action,
                TargetUserId = l.TargetUserId,
                TargetEmail = l.TargetEmail,
                TargetOrganizationId = l.TargetOrganizationId,
                TargetOrganizationName = l.TargetOrganizationName,
                Reason = l.Reason,
                IpAddress = l.IpAddress,
                CreatedAtUtc = l.CreatedAtUtc,
            })
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public async Task AddAuditEntryAsync(SuperAdminAuditLog entry, CancellationToken ct = default)
    {
        await _db.SuperAdminAuditLogs.AddAsync(entry, ct);
    }

    public Task SaveChangesAsync(CancellationToken ct = default) => _db.SaveChangesAsync(ct);

    public async Task RemovePushTokensAsync(int userId, CancellationToken ct = default)
    {
        var tokens = await _db.DevicePushTokens.Where(t => t.UserId == userId).ToListAsync(ct);
        _db.DevicePushTokens.RemoveRange(tokens);
    }

    public Task<List<User>> GetUsersForSuspensionAsync(IEnumerable<int> userIds, CancellationToken ct = default)
    {
        var ids = userIds.Distinct().ToList();
        return _db.Users.Where(u => ids.Contains(u.Id)).ToListAsync(ct);
    }

    public Task<List<User>> GetOrganizationMemberUsersAsync(int organizationId, CancellationToken ct = default)
        => _db.Users
            .Where(u => u.OrganizationMemberships.Any(m => m.OrganizationId == organizationId))
            .ToListAsync(ct);

    public Task<Organization?> GetOrganizationAsync(int organizationId, CancellationToken ct = default)
        => _db.Organizations.FirstOrDefaultAsync(o => o.Id == organizationId, ct);

    public Task<int> CountOtherSuperAdminsAsync(int excludingUserId, CancellationToken ct = default)
        => _db.Users.CountAsync(u => u.IsSuperAdmin && u.Id != excludingUserId, ct);

    public Task<List<BackgroundJobHeartbeat>> GetJobHeartbeatsAsync(CancellationToken ct = default)
        => _db.BackgroundJobHeartbeats
            .AsNoTracking()
            .OrderBy(h => h.JobName)
            .ToListAsync(ct);

    /// <summary>
    /// The maintenance row is created lazily so a fresh database needs no seed
    /// migration. Tracked — callers mutate and save it.
    /// </summary>
    public async Task<PlatformMaintenance> GetOrCreateMaintenanceAsync(CancellationToken ct = default)
    {
        var existing = await _db.PlatformMaintenances.OrderBy(m => m.Id).FirstOrDefaultAsync(ct);
        if (existing != null) return existing;

        var created = new PlatformMaintenance
        {
            IsEnabled = false,
            UpdatedAtUtc = DateTime.UtcNow,
        };
        _db.PlatformMaintenances.Add(created);
        await _db.SaveChangesAsync(ct);
        return created;
    }
}
