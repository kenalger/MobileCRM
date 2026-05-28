using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class OrganizationRepository : IOrganizationRepository
{
    private readonly AppDbContext _context;

    public OrganizationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Organization?> GetByIdAsync(int id)
    {
        return await _context.Organizations.FindAsync(id);
    }

    public async Task<Organization?> GetByInviteCodeAsync(string inviteCode)
    {
        return await _context.Organizations
            .FirstOrDefaultAsync(o => o.InviteCode == inviteCode);
    }

    public async Task<Organization> CreateAsync(Organization organization)
    {
        _context.Organizations.Add(organization);
        await _context.SaveChangesAsync();
        return organization;
    }

    public async Task<bool> InviteCodeExistsAsync(string code)
    {
        return await _context.Organizations.AnyAsync(o => o.InviteCode == code);
    }

    public async Task<int> GetMemberCountAsync(int organizationId)
    {
        return await _context.OrganizationMembers.CountAsync(m => m.OrganizationId == organizationId);
    }

    public async Task<OrganizationMember?> GetMemberAsync(int memberId)
    {
        return await _context.OrganizationMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.Id == memberId);
    }

    public async Task RemoveMemberAsync(OrganizationMember member)
    {
        _context.OrganizationMembers.Remove(member);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateMemberAsync(OrganizationMember member)
    {
        _context.OrganizationMembers.Update(member);
        await _context.SaveChangesAsync();
    }
}
