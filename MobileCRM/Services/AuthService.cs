using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MobileCRM.Data;
using MobileCRM.DTOs;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Models;

namespace MobileCRM.Services;

public class AuthService : IAuthService
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;
    private readonly IEmailService _emailService;
    private readonly IMaintenanceState _maintenance;

    public AuthService(
        AppDbContext context,
        IConfiguration configuration,
        IEmailService emailService,
        IMaintenanceState maintenance)
    {
        _context = context;
        _configuration = configuration;
        _emailService = emailService;
        _maintenance = maintenance;
    }

    public async Task Register(RegisterRequest request)
    {
        // Normalize the email up front: trim whitespace, lowercase. The DB has
        // a unique index on Email so this is also a guard against accidental
        // duplicates from leading/trailing spaces or mixed-case input that
        // would otherwise slip past the AnyAsync check below.
        var normalizedEmail = (request.Email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalizedEmail))
        {
            throw new InvalidOperationException("Email is required.");
        }

        if (await _context.Users.AnyAsync(u => u.Email.ToLower() == normalizedEmail))
        {
            throw new InvalidOperationException("A user with this email already exists.");
        }

        var verificationToken = GenerateVerificationToken();

        // Create user without organization — they must create/join one separately.
        // Account stays unverified until they click the link in the email.
        var user = new User
        {
            Email = normalizedEmail,
            FirstName = (request.FirstName ?? string.Empty).Trim(),
            LastName = (request.LastName ?? string.Empty).Trim(),
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
            IsEmailVerified = false,
            EmailVerificationToken = verificationToken,
            EmailVerificationTokenExpiry = DateTime.UtcNow.AddHours(24),
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _context.Users.Add(user);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // Race condition: another request inserted the same email between
            // the AnyAsync check above and SaveChangesAsync. The unique index
            // on Email rejected this insert; surface a clean conflict error.
            throw new InvalidOperationException("A user with this email already exists.");
        }

        await SendVerificationEmail(user);
    }

    public async Task<AuthResponse> Login(LoginRequest request, string? ipAddress = null)
    {
        var user = await _context.Users
            .Include(u => u.OrganizationMemberships)
                .ThenInclude(m => m.Organization)
            .FirstOrDefaultAsync(u => u.Email.ToLower() == request.Email.ToLower());

        if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
        {
            throw new UnauthorizedAccessException("Invalid email or password.");
        }

        // Block disabled accounts at the login boundary. The client surfaces
        // this message and routes the user to the request-enable flow
        // (POST /api/account/request-enable + verify-enable).
        if (user.IsDisabled)
        {
            // A super-admin suspension is not self-recoverable, so do NOT point
            // the user at the request-enable flow — that path refuses them and
            // the mismatched instruction just reads as a broken app.
            throw new UnauthorizedAccessException(user.DisabledBySuperAdmin
                ? "Your account has been suspended by an administrator. Please contact support."
                : "Your account is disabled. Please verify your email to re-enable your account.");
        }

        // Maintenance lockout. Checked AFTER credential verification so the
        // response can't be used to probe which emails exist, and only for
        // non-super-admins — the operator who enabled maintenance must still
        // be able to sign in and turn it off.
        if (!user.IsSuperAdmin)
        {
            var maintenance = await _maintenance.GetAsync();
            if (maintenance.IsEnabled)
            {
                throw new MaintenanceModeException(maintenance.Message
                    ?? "The system is temporarily unavailable for maintenance. Please try again shortly.");
            }
        }

        // Record the sign-in. Paylalo-issued sessions never reach this method,
        // so LastSeenAtUtc (written by SessionInvalidationMiddleware) is the
        // issuer-agnostic activity signal; this one is a true login event.
        var now = DateTime.UtcNow;
        user.LastLoginAtUtc = now;
        user.LastSeenAtUtc = now;
        user.LastLoginIp = Truncate(ipAddress, 64);
        await _context.SaveChangesAsync();

        // Unverified users are allowed in — the client routes them to a
        // verify-email screen and blocks org create/join until verified.
        var memberships = user.OrganizationMemberships.ToList();
        // Sign the user back into the org they last used (if still a member),
        // not just the first one they joined.
        var membership = ResolveActiveMembership(user);
        var token = GenerateJwtToken(user, membership);

        // Build org list with member counts
        var orgIds = memberships.Select(m => m.OrganizationId).ToList();
        var memberCounts = await _context.OrganizationMembers
            .Where(om => orgIds.Contains(om.OrganizationId))
            .GroupBy(om => om.OrganizationId)
            .Select(g => new { OrgId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.OrgId, x => x.Count);

        var organizations = memberships.Select(m => new UserOrganizationResponse
        {
            Id = m.Organization.Id,
            Name = m.Organization.Name,
            Role = m.Role,
            MemberCount = memberCounts.GetValueOrDefault(m.OrganizationId, 0)
        }).ToList();

        return new AuthResponse
        {
            Token = token,
            User = MapToDto(user, membership),
            Organizations = organizations
        };
    }

    public async Task<AuthResponse> SelectOrganizationAsync(int userId, int organizationId)
    {
        var user = await _context.Users
            .Include(u => u.OrganizationMemberships)
                .ThenInclude(m => m.Organization)
            .FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new KeyNotFoundException("User not found.");

        var membership = user.OrganizationMemberships
            .FirstOrDefault(m => m.OrganizationId == organizationId)
            ?? throw new UnauthorizedAccessException("You are not a member of this organization.");

        // Remember the switch so a refresh (which re-resolves the active org
        // server-side) stays on this org instead of the first membership.
        user.CurrentOrganizationId = organizationId;
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var token = GenerateJwtToken(user, membership);

        return new AuthResponse
        {
            Token = token,
            User = MapToDto(user, membership)
        };
    }

    public async Task<UserDto?> GetUserById(int id)
    {
        var user = await _context.Users
            .Include(u => u.OrganizationMemberships)
                .ThenInclude(m => m.Organization)
            .FirstOrDefaultAsync(u => u.Id == id);

        if (user == null) return null;

        // Resolve the ACTIVE org (the one the user last switched into), not just
        // the first membership — otherwise /me reverts the UI to the first org
        // joined on every refresh.
        var membership = ResolveActiveMembership(user);
        return MapToDto(user, membership);
    }

    /// <summary>
    /// The membership for the user's active organization: their persisted
    /// <see cref="Models.User.CurrentOrganizationId"/> if it's still a valid
    /// membership, otherwise the first membership as a safe default.
    /// </summary>
    private static OrganizationMember? ResolveActiveMembership(User user)
    {
        if (user.CurrentOrganizationId is int currentOrgId)
        {
            var current = user.OrganizationMemberships
                .FirstOrDefault(m => m.OrganizationId == currentOrgId);
            if (current != null) return current;
        }
        return user.OrganizationMemberships.FirstOrDefault();
    }

    public async Task ChangePassword(int userId, ChangePasswordRequest request)
    {
        var user = await _context.Users.FindAsync(userId);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        if (!BCrypt.Net.BCrypt.Verify(request.CurrentPassword, user.PasswordHash))
        {
            throw new UnauthorizedAccessException("Current password is incorrect.");
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == request.Email.ToLower());
        if (user == null)
        {
            // Don't reveal whether the email exists — just return silently
            return;
        }

        // Generate a 6-digit numeric code
        var code = Random.Shared.Next(100000, 999999).ToString();

        user.PasswordResetCode = code;
        user.PasswordResetCodeExpiry = DateTime.UtcNow.AddMinutes(15);
        await _context.SaveChangesAsync();

        await _emailService.SendPasswordResetCodeAsync(user.Email, user.FirstName, code);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == request.Email.ToLower())
            ?? throw new KeyNotFoundException("User not found.");

        if (string.IsNullOrEmpty(user.PasswordResetCode) ||
            user.PasswordResetCodeExpiry == null ||
            user.PasswordResetCodeExpiry < DateTime.UtcNow)
        {
            throw new InvalidOperationException("Reset code has expired. Please request a new one.");
        }

        if (user.PasswordResetCode != request.Code)
        {
            throw new UnauthorizedAccessException("Invalid reset code.");
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword);
        user.PasswordResetCode = null;
        user.PasswordResetCodeExpiry = null;
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
    }

    public async Task<bool> VerifyEmailAsync(string token)
    {
        if (string.IsNullOrWhiteSpace(token)) return false;

        var user = await _context.Users.FirstOrDefaultAsync(u => u.EmailVerificationToken == token);
        if (user == null) return false;

        if (user.IsEmailVerified)
        {
            // Already verified — idempotent success.
            return true;
        }

        if (user.EmailVerificationTokenExpiry == null || user.EmailVerificationTokenExpiry < DateTime.UtcNow)
        {
            return false;
        }

        user.IsEmailVerified = true;
        user.EmailVerificationToken = null;
        user.EmailVerificationTokenExpiry = null;
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task ResendVerificationEmailAsync(string email)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == email.ToLower());
        if (user == null || user.IsEmailVerified)
        {
            // Do not reveal whether the account exists or is already verified.
            return;
        }

        user.EmailVerificationToken = GenerateVerificationToken();
        user.EmailVerificationTokenExpiry = DateTime.UtcNow.AddHours(24);
        user.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        await SendVerificationEmail(user);
    }

    private async Task SendVerificationEmail(User user)
    {
        var baseUrl = _configuration["AppSettings:BaseUrl"]?.TrimEnd('/') ?? string.Empty;
        var verificationUrl = $"{baseUrl}/api/Auth/verify-email?token={Uri.EscapeDataString(user.EmailVerificationToken!)}";
        await _emailService.SendEmailVerificationAsync(user.Email, user.FirstName, verificationUrl);
    }

    // PostgreSQL SqlState 23505 = unique_violation. Any DbUpdateException with
    // that inner code came from a unique-index conflict (i.e. duplicate email).
    private static bool IsUniqueViolation(DbUpdateException ex)
    {
        return ex.InnerException is Npgsql.PostgresException pg && pg.SqlState == "23505";
    }

    // Guards against a spoofed X-Forwarded-For overflowing the column and
    // failing the whole login with a DB error.
    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string GenerateVerificationToken()
    {
        var bytes = new byte[48];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes)
            .Replace("+", "-")
            .Replace("/", "_")
            .TrimEnd('=');
    }

    private string GenerateJwtToken(User user, OrganizationMember? membership)
    {
        var jwtSettings = _configuration.GetSection("JwtSettings");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings["Key"]!));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim("OrganizationId", (membership?.OrganizationId ?? 0).ToString()),
            new Claim("Role", (membership?.Role.ToString()?.Trim() ?? "Member")),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.GivenName, user.FirstName),
            new Claim(ClaimTypes.Surname, user.LastName)
        };

        // UI hint for the web client only. RequireSuperAdminAttribute always
        // re-reads Users.IsSuperAdmin from the DB — this claim is never the
        // authorization source, so a stale token can't grant access.
        if (user.IsSuperAdmin)
        {
            claims.Add(new Claim("IsSuperAdmin", "true"));
        }

        var token = new JwtSecurityToken(
            issuer: jwtSettings["Issuer"],
            audience: jwtSettings["Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(double.Parse(jwtSettings["ExpiryMinutes"]!)),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static UserDto MapToDto(User user, OrganizationMember? membership)
    {
        return new UserDto
        {
            Id = user.Id,
            OrganizationId = membership?.OrganizationId,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Role = membership?.Role.ToString() ?? "Member",
            OrganizationName = membership?.Organization?.Name,
            IsEmailVerified = user.IsEmailVerified,
            IsSuperAdmin = user.IsSuperAdmin,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }
}
