using MobileCRM.DTOs.SuperAdmin;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

/// <summary>
/// Platform-wide (cross-organization) reads for the Super Admin space, plus the
/// two suspension writes.
///
/// ⚠️ This is the ONLY repository in the codebase that does not filter by
/// OrganizationId. Platform-wide visibility is the entire point of the Super
/// Admin space — see the class comment on the implementation before "fixing" it.
///
/// The write surface is deliberately two methods. There is no delete and no
/// update of business data anywhere in this interface.
/// </summary>
public interface ISuperAdminRepository
{
    Task<PlatformStatsResponse> GetStatsAsync(CancellationToken ct = default);

    Task<(List<SuperAdminUserListItem> items, int totalCount)> GetUsersPagedAsync(
        int page,
        int pageSize,
        string? search,
        string? status,
        int? organizationId,
        CancellationToken ct = default);

    Task<SuperAdminUserDetail?> GetUserDetailAsync(int userId, CancellationToken ct = default);

    Task<User?> GetUserForSuspensionAsync(int userId, CancellationToken ct = default);

    Task<List<SuperAdminOrgListItem>> GetOrganizationsAsync(CancellationToken ct = default);

    Task<(List<SuperAdminAuditEntry> items, int totalCount)> GetAuditPagedAsync(
        int page,
        int pageSize,
        int? targetUserId,
        CancellationToken ct = default);

    Task AddAuditEntryAsync(SuperAdminAuditLog entry, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Removes a user's push tokens so a suspended account stops receiving FCM.</summary>
    Task RemovePushTokensAsync(int userId, CancellationToken ct = default);

    /// <summary>Tracked users by id — for bulk operations.</summary>
    Task<List<User>> GetUsersForSuspensionAsync(IEnumerable<int> userIds, CancellationToken ct = default);

    /// <summary>Tracked members of an organization — for org-wide suspension.</summary>
    Task<List<User>> GetOrganizationMemberUsersAsync(int organizationId, CancellationToken ct = default);

    Task<Organization?> GetOrganizationAsync(int organizationId, CancellationToken ct = default);

    /// <summary>
    /// Count of super admins other than <paramref name="excludingUserId"/>.
    /// Guards revocation so the platform can never end up with zero.
    /// </summary>
    Task<int> CountOtherSuperAdminsAsync(int excludingUserId, CancellationToken ct = default);

    // ── Background jobs ──
    Task<List<BackgroundJobHeartbeat>> GetJobHeartbeatsAsync(CancellationToken ct = default);

    // ── Maintenance ──
    Task<PlatformMaintenance> GetOrCreateMaintenanceAsync(CancellationToken ct = default);
}
