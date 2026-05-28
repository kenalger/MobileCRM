using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class TermsRepository : ITermsRepository
{
    private readonly AppDbContext _context;

    public TermsRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<UserTermsAcceptance?> GetLatestForUserAsync(int userId)
    {
        return await _context.UserTermsAcceptances
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.AcceptedDate)
            .FirstOrDefaultAsync();
    }

    public async Task<UserTermsAcceptance?> GetByUserAndVersionAsync(int userId, string version)
    {
        return await _context.UserTermsAcceptances
            .FirstOrDefaultAsync(a => a.UserId == userId && a.AcceptedVersion == version);
    }

    public async Task<UserTermsAcceptance> CreateAsync(UserTermsAcceptance acceptance)
    {
        _context.UserTermsAcceptances.Add(acceptance);
        await _context.SaveChangesAsync();
        return acceptance;
    }
}
