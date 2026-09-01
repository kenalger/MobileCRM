using Microsoft.Extensions.Caching.Memory;
using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.SuperAdmin;
using MobileCRM.Middleware;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class SuperAdminService : ISuperAdminService
{
    private readonly ISuperAdminRepository _repo;
    private readonly IMemoryCache _cache;
    private readonly IConfiguration _configuration;
    private readonly IAuthService _auth;
    private readonly IMaintenanceState _maintenanceCache;
    private readonly ILogger<SuperAdminService> _logger;

    public SuperAdminService(
        ISuperAdminRepository repo,
        IMemoryCache cache,
        IConfiguration configuration,
        IAuthService auth,
        IMaintenanceState maintenanceCache,
        ILogger<SuperAdminService> logger)
    {
        _repo = repo;
        _cache = cache;
        _configuration = configuration;
        _auth = auth;
        _maintenanceCache = maintenanceCache;
        _logger = logger;
    }

    public Task<PlatformStatsResponse> GetStatsAsync(CancellationToken ct = default)
        => _repo.GetStatsAsync(ct);

    public async Task<PagedResponse<SuperAdminUserListItem>> GetUsersAsync(
        int page, int pageSize, string? search, string? status, int? organizationId,
        CancellationToken ct = default)
    {
        var (items, totalCount) = await _repo.GetUsersPagedAsync(
            page, pageSize, search, status, organizationId, ct);

        return new PagedResponse<SuperAdminUserListItem>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
        };
    }

    public Task<SuperAdminUserDetail?> GetUserAsync(int userId, CancellationToken ct = default)
        => _repo.GetUserDetailAsync(userId, ct);

    public async Task<SuperAdminUserDetail> SuspendAsync(
        int targetUserId, string reason, int actorUserId, string? ipAddress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("A reason is required when suspending an account.");
        }

        var target = await _repo.GetUserForSuspensionAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");

        // Guardrail: locking yourself out of the only surface that can unlock
        // you is unrecoverable without direct DB access.
        if (targetUserId == actorUserId)
        {
            throw new InvalidOperationException("You cannot suspend your own account.");
        }

        // Guardrail: super admins are peers. Letting one suspend another turns
        // the space into a race for whoever clicks first.
        if (target.IsSuperAdmin)
        {
            throw new InvalidOperationException(
                "Super admin accounts cannot be suspended. Revoke super admin access first.");
        }

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        // Idempotent: re-suspending an already-suspended account is a no-op
        // success, but still refresh the reason and the session cutoff.
        var now = DateTime.UtcNow;
        target.IsDisabled = true;
        target.DisabledBySuperAdmin = true;
        target.DisabledByUserId = actorUserId;
        target.SuspensionReason = reason.Trim();
        target.DisabledDate = now;
        target.SessionsInvalidAfterUtc = now;
        target.UpdatedAt = now;

        // Same treatment AccountService.DisableAsync gives a self-disable:
        // stop FCM delivery immediately rather than pushing to a dead account.
        await _repo.RemovePushTokensAsync(targetUserId, ct);

        await _repo.AddAuditEntryAsync(new SuperAdminAuditLog
        {
            ActorUserId = actorUserId,
            ActorEmail = actor.Email,
            Action = "Suspend",
            TargetUserId = targetUserId,
            TargetEmail = target.Email,
            Reason = reason.Trim(),
            IpAddress = ipAddress,
            CreatedAtUtc = now,
        }, ct);

        await _repo.SaveChangesAsync(ct);
        InvalidateSessionCache(targetUserId);

        _logger.LogWarning(
            "Super admin {ActorEmail} suspended user {TargetEmail} (id {TargetUserId}). Reason: {Reason}",
            actor.Email, target.Email, targetUserId, reason.Trim());

        return await _repo.GetUserDetailAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");
    }

    public async Task<SuperAdminUserDetail> ReinstateAsync(
        int targetUserId, int actorUserId, string? ipAddress,
        CancellationToken ct = default)
    {
        var target = await _repo.GetUserForSuspensionAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");

        if (!target.IsDisabled)
        {
            throw new InvalidOperationException("This account is already active.");
        }

        // A self-disabled account is the user's own choice — reinstating it
        // from here would override that. They re-enable via the emailed code.
        if (!target.DisabledBySuperAdmin)
        {
            throw new InvalidOperationException(
                "This account was disabled by the user, not by an administrator. " +
                "They can re-enable it themselves by verifying their email.");
        }

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var now = DateTime.UtcNow;
        target.IsDisabled = false;
        target.DisabledBySuperAdmin = false;
        target.DisabledByUserId = null;
        target.SuspensionReason = null;
        target.DisabledDate = null;
        target.UpdatedAt = now;

        // SessionsInvalidAfterUtc is deliberately left in place — the tokens
        // minted before the suspension stay dead. The user signs in again,
        // which is the correct outcome.

        await _repo.AddAuditEntryAsync(new SuperAdminAuditLog
        {
            ActorUserId = actorUserId,
            ActorEmail = actor.Email,
            Action = "Reinstate",
            TargetUserId = targetUserId,
            TargetEmail = target.Email,
            Reason = null,
            IpAddress = ipAddress,
            CreatedAtUtc = now,
        }, ct);

        await _repo.SaveChangesAsync(ct);
        InvalidateSessionCache(targetUserId);

        _logger.LogWarning(
            "Super admin {ActorEmail} reinstated user {TargetEmail} (id {TargetUserId}).",
            actor.Email, target.Email, targetUserId);

        return await _repo.GetUserDetailAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");
    }

    public async Task<SuperAdminUserDetail> ForceSignOutAsync(
        int targetUserId, int actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var target = await _repo.GetUserForSuspensionAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var now = DateTime.UtcNow;
        // Only the cutoff moves — the account stays enabled and the user can
        // sign straight back in. That's the difference from suspension.
        target.SessionsInvalidAfterUtc = now;
        target.UpdatedAt = now;

        await _repo.RemovePushTokensAsync(targetUserId, ct);

        await _repo.AddAuditEntryAsync(BuildAudit(
            actor, "ForceSignOut", target, null, ipAddress, now), ct);

        await _repo.SaveChangesAsync(ct);
        InvalidateSessionCache(targetUserId);

        _logger.LogWarning(
            "Super admin {ActorEmail} force-signed-out user {TargetEmail} (id {TargetUserId}).",
            actor.Email, target.Email, targetUserId);

        return await _repo.GetUserDetailAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");
    }

    public async Task<SuperAdminUserDetail> SetSuperAdminAsync(
        int targetUserId, bool isSuperAdmin, int actorUserId, string? ipAddress,
        CancellationToken ct = default)
    {
        var target = await _repo.GetUserForSuspensionAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        if (target.IsSuperAdmin == isSuperAdmin)
        {
            // Idempotent — nothing to do, and no audit noise for a no-op.
            return await _repo.GetUserDetailAsync(targetUserId, ct)
                ?? throw new KeyNotFoundException("User not found.");
        }

        if (isSuperAdmin)
        {
            // Granting platform-wide access to an account nobody has verified
            // control of is how this feature gets abused.
            if (!target.IsEmailVerified)
            {
                throw new InvalidOperationException(
                    "This account's email is not verified. Verify it before granting super admin access.");
            }

            if (target.IsDisabled)
            {
                throw new InvalidOperationException(
                    "Reinstate this account before granting super admin access.");
            }
        }
        else
        {
            // Revoking the last super admin would lock everyone out of the
            // space that grants the role — unrecoverable without DB access.
            var others = await _repo.CountOtherSuperAdminsAsync(targetUserId, ct);
            if (others == 0)
            {
                throw new InvalidOperationException(
                    "This is the only super admin. Grant the role to another account before revoking it.");
            }
        }

        var now = DateTime.UtcNow;
        target.IsSuperAdmin = isSuperAdmin;
        target.UpdatedAt = now;

        await _repo.AddAuditEntryAsync(BuildAudit(
            actor,
            isSuperAdmin ? "GrantSuperAdmin" : "RevokeSuperAdmin",
            target, null, ipAddress, now), ct);

        await _repo.SaveChangesAsync(ct);

        _logger.LogWarning(
            "Super admin {ActorEmail} {Action} super admin for {TargetEmail} (id {TargetUserId}).",
            actor.Email, isSuperAdmin ? "granted" : "revoked", target.Email, targetUserId);

        return await _repo.GetUserDetailAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");
    }

    public async Task SendPasswordResetAsync(
        int targetUserId, int actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var target = await _repo.GetUserForSuspensionAsync(targetUserId, ct)
            ?? throw new KeyNotFoundException("User not found.");

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        if (target.AuthSub != null)
        {
            // Their credentials live in Paylalo, not here — a CRM reset code
            // would be meaningless and the user would be left confused.
            throw new InvalidOperationException(
                "This account signs in through Paylalo. Its password must be reset there.");
        }

        // Reuses the existing self-service flow verbatim: the code goes to the
        // user's own address and the super admin never sees it.
        await _auth.ForgotPasswordAsync(new DTOs.ForgotPasswordRequest { Email = target.Email });

        await _repo.AddAuditEntryAsync(BuildAudit(
            actor, "PasswordResetSent", target, null, ipAddress, DateTime.UtcNow), ct);

        await _repo.SaveChangesAsync(ct);

        _logger.LogInformation(
            "Super admin {ActorEmail} triggered a password reset for {TargetEmail}.",
            actor.Email, target.Email);
    }

    public async Task<BulkActionResult> BulkSuspendAsync(
        List<int> userIds, string reason, int actorUserId, string? ipAddress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("A reason is required when suspending accounts.");
        }

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var targets = await _repo.GetUsersForSuspensionAsync(userIds, ct);
        return await ApplyBulkSuspendAsync(
            targets, reason.Trim(), actor, ipAddress, userIds.Distinct().Count(), null, ct);
    }

    public async Task<BulkActionResult> BulkReinstateAsync(
        List<int> userIds, int actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var targets = await _repo.GetUsersForSuspensionAsync(userIds, ct);
        return await ApplyBulkReinstateAsync(
            targets, actor, ipAddress, userIds.Distinct().Count(), null, ct);
    }

    public async Task<BulkActionResult> SuspendOrganizationAsync(
        int organizationId, string reason, int actorUserId, string? ipAddress,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("A reason is required when suspending an organization.");
        }

        var org = await _repo.GetOrganizationAsync(organizationId, ct)
            ?? throw new KeyNotFoundException("Organization not found.");

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var members = await _repo.GetOrganizationMemberUsersAsync(organizationId, ct);

        _logger.LogWarning(
            "Super admin {ActorEmail} suspending all {Count} member(s) of organization {OrgName} (id {OrgId}). Reason: {Reason}",
            actor.Email, members.Count, org.Name, organizationId, reason.Trim());

        return await ApplyBulkSuspendAsync(
            members, reason.Trim(), actor, ipAddress, members.Count, org, ct);
    }

    public async Task<BulkActionResult> ReinstateOrganizationAsync(
        int organizationId, int actorUserId, string? ipAddress, CancellationToken ct = default)
    {
        var org = await _repo.GetOrganizationAsync(organizationId, ct)
            ?? throw new KeyNotFoundException("Organization not found.");

        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var members = await _repo.GetOrganizationMemberUsersAsync(organizationId, ct);

        return await ApplyBulkReinstateAsync(
            members, actor, ipAddress, members.Count, org, ct);
    }

    /// <summary>
    /// Shared engine for bulk and org-wide suspension.
    ///
    /// Writes one audit row per affected user rather than a single "suspended
    /// 14 users" entry, so the log stays answerable per account. Skips are
    /// reported back rather than silently dropped.
    /// </summary>
    private async Task<BulkActionResult> ApplyBulkSuspendAsync(
        List<Models.User> targets,
        string reason,
        Models.User actor,
        string? ipAddress,
        int totalRequested,
        Models.Organization? org,
        CancellationToken ct)
    {
        var result = new BulkActionResult { TotalRequested = totalRequested };
        var now = DateTime.UtcNow;
        var touched = new List<int>();

        foreach (var target in targets)
        {
            if (target.Id == actor.Id)
            {
                result.Skipped.Add(new BulkActionSkip
                {
                    UserId = target.Id,
                    Email = target.Email,
                    Reason = "You cannot suspend your own account.",
                });
                continue;
            }

            if (target.IsSuperAdmin)
            {
                result.Skipped.Add(new BulkActionSkip
                {
                    UserId = target.Id,
                    Email = target.Email,
                    Reason = "Super admin accounts cannot be suspended.",
                });
                continue;
            }

            if (target.IsDisabled && target.DisabledBySuperAdmin)
            {
                result.Skipped.Add(new BulkActionSkip
                {
                    UserId = target.Id,
                    Email = target.Email,
                    Reason = "Already suspended.",
                });
                continue;
            }

            target.IsDisabled = true;
            target.DisabledBySuperAdmin = true;
            target.DisabledByUserId = actor.Id;
            target.SuspensionReason = reason;
            target.DisabledDate = now;
            target.SessionsInvalidAfterUtc = now;
            target.UpdatedAt = now;

            await _repo.RemovePushTokensAsync(target.Id, ct);
            await _repo.AddAuditEntryAsync(BuildAudit(
                actor,
                org == null ? "Suspend" : "OrgSuspend",
                target, reason, ipAddress, now, org), ct);

            touched.Add(target.Id);
            result.Succeeded++;
        }

        await _repo.SaveChangesAsync(ct);
        foreach (var id in touched) InvalidateSessionCache(id);

        return result;
    }

    private async Task<BulkActionResult> ApplyBulkReinstateAsync(
        List<Models.User> targets,
        Models.User actor,
        string? ipAddress,
        int totalRequested,
        Models.Organization? org,
        CancellationToken ct)
    {
        var result = new BulkActionResult { TotalRequested = totalRequested };
        var now = DateTime.UtcNow;
        var touched = new List<int>();

        foreach (var target in targets)
        {
            if (!target.IsDisabled)
            {
                result.Skipped.Add(new BulkActionSkip
                {
                    UserId = target.Id,
                    Email = target.Email,
                    Reason = "Already active.",
                });
                continue;
            }

            if (!target.DisabledBySuperAdmin)
            {
                result.Skipped.Add(new BulkActionSkip
                {
                    UserId = target.Id,
                    Email = target.Email,
                    Reason = "Disabled by the user themselves — they re-enable it by email.",
                });
                continue;
            }

            target.IsDisabled = false;
            target.DisabledBySuperAdmin = false;
            target.DisabledByUserId = null;
            target.SuspensionReason = null;
            target.DisabledDate = null;
            target.UpdatedAt = now;

            await _repo.AddAuditEntryAsync(BuildAudit(
                actor,
                org == null ? "Reinstate" : "OrgReinstate",
                target, null, ipAddress, now, org), ct);

            touched.Add(target.Id);
            result.Succeeded++;
        }

        await _repo.SaveChangesAsync(ct);
        foreach (var id in touched) InvalidateSessionCache(id);

        return result;
    }

    private static SuperAdminAuditLog BuildAudit(
        Models.User actor,
        string action,
        Models.User? target,
        string? reason,
        string? ipAddress,
        DateTime whenUtc,
        Models.Organization? org = null) => new()
        {
            ActorUserId = actor.Id,
            ActorEmail = actor.Email,
            Action = action,
            TargetUserId = target?.Id,
            TargetEmail = target?.Email,
            TargetOrganizationId = org?.Id,
            TargetOrganizationName = org?.Name,
            Reason = reason,
            IpAddress = ipAddress,
            CreatedAtUtc = whenUtc,
        };

    public async Task<List<BackgroundJobStatus>> GetJobsAsync(CancellationToken ct = default)
    {
        var rows = (await _repo.GetJobHeartbeatsAsync(ct))
            .ToDictionary(h => h.JobName, StringComparer.Ordinal);

        var now = DateTime.UtcNow;
        var result = new List<BackgroundJobStatus>();

        // Driven by the known worker list, not by what's in the table — a
        // worker that has never run is exactly what this page must surface,
        // and it would be invisible if we only listed existing rows.
        foreach (var jobName in JobNames.All)
        {
            var enabled = IsJobEnabled(jobName);
            var status = new BackgroundJobStatus
            {
                JobName = jobName,
                DisplayName = JobNames.DisplayName(jobName),
                Schedule = DescribeSchedule(jobName),
                IsEnabled = enabled,
            };

            if (rows.TryGetValue(jobName, out var row))
            {
                status.HasEverRun = true;
                status.LastStartedAtUtc = row.LastStartedAtUtc;
                status.LastCompletedAtUtc = row.LastCompletedAtUtc;
                status.LastDurationMs = row.LastDurationMs;
                status.LastStatus = row.LastStatus;
                status.LastError = row.LastError;
                status.ConsecutiveFailures = row.ConsecutiveFailures;
                status.RunCount = row.RunCount;
            }

            status.Health = DeriveHealth(status, now);
            result.Add(status);
        }

        return result;
    }

    /// <summary>
    /// "Stale" is judged against roughly twice the expected interval, so a
    /// single missed tick doesn't cry wolf but a dead worker does surface.
    /// </summary>
    private static string DeriveHealth(BackgroundJobStatus status, DateTime now)
    {
        if (!status.IsEnabled) return "Disabled";
        if (!status.HasEverRun) return "Never run";
        if (status.ConsecutiveFailures > 0) return "Failing";

        var lastActivity = status.LastCompletedAtUtc ?? status.LastStartedAtUtc;
        if (lastActivity == null) return "Never run";

        var staleAfter = status.JobName switch
        {
            JobNames.MetaSync => TimeSpan.FromHours(2),
            JobNames.ConnectionCleanup => TimeSpan.FromDays(3),
            JobNames.WeeklyReport => TimeSpan.FromDays(9),
            _ => TimeSpan.FromDays(2), // the daily digests
        };

        return now - lastActivity.Value > staleAfter ? "Stale" : "Healthy";
    }

    private bool IsJobEnabled(string jobName) => jobName switch
    {
        JobNames.MetaSync => _configuration.GetValue("Meta:Sync:Enabled", false),
        JobNames.IdleLeadDigest => _configuration.GetValue("IdleLeadDigest:Enabled", false),
        JobNames.NewLeadsDigest => _configuration.GetValue("NewLeadsDigest:Enabled", false),
        JobNames.WeeklyReport => _configuration.GetValue("WeeklyReport:Enabled", false),
        // No enable flag — the cleanup worker always runs.
        JobNames.ConnectionCleanup => true,
        _ => true,
    };

    private string? DescribeSchedule(string jobName) => jobName switch
    {
        JobNames.MetaSync =>
            $"Every {_configuration.GetValue("Meta:Sync:IntervalMinutes", 15)} min",
        JobNames.IdleLeadDigest =>
            $"Daily at {_configuration.GetValue("IdleLeadDigest:HourUtc", 2):D2}:00 UTC",
        JobNames.NewLeadsDigest =>
            $"Daily at {_configuration.GetValue("NewLeadsDigest:HourUtc", 2):D2}:00 UTC",
        JobNames.WeeklyReport =>
            $"{_configuration.GetValue("WeeklyReport:DayOfWeek", "Monday")} at {_configuration.GetValue("WeeklyReport:HourUtc", 0):D2}:00 UTC",
        JobNames.ConnectionCleanup => "Periodic",
        _ => null,
    };

    public async Task<MaintenanceStatusResponse> GetMaintenanceAsync(CancellationToken ct = default)
    {
        var row = await _repo.GetOrCreateMaintenanceAsync(ct);
        return MapMaintenance(row);
    }

    public async Task<MaintenanceStatusResponse> SetMaintenanceAsync(
        SetMaintenanceRequest request, int actorUserId, string? ipAddress,
        CancellationToken ct = default)
    {
        var actor = await _repo.GetUserForSuspensionAsync(actorUserId, ct)
            ?? throw new KeyNotFoundException("Acting user not found.");

        var row = await _repo.GetOrCreateMaintenanceAsync(ct);
        var now = DateTime.UtcNow;
        var wasEnabled = row.IsEnabled;

        row.IsEnabled = request.IsEnabled;
        row.Message = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();
        row.ScheduledEndUtc = request.ScheduledEndUtc;
        row.UpdatedAtUtc = now;

        if (request.IsEnabled && !wasEnabled)
        {
            row.StartedAtUtc = now;
            row.EnabledByUserId = actorUserId;
            row.EnabledByEmail = actor.Email;
        }
        else if (!request.IsEnabled)
        {
            row.StartedAtUtc = null;
            row.EnabledByUserId = null;
            row.EnabledByEmail = null;
        }

        if (wasEnabled != request.IsEnabled)
        {
            await _repo.AddAuditEntryAsync(BuildAudit(
                actor,
                request.IsEnabled ? "MaintenanceOn" : "MaintenanceOff",
                null, row.Message, ipAddress, now), ct);
        }

        await _repo.SaveChangesAsync(ct);

        // Every cached session-state entry is now potentially wrong: the
        // maintenance gate is evaluated per request against this flag.
        _maintenanceCache.Invalidate();

        _logger.LogWarning(
            "Super admin {ActorEmail} turned platform maintenance {State}.",
            actor.Email, request.IsEnabled ? "ON" : "OFF");

        return MapMaintenance(row);
    }

    private static MaintenanceStatusResponse MapMaintenance(Models.PlatformMaintenance row) => new()
    {
        IsEnabled = row.IsEnabled,
        Message = row.Message,
        StartedAtUtc = row.StartedAtUtc,
        ScheduledEndUtc = row.ScheduledEndUtc,
        EnabledByEmail = row.EnabledByEmail,
        UpdatedAtUtc = row.UpdatedAtUtc,
    };

    public Task<List<SuperAdminOrgListItem>> GetOrganizationsAsync(CancellationToken ct = default)
        => _repo.GetOrganizationsAsync(ct);

    public async Task<PagedResponse<SuperAdminAuditEntry>> GetAuditAsync(
        int page, int pageSize, int? targetUserId, CancellationToken ct = default)
    {
        var (items, totalCount) = await _repo.GetAuditPagedAsync(page, pageSize, targetUserId, ct);

        return new PagedResponse<SuperAdminAuditEntry>
        {
            Items = items,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
        };
    }

    /// <summary>
    /// Drops the target's cached session state so SessionInvalidationMiddleware
    /// re-reads the DB on their very next request instead of waiting out the
    /// 60-second TTL. On a single instance this makes suspension effectively
    /// instant; if the API is ever scaled out, other nodes still converge
    /// within the TTL.
    /// </summary>
    private void InvalidateSessionCache(int userId)
        => _cache.Remove(SessionInvalidationMiddleware.CacheKey(userId));
}
