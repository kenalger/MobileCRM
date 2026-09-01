using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.SuperAdmin;

/// <summary>Platform-wide counters for the Super Admin overview.</summary>
public class PlatformStatsResponse
{
    public int TotalUsers { get; set; }
    public int ActiveUsers { get; set; }
    public int SuspendedUsers { get; set; }
    /// <summary>Self-disabled — not suspended by a super admin.</summary>
    public int SelfDisabledUsers { get; set; }
    public int UnverifiedUsers { get; set; }
    public int SuperAdmins { get; set; }
    public int TotalOrganizations { get; set; }
    public int NewUsersLast7Days { get; set; }
    public int NewUsersLast30Days { get; set; }
    public int UsersWithoutOrganization { get; set; }

    // ── Activity ──
    public int ActiveLast7Days { get; set; }
    public int ActiveLast30Days { get; set; }
    /// <summary>
    /// Includes accounts that predate activity tracking — they have no recorded
    /// activity because none was ever collected, not necessarily because the
    /// person never signed in. The UI notes this.
    /// </summary>
    public int NeverSignedIn { get; set; }
    /// <summary>Last seen more than 90 days ago.</summary>
    public int DormantUsers { get; set; }
}

/// <summary>One row in the Super Admin user table.</summary>
public class SuperAdminUserListItem
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string FullName => $"{FirstName} {LastName}".Trim();
    public bool IsEmailVerified { get; set; }
    public bool IsSuperAdmin { get; set; }

    public bool IsDisabled { get; set; }
    public bool DisabledBySuperAdmin { get; set; }
    public DateTime? DisabledDate { get; set; }
    public string? SuspensionReason { get; set; }

    /// <summary>"Active", "Suspended", or "SelfDisabled".</summary>
    public string Status => !IsDisabled
        ? "Active"
        : DisabledBySuperAdmin ? "Suspended" : "SelfDisabled";

    public int OrganizationCount { get; set; }
    public List<SuperAdminUserOrganization> Organizations { get; set; } = new();

    // ── Activity ──
    public DateTime? LastLoginAtUtc { get; set; }
    public DateTime? LastSeenAtUtc { get; set; }
    public string? LastLoginIp { get; set; }

    /// <summary>True when the account has never had any recorded activity.</summary>
    public bool HasNeverSignedIn => LastSeenAtUtc == null && LastLoginAtUtc == null;

    /// <summary>
    /// Days since last activity, or null if never seen. Computed server-side so
    /// the client doesn't have to reason about clock skew.
    /// </summary>
    public int? DaysSinceLastSeen => LastSeenAtUtc == null
        ? null
        : (int)Math.Floor((DateTime.UtcNow - LastSeenAtUtc.Value).TotalDays);

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class SuperAdminUserOrganization
{
    public int OrganizationId { get; set; }
    public string OrganizationName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public DateTime JoinedAt { get; set; }
}

/// <summary>Read-only detail view. Deliberately carries no editable fields.</summary>
public class SuperAdminUserDetail : SuperAdminUserListItem
{
    public int? DisabledByUserId { get; set; }
    public string? DisabledByEmail { get; set; }
    public DateTime? SessionsInvalidAfterUtc { get; set; }
    public Guid? AuthSub { get; set; }
    public int? CurrentOrganizationId { get; set; }
    public List<SuperAdminAuditEntry> SuspensionHistory { get; set; } = new();
}

public class SuspendUserRequest
{
    /// <summary>
    /// Required. Written verbatim to the audit log — the point of suspension is
    /// that someone can explain it later.
    /// </summary>
    [Required(ErrorMessage = "A reason is required when suspending an account.")]
    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}

public class SuperAdminOrgListItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? OrganizationType { get; set; }
    public int MemberCount { get; set; }
    public int SuspendedMemberCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class SuperAdminAuditEntry
{
    public int Id { get; set; }
    public int ActorUserId { get; set; }
    public string ActorEmail { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public int? TargetUserId { get; set; }
    public string? TargetEmail { get; set; }
    public int? TargetOrganizationId { get; set; }
    public string? TargetOrganizationName { get; set; }
    public string? Reason { get; set; }
    public string? IpAddress { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

// ── Bulk / org-wide actions ────────────────────────────────────────────────

public class BulkSuspendRequest
{
    [Required]
    [MinLength(1, ErrorMessage = "Select at least one user.")]
    public List<int> UserIds { get; set; } = new();

    [Required(ErrorMessage = "A reason is required when suspending accounts.")]
    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}

public class BulkReinstateRequest
{
    [Required]
    [MinLength(1, ErrorMessage = "Select at least one user.")]
    public List<int> UserIds { get; set; } = new();
}

public class SuspendOrganizationRequest
{
    [Required(ErrorMessage = "A reason is required when suspending an organization.")]
    [MaxLength(500)]
    public string Reason { get; set; } = string.Empty;
}

/// <summary>
/// Outcome of a bulk action. Reports skips explicitly rather than silently
/// succeeding — "suspended 12 of 14, skipped 2 super admins" is the honest
/// answer, and the UI shows it.
/// </summary>
public class BulkActionResult
{
    public int Succeeded { get; set; }
    public List<BulkActionSkip> Skipped { get; set; } = new();
    public int TotalRequested { get; set; }
}

public class BulkActionSkip
{
    public int UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
}

// ── Background jobs ────────────────────────────────────────────────────────

public class BackgroundJobStatus
{
    public string JobName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public DateTime? LastStartedAtUtc { get; set; }
    public DateTime? LastCompletedAtUtc { get; set; }
    public int? LastDurationMs { get; set; }
    public string? LastStatus { get; set; }
    public string? LastError { get; set; }
    public int ConsecutiveFailures { get; set; }
    public int RunCount { get; set; }

    /// <summary>False when the worker is registered but has never reported in.</summary>
    public bool HasEverRun { get; set; }

    /// <summary>Configured schedule, for context next to the last run time.</summary>
    public string? Schedule { get; set; }

    /// <summary>False when the worker is switched off in configuration.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>"Healthy" | "Failing" | "Stale" | "Never run" | "Disabled".</summary>
    public string Health { get; set; } = "Healthy";
}

// ── Maintenance ────────────────────────────────────────────────────────────

public class MaintenanceStatusResponse
{
    public bool IsEnabled { get; set; }
    public string? Message { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? ScheduledEndUtc { get; set; }
    public string? EnabledByEmail { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public class SetMaintenanceRequest
{
    public bool IsEnabled { get; set; }

    [MaxLength(500)]
    public string? Message { get; set; }

    /// <summary>
    /// Advisory only — shown to locked-out users. Nothing auto-disables at this
    /// time; unlocking mid-deploy would be worse than staying locked.
    /// </summary>
    public DateTime? ScheduledEndUtc { get; set; }
}
