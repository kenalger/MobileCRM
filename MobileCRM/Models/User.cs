using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

public class User
{
    public int Id { get; set; }

    [Required]
    [MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string FirstName { get; set; } = string.Empty;

    [Required]
    [MaxLength(100)]
    public string LastName { get; set; } = string.Empty;

    [Required]
    public string PasswordHash { get; set; } = string.Empty;

    [MaxLength(6)]
    public string? PasswordResetCode { get; set; }
    public DateTime? PasswordResetCodeExpiry { get; set; }

    public bool IsEmailVerified { get; set; }

    [MaxLength(128)]
    public string? EmailVerificationToken { get; set; }
    public DateTime? EmailVerificationTokenExpiry { get; set; }

    // Links this CRM user to a Paylalo Supabase auth.users.id (UUID).
    // Null until the user first authenticates with a Paylalo-issued JWT — at
    // that point we match by Email, stamp this column, and lock the linkage.
    // See AUTH_HANDOFF.md for the full design.
    public Guid? AuthSub { get; set; }

    // ── Soft-disable ─────────────────────────────────────────────────────
    // When true the account is hidden from team listings, blocked from
    // logging in, and excluded from reports/KPI rollups. Re-enable requires
    // an email-verified code (see AccountEnableRequest + AccountController).
    public bool IsDisabled { get; set; }
    public DateTime? DisabledDate { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public ICollection<OrganizationMember> OrganizationMemberships { get; set; } = new List<OrganizationMember>();
}
