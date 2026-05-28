using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class SalesStageRepository : ISalesStageRepository
{
    private readonly AppDbContext _context;

    public SalesStageRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<SalesStage?> GetByIdAsync(int id, int organizationId)
    {
        return await _context.SalesStages
            .FirstOrDefaultAsync(s => s.Id == id && s.OrganizationId == organizationId);
    }

    public async Task<List<SalesStage>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null)
    {
        var query = _context.SalesStages.Where(s => s.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(s =>
                s.Name.ToLower().Contains(term) ||
                (s.Description != null && s.Description.ToLower().Contains(term)));
        }

        if (isActive.HasValue)
            query = query.Where(s => s.IsActive == isActive.Value);

        return await query.OrderBy(s => s.DisplayOrder).ThenBy(s => s.Name).ToListAsync();
    }

    public async Task<bool> ExistsByNameAsync(string name, int organizationId, int? excludeId = null)
    {
        var query = _context.SalesStages
            .Where(s => s.OrganizationId == organizationId && s.Name.ToLower() == name.ToLower());

        if (excludeId.HasValue)
            query = query.Where(s => s.Id != excludeId.Value);

        return await query.AnyAsync();
    }

    public async Task<int> GetMaxDisplayOrderAsync(int organizationId)
    {
        var any = await _context.SalesStages
            .Where(s => s.OrganizationId == organizationId)
            .AnyAsync();

        if (!any) return -1;

        return await _context.SalesStages
            .Where(s => s.OrganizationId == organizationId)
            .MaxAsync(s => s.DisplayOrder);
    }

    public async Task<SalesStage> CreateAsync(SalesStage salesStage)
    {
        _context.SalesStages.Add(salesStage);
        await _context.SaveChangesAsync();
        return salesStage;
    }

    public async Task<SalesStage> UpdateAsync(SalesStage salesStage)
    {
        salesStage.UpdatedAtUtc = DateTime.UtcNow;
        _context.SalesStages.Update(salesStage);
        await _context.SaveChangesAsync();
        return salesStage;
    }

    public async Task UpdateManyAsync(List<SalesStage> stages)
    {
        var now = DateTime.UtcNow;
        foreach (var stage in stages)
        {
            stage.UpdatedAtUtc = now;
        }
        _context.SalesStages.UpdateRange(stages);
        await _context.SaveChangesAsync();
    }

    public async Task DeleteAsync(SalesStage salesStage)
    {
        _context.SalesStages.Remove(salesStage);
        await _context.SaveChangesAsync();
    }
}
