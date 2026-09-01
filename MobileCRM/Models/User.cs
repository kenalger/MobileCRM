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

    // ── Super-admin suspension ───────────────────────────────────────────
    // Distinct from the self-service disable above. IsDisabled stays the
    // single source of truth for "can this account log in"; these columns
    // record *who* turned it off and why. When DisabledBySuperAdmin is true
    // the emailed re-enable code is refused (see AccountService) — only a
    // super admin can lift it.
    public bool DisabledBySuperAdmin { get; set; }
    public int? DisabledByUserId { get; set; }

    [MaxLength(500)]
    public string? SuspensionReason { get; set; }

    // Force-logout cutoff. Any token whose `iat` predates this instant is
    // rejected by SessionInvalidationMiddleware. Stamped on suspend so a
    // suspended user's live sessions die immediately instead of surviving
    // until the JWT expires (JwtSettings:ExpiryMinutes is 7 days).
    public DateTime? SessionsInvalidAfterUtc { get; set; }

    // ── Platform-wide super admin ────────────────────────────────────────
    // Orthogonal to OrganizationMember.Role — this is not an org role and
    // applies across every organization. Authorization always reads this
    // column from the DB (see RequireSuperAdminAttribute); the matching JWT
    // claim is a UI hint only and is never the authorization source.
    public bool IsSuperAdmin { get; set; }

    // ── Activity tracking ────────────────────────────────────────────────
    // Stamped by AuthService.Login — a real "signed in" event. Paylalo-issued
    // sessions never hit that method (Supabase authenticates them), so for
    // those users this stays null and LastSeenAtUtc is the meaningful signal.
    public DateTime? LastLoginAtUtc { get; set; }

    [MaxLength(64)]
    public string? LastLoginIp { get; set; }

    // Last authenticated request, from either token issuer. Written by
    // SessionInvalidationMiddleware at most once per throttle window (it
    // already runs per request), so this costs no extra round-trip in the
    // common case. This is the column that actually answers "who is still
    // using the app".
    public DateTime? LastSeenAtUtc { get; set; }

    // ── Google Chat opt-in ───────────────────────────────────────────────
    // The bot↔user direct-message space name (e.g. "spaces/AAQAxxxx") this
    // user has opted into. Null until the user registers via the self-service
    // /api/google-chat endpoints. When set, deal-ownership events DM this user
    // a card with a link to the deal. See Skills/googlechatdealnotifications.md.
    [MaxLength(128)]
    public string? GoogleChatSpace { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // The organization the user last switched into. Persists the active-org
    // choice across sessions/refreshes so we don't fall back to the first
    // membership (which is why a refresh used to snap back to the first org
    // joined). Null until the user has ever selected/joined/created one.
    public int? CurrentOrganizationId { get; set; }

    // Navigation
    public ICollection<OrganizationMember> OrganizationMemberships { get; set; } = new List<OrganizationMember>();
}
