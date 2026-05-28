using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IOrganizationRepository
{
    Task<Organization?> GetByIdAsync(int id);
    Task<Organization?> GetByInviteCodeAsync(string inviteCode);
    Task<Organization> CreateAsync(Organization organization);
    Task<bool> InviteCodeExistsAsync(string code);
    Task<int> GetMemberCountAsync(int organizationId);
    Task<OrganizationMember?> GetMemberAsync(int memberId);
    Task RemoveMemberAsync(OrganizationMember member);
    Task UpdateMemberAsync(OrganizationMember member);
}
