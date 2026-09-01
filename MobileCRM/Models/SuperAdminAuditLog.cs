using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Append-only record of every super-admin suspension action.
///
/// Never updated and never deleted — including by the super admin. Actor and
/// target email are denormalised on purpose so the log stays readable even if
/// an account is later renamed.
/// </summary>
public class SuperAdminAuditLog
{
    public int Id { get; set; }

    public int ActorUserId { get; set; }

    [Required]
    [MaxLength(256)]
    public string ActorEmail { get; set; } = string.Empty;

    /// <summary>
    /// Suspend | Reinstate | ForceSignOut | GrantSuperAdmin | RevokeSuperAdmin
    /// | PasswordResetSent | MaintenanceOn | MaintenanceOff | OrgSuspend | OrgReinstate
    /// </summary>
    [Required]
    [MaxLength(40)]
    public string Action { get; set; } = string.Empty;

    /// <summary>
    /// Null for actions with no single user target (maintenance toggles).
    /// Bulk and org-wide actions still write one row per affected user, so the
    /// log stays answerable per account rather than hiding people inside a
    /// single "suspended 14 users" entry.
    /// </summary>
    public int? TargetUserId { get; set; }

    [MaxLength(256)]
    public string? TargetEmail { get; set; }

    /// <summary>Set when the action was scoped to an organization.</summary>
    public int? TargetOrganizationId { get; set; }

    [MaxLength(200)]
    public string? TargetOrganizationName { get; set; }

    [MaxLength(500)]
    public string? Reason { get; set; }

    [MaxLength(64)]
    public string? IpAddress { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
