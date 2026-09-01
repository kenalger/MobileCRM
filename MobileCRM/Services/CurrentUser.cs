using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Services;

public class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly AppDbContext _db;
    private readonly string _legacyIssuer;

    public int UserId { get; private set; }
    public Guid AuthSub { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public int OrganizationId { get; private set; }
    public string Role { get; private set; } = "Member";
    public bool IsLoaded { get; private set; }
    public bool IsAuthenticated => UserId != 0;

    public CurrentUser(
        IHttpContextAccessor httpContextAccessor,
        AppDbContext db,
        IConfiguration configuration)
    {
        _httpContextAccessor = httpContextAccessor;
        _db = db;
        _legacyIssuer = configuration["JwtSettings:Issuer"] ?? "MobileCRM";
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (IsLoaded) return;
        IsLoaded = true;

        var principal = _httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var issuer = principal.FindFirst("iss")?.Value;

        // Legacy CRM-issued JWT (AuthController.Login). Claims carry UserId,
        // OrganizationId, and Role directly — no DB round-trip needed. This
        // mirrors the original pre-Paylalo behavior exactly so production
        // logins keep working.
        if (issuer == _legacyIssuer)
        {
            LoadFromLegacyClaims(principal);
            return;
        }

        // Paylalo-issued JWT — claims carry sub (UUID) + email only;
        // CRM-side authorization data is resolved from the DB.
        await LoadFromPaylaloAsync(principal, ct);
    }

    private void LoadFromLegacyClaims(ClaimsPrincipal principal)
    {
        var userIdRaw = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!int.TryParse(userIdRaw, out var userId) || userId == 0)
        {
            return;
        }

        UserId = userId;
        Email = principal.FindFirst(ClaimTypes.Email)?.Value ?? string.Empty;

        var orgRaw = principal.FindFirst("OrganizationId")?.Value;
        if (int.TryParse(orgRaw, out var orgId))
        {
            OrganizationId = orgId;
        }

        // Trim: at least one production row stores "Admin\n" (OrganizationMembers.Id 73,
        // org 7 APEX), and both [RequireAdmin] and [RequireConnectionAdmin] match roles
        // with an Ordinal HashSet — untrimmed whitespace silently turns a real admin into
        // a non-admin on every gated endpoint. Normalise here, the single read point.
        Role = principal.FindFirst("Role")?.Value?.Trim() is { Length: > 0 } r ? r : "Member";
    }

    private async Task LoadFromPaylaloAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var subClaim = principal.FindFirst("sub")?.Value;
        var emailClaim = principal.FindFirst("email")?.Value ?? string.Empty;

        if (!Guid.TryParse(subClaim, out var sub))
        {
            return;
        }

        AuthSub = sub;
        Email = emailClaim;

        // Fast path: previously linked.
        var user = await _db.Users
            .Include(u => u.OrganizationMemberships)
                .ThenInclude(m => m.Organization)
            .FirstOrDefaultAsync(u => u.AuthSub == sub, ct);

        // First-login auto-link: stamp AuthSub on the existing CRM row that
        // matches by email. Preserves the user's OrganizationId / Role.
        if (user == null && !string.IsNullOrWhiteSpace(emailClaim))
        {
            var normalizedEmail = emailClaim.Trim().ToLowerInvariant();
            user = await _db.Users
                .Include(u => u.OrganizationMemberships)
                    .ThenInclude(m => m.Organization)
                .FirstOrDefaultAsync(
                    u => u.AuthSub == null && u.Email.ToLower() == normalizedEmail,
                    ct);

            if (user != null)
            {
                user.AuthSub = sub;
                user.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
        }

        // Auto-onboard: Paylalo authenticated this user but no CRM row exists
        // (by AuthSub or email). Create a stub Users row so the user can
        // proceed to onboarding. Mirrors PDMS's signin Edge Function.
        if (user == null && !string.IsNullOrWhiteSpace(emailClaim))
        {
            user = await AutoOnboardAsync(principal, sub, emailClaim, ct);
        }

        if (user == null || user.IsDisabled)
        {
            return;
        }

        UserId = user.Id;
        Email = user.Email;

        // Paylalo tokens carry no OrganizationId claim, so the active org is
        // resolved from the DB. Honor the user's last switched-into org
        // (CurrentOrganizationId) instead of always the first membership —
        // otherwise a refresh reverts them to the first org they joined.
        var membership =
            (user.CurrentOrganizationId.HasValue
                ? user.OrganizationMemberships.FirstOrDefault(m => m.OrganizationId == user.CurrentOrganizationId.Value)
                : null)
            ?? user.OrganizationMemberships.FirstOrDefault();
        if (membership != null)
        {
            OrganizationId = membership.OrganizationId;
            Role = membership.Role;
        }
    }

    // Creates a stub CRM Users row for a freshly-authenticated Paylalo user.
    // first_name / last_name are pulled from the JWT's user_metadata when
    // present; otherwise the user fills them in via the profile screen later.
    private async Task<User?> AutoOnboardAsync(
        ClaimsPrincipal principal,
        Guid sub,
        string emailClaim,
        CancellationToken ct)
    {
        var (firstName, lastName) = ExtractMetadataName(principal);
        var now = DateTime.UtcNow;

        var user = new User
        {
            AuthSub = sub,
            Email = emailClaim.Trim().ToLowerInvariant(),
            FirstName = firstName,
            LastName = lastName,
            // Passwords are managed by Paylalo. Sentinel makes it obvious in
            // the DB that this column is dead weight for Paylalo-onboarded
            // users; it will be dropped in a follow-up migration once all
            // legacy bcrypt-hashed accounts are gone.
            PasswordHash = "PAYLALO_MANAGED",
            // A valid Paylalo JWT means Paylalo has confirmed the email — we
            // trust that and skip CRM's own verification step.
            IsEmailVerified = true,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Users.Add(user);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Race: a concurrent request created the row first. Reload by
            // AuthSub — the other writer set it to the same value we did.
            _db.Entry(user).State = EntityState.Detached;
            user = await _db.Users
                .Include(u => u.OrganizationMemberships)
                    .ThenInclude(m => m.Organization)
                .FirstOrDefaultAsync(u => u.AuthSub == sub, ct);
            return user;
        }

        // Memberships collection is empty on a freshly-created row; load it
        // explicitly so downstream null-checks behave consistently with the
        // hot/fast path.
        await _db.Entry(user)
            .Collection(u => u.OrganizationMemberships)
            .Query()
            .Include(m => m.Organization)
            .LoadAsync(ct);

        return user;
    }

    private static (string FirstName, string LastName) ExtractMetadataName(ClaimsPrincipal principal)
    {
        // Supabase puts custom signup data under the "user_metadata" claim as
        // a JSON object. With MapInboundClaims=false the claim arrives as the
        // serialized JSON string.
        var metaRaw = principal.FindFirst("user_metadata")?.Value;
        if (string.IsNullOrWhiteSpace(metaRaw)) return (string.Empty, string.Empty);

        try
        {
            using var doc = JsonDocument.Parse(metaRaw);
            var root = doc.RootElement;
            var first = TryReadString(root, "first_name") ?? TryReadString(root, "given_name") ?? string.Empty;
            var last = TryReadString(root, "last_name") ?? TryReadString(root, "family_name") ?? string.Empty;
            return (first.Trim(), last.Trim());
        }
        catch (JsonException)
        {
            return (string.Empty, string.Empty);
        }
    }

    private static string? TryReadString(JsonElement obj, string key)
    {
        return obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(key, out var prop)
            && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
    }

    private static bool IsUniqueViolation(DbUpdateException ex)
    {
        return ex.InnerException is Npgsql.PostgresException pg && pg.SqlState == "23505";
    }
}
