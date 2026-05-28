using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class OpportunityRepository : IOpportunityRepository
{
    private readonly AppDbContext _context;

    public OpportunityRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Opportunity?> GetByIdAsync(Guid id, int organizationId)
    {
        return await _context.Opportunities
            .Include(d => d.SalesStageNav)
            .Include(d => d.Person)
            .Include(d => d.OpportunityItems)
            .FirstOrDefaultAsync(d => d.Id == id && d.OrganizationId == organizationId);
    }

    public async Task<(List<Opportunity> Items, int TotalCount, decimal TotalAmount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        int? ownerUserId = null,
        IReadOnlyList<int>? salesStageIds = null,
        IReadOnlyList<string>? statuses = null,
        IReadOnlyList<string>? ratings = null,
        IReadOnlyList<int>? ownerUserIds = null,
        bool includeReleased = false,
        bool releasedOnly = false)
    {
        var query = _context.Opportunities
            .Where(d => d.OrganizationId == organizationId);

        // Release filter precedence:
        //   releasedOnly       → only deals with IsReleased == true (powers the
        //                        "Released" tab; visible to every member).
        //   ownerUserId set    → deals owned by that user, optionally OR
        //                        released, when includeReleased is true (powers
        //                        "My Deals" showing my own + claimable released).
        //   neither            → no release filter (admin All view).
        if (releasedOnly)
        {
            query = query.Where(d => d.IsReleased);
        }
        else if (ownerUserId.HasValue)
        {
            query = includeReleased
                ? query.Where(d => d.OwnerUserId == ownerUserId.Value || d.IsReleased)
                : query.Where(d => d.OwnerUserId == ownerUserId.Value);
        }

        if (ownerUserIds != null && ownerUserIds.Count > 0)
            query = query.Where(d => ownerUserIds.Contains(d.OwnerUserId));

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(d => d.Name.ToLower().Contains(term));
        }

        if (salesStageIds != null && salesStageIds.Count > 0)
            query = query.Where(d => d.SalesStageId != null && salesStageIds.Contains(d.SalesStageId.Value));

        if (statuses != null && statuses.Count > 0)
            query = query.Where(d => statuses.Contains(d.Status));

        if (ratings != null && ratings.Count > 0)
            query = query.Where(d => ratings.Contains(d.Rating));

        var totalCount = await query.CountAsync();
        // Pipeline total across the entire filtered set so the UI can show a
        // running total that respects scope + filters but ignores pagination.
        var totalAmount = totalCount == 0 ? 0m : await query.SumAsync(d => d.Amount);

        // Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
        var ordered = await query
            .Include(d => d.SalesStageNav)
            .Include(d => d.Person)
            .Include(d => d.OpportunityItems)
            .OrderByDescending(d => d.CreatedAtUtc)
            .ToListAsync();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount, totalAmount);
    }

    public async Task<Opportunity> CreateAsync(Opportunity opportunity)
    {
        _context.Opportunities.Add(opportunity);
        await _context.SaveChangesAsync();
        return opportunity;
    }

    public async Task<Opportunity> UpdateAsync(Opportunity opportunity)
    {
        opportunity.UpdatedAtUtc = DateTime.UtcNow;
        _context.Opportunities.Update(opportunity);
        await _context.SaveChangesAsync();
        return opportunity;
    }
}
