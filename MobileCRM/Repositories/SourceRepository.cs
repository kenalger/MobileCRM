using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class SourceRepository : ISourceRepository
{
    private readonly AppDbContext _context;

    public SourceRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Source?> GetByIdAsync(int id, int organizationId)
    {
        return await _context.Sources
            .FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == organizationId);
    }

    public async Task<List<Source>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null)
    {
        var query = _context.Sources.Where(s => s.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(s => s.Name.ToLower().Contains(term));
        }

        if (isActive.HasValue)
            query = query.Where(s => s.IsActive == isActive.Value);

        return await query.OrderBy(s => s.Name).ToListAsync();
    }

    public async Task<bool> ExistsByNameAsync(string name, int organizationId, int? excludeId = null)
    {
        var query = _context.Sources
            .Where(s => s.OrganizationId == organizationId && s.Name.ToLower() == name.ToLower());

        if (excludeId.HasValue)
            query = query.Where(s => s.Id != excludeId.Value);

        return await query.AnyAsync();
    }

    public async Task<Source> CreateAsync(Source source)
    {
        _context.Sources.Add(source);
        await _context.SaveChangesAsync();
        return source;
    }

    public async Task<Source> UpdateAsync(Source source)
    {
        source.UpdatedAtUtc = DateTime.UtcNow;
        _context.Sources.Update(source);
        await _context.SaveChangesAsync();
        return source;
    }

    public async Task DeleteAsync(Source source)
    {
        _context.Sources.Remove(source);
        await _context.SaveChangesAsync();
    }
}
