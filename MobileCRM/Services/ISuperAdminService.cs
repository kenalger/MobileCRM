using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.SuperAdmin;

namespace MobileCRM.Services;

/// <summary>
/// Platform monitoring + account suspension for the Super Admin space.
///
/// The write surface is intentionally two methods: suspend and reinstate.
/// Nothing here deletes or edits business data, and nothing should be added
/// that does — that capability belongs to the org-scoped Admin surface.
/// </summary>
public interface ISuperAdminService
{
    Task<PlatformStatsResponse> GetStatsAsync(CancellationToken ct = default);

    Task<PagedResponse<SuperAdminUserListItem>> GetUsersAsync(
        int page, int pageSize, string? search, string? status, int? organizationId,
        CancellationToken ct = default);

    Task<SuperAdminUserDetail?> GetUserAsync(int userId, CancellationToken ct = default);

    /// <summary>Blocks login and kills the target's live sessions.</summary>
    Task<SuperAdminUserDetail> SuspendAsync(
        int targetUserId, string reason, int actorUserId, string? ipAddress,
        CancellationToken ct = default);

    /// <summary>Lifts a super-admin suspension. The user must sign in again.</summary>
    Task<SuperAdminUserDetail> ReinstateAsync(
        int targetUserId, int actorUserId, string? ipAddress,
        CancellationToken ct = default);

    /// <summary>
    /// Ends every active session for a user without disabling the account.
    /// The right response to a suspected compromised session when the person
    /// themselves has done nothing wrong.
    /// </summary>
    Task<SuperAdminUserDetail> ForceSignOutAsync(
        int targetUserId, int actorUserId, string? ipAddress, CancellationToken ct = default);

    Task<SuperAdminUserDetail> SetSuperAdminAsync(
        int targetUserId, bool isSuperAdmin, int actorUserId, string? ipAddress,
        CancellationToken ct = default);

    /// <summary>
    /// Sends the standard password-reset code to the user's own address. The
    /// caller never sees or sets the password — this only kicks off the
    /// existing self-service flow on the user's behalf.
    /// </summary>
    Task SendPasswordResetAsync(
        int targetUserId, int actorUserId, string? ipAddress, CancellationToken ct = default);

    Task<BulkActionResult> BulkSuspendAsync(
        List<int> userIds, string reason, int actorUserId, string? ipAddress,
        CancellationToken ct = default);

    Task<BulkActionResult> BulkReinstateAsync(
        List<int> userIds, int actorUserId, string? ipAddress, CancellationToken ct = default);

    Task<BulkActionResult> SuspendOrganizationAsync(
        int organizationId, string reason, int actorUserId, string? ipAddress,
        CancellationToken ct = default);

    Task<BulkActionResult> ReinstateOrganizationAsync(
        int organizationId, int actorUserId, string? ipAddress, CancellationToken ct = default);

    Task<List<SuperAdminOrgListItem>> GetOrganizationsAsync(CancellationToken ct = default);

    Task<PagedResponse<SuperAdminAuditEntry>> GetAuditAsync(
        int page, int pageSize, int? targetUserId, CancellationToken ct = default);

    // ── Background jobs ──
    Task<List<BackgroundJobStatus>> GetJobsAsync(CancellationToken ct = default);

    // ── Maintenance ──
    Task<MaintenanceStatusResponse> GetMaintenanceAsync(CancellationToken ct = default);

    Task<MaintenanceStatusResponse> SetMaintenanceAsync(
        SetMaintenanceRequest request, int actorUserId, string? ipAddress,
        CancellationToken ct = default);
}
