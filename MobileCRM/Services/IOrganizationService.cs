using MobileCRM.DTOs;
using MobileCRM.DTOs.Organizations;

namespace MobileCRM.Services;

public interface IOrganizationService
{
    Task<List<UserOrganizationResponse>> GetUserOrganizationsAsync(int userId);
    Task<OnboardingStatusResponse> GetOnboardingStatusAsync(int userId);
    Task<AuthResponse> CreateOrganizationAsync(int userId, CreateOrganizationRequest request);
    Task<AuthResponse> JoinOrganizationAsync(int userId, JoinOrganizationRequest request);
    Task<OrganizationResponse?> GetCurrentOrganizationAsync(int userId, int organizationId);
    Task<List<MemberResponse>> GetMembersAsync(int organizationId);
    Task KickMemberAsync(int adminUserId, int organizationId, int memberId);
    Task UpdateMemberRoleAsync(int callerUserId, int organizationId, UpdateMemberRoleRequest request);
    Task<OrganizationSetupStatusResponse> GetSetupStatusAsync(int userId, int organizationId);
    /// <summary>
    /// Set or change the organization's OrganizationType (GENERAL / REALTY /
    /// MANUFACTURING). Admin-tier only. Changeable at any time (drives feature
    /// module gating + the per-opportunity item rule).
    /// </summary>
    Task<OrganizationResponse> SetOrganizationTypeAsync(int userId, int organizationId, SetOrganizationTypeRequest request);
}
