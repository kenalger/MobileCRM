using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using MobileCRM.Data;
using MobileCRM.DTOs;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class OrganizationService : IOrganizationService
{
    private readonly AppDbContext _context;
    private readonly IOrganizationRepository _orgRepo;
    private readonly IActivityTypeRepository _activityTypeRepo;
    private readonly IConfiguration _configuration;

    public OrganizationService(
        AppDbContext context,
        IOrganizationRepository orgRepo,
        IActivityTypeRepository activityTypeRepo,
        IConfiguration configuration)
    {
        _context = context;
        _orgRepo = orgRepo;
        _activityTypeRepo = activityTypeRepo;
        _configuration = configuration;
    }

    public async Task<OnboardingStatusResponse> GetOnboardingStatusAsync(int userId)
    {
        var membership = await _context.OrganizationMembers
            .Include(m => m.Organization)
            .FirstOrDefaultAsync(m => m.UserId == userId);

        if (membership == null)
        {
            return new OnboardingStatusResponse { HasOrganization = false };
        }

        var memberCount = await _orgRepo.GetMemberCountAsync(membership.OrganizationId);

        return new OnboardingStatusResponse
        {
            HasOrganization = true,
            Organization = new OrganizationResponse
            {
                Id = membership.Organization.Id,
                Name = membership.Organization.Name,
                InviteCode = membership.Organization.InviteCode,
                Role = membership.Role,
                BusinessType = membership.Organization.BusinessType,
                OrganizationType = membership.Organization.OrganizationType,
                MemberCount = memberCount,
                CreatedAt = membership.Organization.CreatedAt
            }
        };
    }

    public async Task<AuthResponse> CreateOrganizationAsync(int userId, CreateOrganizationRequest request)
    {
        var user = await _context.Users
            .Include(u => u.OrganizationMemberships)
            .FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new KeyNotFoundException("User not found.");

        // Generate unique invite code
        var inviteCode = await GenerateInviteCodeAsync();

        // Normalize business type — only Realty/Trading are valid; default to Trading.
        var businessType = string.Equals(request.BusinessType, "Realty", StringComparison.OrdinalIgnoreCase)
            ? "Realty"
            : "Trading";

        // Validate the new organization type. Required at creation time so
        // every new org enters the system with an intentional value; legacy
        // orgs that pre-date this column complete it later via the setup
        // popup.
        var orgType = OrganizationTypes.Normalize(request.OrganizationType)
            ?? throw new InvalidOperationException(
                "OrganizationType is required and must be either 'GENERAL' or 'REALTY'.");

        // Create the organization
        var organization = new Organization
        {
            Name = request.Name,
            InviteCode = inviteCode,
            BusinessType = businessType,
            OrganizationType = orgType,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await _orgRepo.CreateAsync(organization);

        // Create membership record (Admin)
        var membership = new OrganizationMember
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = "Admin",
            JoinedAt = DateTime.UtcNow
        };
        _context.OrganizationMembers.Add(membership);
        await _context.SaveChangesAsync();

        // Seed default activity types (Message/Call/Meeting) for the new org
        await _activityTypeRepo.SeedDefaultsAsync(organization.Id, user.Id);

        // Load the organization nav for MapToDto
        membership.Organization = organization;

        // Return fresh token with real OrganizationId
        var token = GenerateJwtToken(user, membership);
        return new AuthResponse
        {
            Token = token,
            User = MapToDto(user, membership)
        };
    }

    public async Task<AuthResponse> JoinOrganizationAsync(int userId, JoinOrganizationRequest request)
    {
        var user = await _context.Users
            .Include(u => u.OrganizationMemberships)
            .FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new KeyNotFoundException("User not found.");

        // Strip non-alphanumeric chars (dashes, spaces, etc.) and normalize
        var cleanCode = new string(request.InviteCode.Where(char.IsLetterOrDigit).ToArray()).ToUpper();

        if (string.IsNullOrEmpty(cleanCode))
            throw new KeyNotFoundException("Invalid invite code. No organization found.");

        var organization = await _orgRepo.GetByInviteCodeAsync(cleanCode)
            ?? throw new KeyNotFoundException("Invalid invite code. No organization found.");

        // Check if user is already a member of this organization
        if (user.OrganizationMemberships.Any(m => m.OrganizationId == organization.Id))
            throw new InvalidOperationException("You are already a member of this organization.");

        // Create membership record (Member)
        var membership = new OrganizationMember
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = "Member",
            JoinedAt = DateTime.UtcNow
        };
        _context.OrganizationMembers.Add(membership);
        await _context.SaveChangesAsync();

        // Set the organization nav for MapToDto
        membership.Organization = organization;

        // Return fresh token with real OrganizationId
        var token = GenerateJwtToken(user, membership);
        return new AuthResponse
        {
            Token = token,
            User = MapToDto(user, membership)
        };
    }

    public async Task<OrganizationResponse?> GetCurrentOrganizationAsync(int userId, int organizationId)
    {
        var membership = await _context.OrganizationMembers
            .Include(m => m.Organization)
            .FirstOrDefaultAsync(m => m.UserId == userId && m.OrganizationId == organizationId);

        if (membership == null) return null;

        var memberCount = await _orgRepo.GetMemberCountAsync(membership.OrganizationId);

        return new OrganizationResponse
        {
            Id = membership.Organization.Id,
            Name = membership.Organization.Name,
            InviteCode = membership.Organization.InviteCode,
            Role = membership.Role,
            BusinessType = membership.Organization.BusinessType,
            OrganizationType = membership.Organization.OrganizationType,
            MemberCount = memberCount,
            CreatedAt = membership.Organization.CreatedAt
        };
    }

    public async Task<OrganizationSetupStatusResponse> GetSetupStatusAsync(int userId, int organizationId)
    {
        var membership = await _context.OrganizationMembers
            .Include(m => m.Organization)
            .FirstOrDefaultAsync(m => m.UserId == userId && m.OrganizationId == organizationId)
            ?? throw new UnauthorizedAccessException("You are not a member of this organization.");

        return new OrganizationSetupStatusResponse
        {
            OrganizationId = membership.OrganizationId,
            OrganizationType = membership.Organization.OrganizationType,
            IsSetupComplete = !string.IsNullOrWhiteSpace(membership.Organization.OrganizationType),
            CanSetOrganizationType = IsElevatedRole(membership.Role),
            Role = membership.Role,
        };
    }

    public async Task<OrganizationResponse> SetOrganizationTypeAsync(int userId, int organizationId, SetOrganizationTypeRequest request)
    {
        var membership = await _context.OrganizationMembers
            .Include(m => m.Organization)
            .FirstOrDefaultAsync(m => m.UserId == userId && m.OrganizationId == organizationId)
            ?? throw new UnauthorizedAccessException("You are not a member of this organization.");

        if (!IsElevatedRole(membership.Role))
        {
            throw new UnauthorizedAccessException(
                "Only an Admin, CoAdmin, or Supervisor can set the organization type.");
        }

        var normalized = OrganizationTypes.Normalize(request.OrganizationType)
            ?? throw new InvalidOperationException(
                "OrganizationType must be either 'GENERAL' or 'REALTY'.");

        var organization = membership.Organization;

        // Once set, the value is intentionally locked. A future "change type"
        // flow can relax this, but silently overwriting on subsequent POSTs
        // would let a malicious admin flip module gating on a live org.
        if (!string.IsNullOrWhiteSpace(organization.OrganizationType)
            && !string.Equals(organization.OrganizationType, normalized, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Organization type has already been set and cannot be changed.");
        }

        organization.OrganizationType = normalized;
        organization.UpdatedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var memberCount = await _orgRepo.GetMemberCountAsync(organization.Id);
        return new OrganizationResponse
        {
            Id = organization.Id,
            Name = organization.Name,
            InviteCode = organization.InviteCode,
            Role = membership.Role,
            BusinessType = organization.BusinessType,
            OrganizationType = organization.OrganizationType,
            MemberCount = memberCount,
            CreatedAt = organization.CreatedAt,
        };
    }

    private static bool IsElevatedRole(string role) =>
        role == "Admin" || role == "CoAdmin" || role == "Supervisor";

    public async Task<List<MemberResponse>> GetMembersAsync(int organizationId)
    {
        // Exclude disabled accounts from the team roster — they shouldn't
        // surface anywhere in the UI per the disabled-accounts spec.
        return await _context.OrganizationMembers
            .Where(m => m.OrganizationId == organizationId && !m.User.IsDisabled)
            .Include(m => m.User)
            .OrderByDescending(m => m.Role == "Admin")
            .ThenByDescending(m => m.Role == "CoAdmin")
            .ThenByDescending(m => m.Role == "Supervisor")
            .ThenBy(m => m.JoinedAt)
            .Select(m => new MemberResponse
            {
                Id = m.Id,
                UserId = m.UserId,
                FirstName = m.User.FirstName,
                LastName = m.User.LastName,
                Email = m.User.Email,
                Role = m.Role,
                JoinedAt = m.JoinedAt
            })
            .ToListAsync();
    }

    public async Task KickMemberAsync(int adminUserId, int organizationId, int memberId)
    {
        // Only Admin can kick members
        var callerMembership = await _context.OrganizationMembers
            .FirstOrDefaultAsync(m => m.UserId == adminUserId && m.OrganizationId == organizationId)
            ?? throw new UnauthorizedAccessException("You are not a member of this organization.");

        if (callerMembership.Role != "Admin")
            throw new UnauthorizedAccessException("Only the Admin can remove members from the organization.");

        var targetMember = await _orgRepo.GetMemberAsync(memberId)
            ?? throw new KeyNotFoundException("Member not found.");

        if (targetMember.OrganizationId != organizationId)
            throw new UnauthorizedAccessException("This member does not belong to your organization.");

        if (targetMember.UserId == adminUserId)
            throw new InvalidOperationException("You cannot remove yourself from the organization.");

        await _orgRepo.RemoveMemberAsync(targetMember);
    }

    public async Task UpdateMemberRoleAsync(int callerUserId, int organizationId, UpdateMemberRoleRequest request)
    {
        // Admin, CoAdmin, and Supervisor can update roles. Supervisor and
        // CoAdmin share the same elevated permission set; only the original
        // Admin can demote/promote them.
        var callerMembership = await _context.OrganizationMembers
            .FirstOrDefaultAsync(m => m.UserId == callerUserId && m.OrganizationId == organizationId)
            ?? throw new UnauthorizedAccessException("You are not a member of this organization.");

        if (callerMembership.Role != "Admin"
            && callerMembership.Role != "CoAdmin"
            && callerMembership.Role != "Supervisor")
        {
            throw new UnauthorizedAccessException("Only Admin, CoAdmin, or Supervisor can update member roles.");
        }

        var targetMember = await _orgRepo.GetMemberAsync(request.MemberId)
            ?? throw new KeyNotFoundException("Member not found.");

        if (targetMember.OrganizationId != organizationId)
            throw new UnauthorizedAccessException("This member does not belong to your organization.");

        // Cannot change the Admin's role
        if (targetMember.Role == "Admin")
            throw new InvalidOperationException("Cannot change the Admin's role.");

        // Non-Admin elevated roles cannot demote each other — only the org
        // Admin can change a CoAdmin or Supervisor's role.
        var callerIsElevatedNonAdmin =
            callerMembership.Role == "CoAdmin" || callerMembership.Role == "Supervisor";
        var targetIsElevatedNonAdmin =
            targetMember.Role == "CoAdmin" || targetMember.Role == "Supervisor";
        if (callerIsElevatedNonAdmin && targetIsElevatedNonAdmin)
        {
            throw new UnauthorizedAccessException(
                "Only the Admin can change a CoAdmin or Supervisor's role.");
        }

        targetMember.Role = request.Role;
        await _orgRepo.UpdateMemberAsync(targetMember);
    }

    public async Task<List<UserOrganizationResponse>> GetUserOrganizationsAsync(int userId)
    {
        return await _context.OrganizationMembers
            .Where(m => m.UserId == userId)
            .Include(m => m.Organization)
            .Select(m => new UserOrganizationResponse
            {
                Id = m.Organization.Id,
                Name = m.Organization.Name,
                Role = m.Role,
                MemberCount = m.Organization.Members.Count,
                BusinessType = m.Organization.BusinessType,
                OrganizationType = m.Organization.OrganizationType
            })
            .ToListAsync();
    }

    // ── Private helpers ──

    private async Task<string> GenerateInviteCodeAsync()
    {
        // Uppercase alphanumeric, no 0/O/1/I to avoid confusion
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var random = Random.Shared;

        for (int attempt = 0; attempt < 5; attempt++)
        {
            var code = new string(Enumerable.Range(0, 8)
                .Select(_ => chars[random.Next(chars.Length)]).ToArray());

            if (!await _orgRepo.InviteCodeExistsAsync(code))
                return code;
        }

        throw new InvalidOperationException("Failed to generate a unique invite code. Please try again.");
    }

    private string GenerateJwtToken(User user, OrganizationMember membership)
    {
        var jwtSettings = _configuration.GetSection("JwtSettings");
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings["Key"]!));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim("OrganizationId", membership.OrganizationId.ToString()),
            new Claim("Role", membership.Role),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.GivenName, user.FirstName),
            new Claim(ClaimTypes.Surname, user.LastName)
        };

        var token = new JwtSecurityToken(
            issuer: jwtSettings["Issuer"],
            audience: jwtSettings["Audience"],
            claims: claims,
            expires: DateTime.UtcNow.AddMinutes(double.Parse(jwtSettings["ExpiryMinutes"]!)),
            signingCredentials: credentials
        );

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static UserDto MapToDto(User user, OrganizationMember membership)
    {
        return new UserDto
        {
            Id = user.Id,
            OrganizationId = membership.OrganizationId,
            Email = user.Email,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Role = membership.Role,
            OrganizationName = membership.Organization?.Name,
            // Without this, the response defaults to false and the web router's
            // ProtectedRoute bounces a just-joined user back to /verify-email.
            // Paylalo-onboarded users have IsEmailVerified=true (the JWT proved
            // it); legacy users have it set by the verification flow earlier.
            IsEmailVerified = user.IsEmailVerified,
            CreatedAt = user.CreatedAt,
            UpdatedAt = user.UpdatedAt
        };
    }
}
