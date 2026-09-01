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

    public Task<List<Opportunity>> GetPushedAwaitingApprovalAsync(int organizationId, CancellationToken ct = default) =>
        _context.Opportunities
            .Where(d => d.OrganizationId == organizationId
                        && d.TradingSalesOrderId != null
                        && d.TradingSoApprovalNotifiedAtUtc == null
                        && d.Status != "Won"
                        && d.Status != "Lost")
            .ToListAsync(ct);

    public async Task<List<IdleOpenDeal>> GetIdleOpenDealsForOwnersAsync(
        IReadOnlyCollection<int> ownerUserIds, DateTime cutoffUtc, CancellationToken ct = default)
    {
        if (ownerUserIds.Count == 0) return new List<IdleOpenDeal>();

        // 1) Every open, un-released deal owned by any of the target reps.
        var openDeals = await _context.Opportunities
            .AsNoTracking()
            .Where(d => ownerUserIds.Contains(d.OwnerUserId)
                        && d.Status == "Open"
                        && !d.IsReleased)
            .Select(d => new { d.Id, d.OwnerUserId, d.OrganizationId, d.Name, d.Amount, d.CreatedAtUtc, d.PersonId })
            .ToListAsync(ct);

        if (openDeals.Count == 0) return new List<IdleOpenDeal>();

        // 2) Latest activity timestamp per deal (a deal is "quiet" when this —
        //    or its creation time, if it has none — predates the cutoff).
        var dealIds = openDeals.Select(d => d.Id).ToList();
        var lastActivity = await _context.Activities
            .AsNoTracking()
            .Where(a => a.OpportunityId != null && dealIds.Contains(a.OpportunityId.Value))
            .GroupBy(a => a.OpportunityId!.Value)
            .Select(g => new { OpportunityId = g.Key, Last = g.Max(a => (DateTime?)a.Timestamp) })
            .ToListAsync(ct);
        var lastMap = lastActivity.ToDictionary(x => x.OpportunityId, x => x.Last);

        // 2b) A deal whose CONTACT was worked before the deal existed is not
        //     idle — the same union the deal timeline shows. Deal-less
        //     activities are keyed by contact, so they are folded in here.
        var personIds = openDeals.Where(d => d.PersonId.HasValue)
            .Select(d => d.PersonId!.Value).Distinct().ToList();
        var lastByPerson = personIds.Count == 0
            ? new Dictionary<Guid, DateTime?>()
            : (await _context.Activities
                .AsNoTracking()
                .Where(a => a.OpportunityId == null
                    && a.PersonId != null
                    && personIds.Contains(a.PersonId.Value))
                .GroupBy(a => a.PersonId!.Value)
                .Select(g => new { PersonId = g.Key, Last = g.Max(a => (DateTime?)a.Timestamp) })
                .ToListAsync(ct))
              .ToDictionary(x => x.PersonId, x => x.Last);

        var idle = new List<IdleOpenDeal>();
        foreach (var d in openDeals)
        {
            var lastTouch = lastMap.TryGetValue(d.Id, out var l) && l.HasValue ? l.Value : d.CreatedAtUtc;

            if (d.PersonId.HasValue
                && lastByPerson.TryGetValue(d.PersonId.Value, out var pl)
                && pl.HasValue && pl.Value > lastTouch)
                lastTouch = pl.Value;

            if (lastTouch < cutoffUtc)
                idle.Add(new IdleOpenDeal(d.Id, d.OwnerUserId, d.OrganizationId, d.Name, d.Amount, lastTouch));
        }
        return idle;
    }

    public async Task<Opportunity?> GetByIdAsync(Guid id, int organizationId)
    {
        return await _context.Opportunities
            .Include(d => d.SalesStageNav)
            .Include(d => d.Person)
            .Include(d => d.OpportunityItems)
            .Include(d => d.OwnerUser)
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
        IReadOnlyList<Guid>? personIds = null,
        bool releasedOnly = false)
    {
        var query = _context.Opportunities
            .AsNoTracking()
            .Where(d => d.OrganizationId == organizationId);

        // Released deals live ONLY on the Released tab. Every other view (My
        // Deals, All Deals) excludes them so the claim pool can't leak into
        // per-rep or org-wide listings. releasedOnly short-circuits any
        // owner filter — the Released tab is org-wide regardless of caller.
        if (releasedOnly)
        {
            query = query.Where(d => d.IsReleased);
        }
        else
        {
            query = query.Where(d => !d.IsReleased);
            if (ownerUserId.HasValue)
                query = query.Where(d => d.OwnerUserId == ownerUserId.Value);
        }

        if (ownerUserIds != null && ownerUserIds.Count > 0)
            query = query.Where(d => ownerUserIds.Contains(d.OwnerUserId));

        if (personIds != null && personIds.Count > 0)
            query = query.Where(d => d.PersonId.HasValue && personIds.Contains(d.PersonId.Value));

        if (!string.IsNullOrWhiteSpace(search))
        {
            // Broad, SQL-translatable search across the deal, its contact, its
            // line items, and its owner — so the Deals search bar finds a deal
            // by ANY of these, across the WHOLE org (not just the loaded page).
            var term = search.ToLower();
            query = query.Where(d =>
                d.Name.ToLower().Contains(term)
                || (d.Description != null && d.Description.ToLower().Contains(term))
                || d.Item.ToLower().Contains(term)
                || d.Status.ToLower().Contains(term)
                || d.Rating.ToLower().Contains(term)
                || (d.CloseReason != null && d.CloseReason.ToLower().Contains(term))
                || (d.Person != null && (
                        d.Person.FirstName.ToLower().Contains(term)
                        || d.Person.LastName.ToLower().Contains(term)
                        || (d.Person.FirstName + " " + d.Person.LastName).ToLower().Contains(term)
                        || (d.Person.CompanyName != null && d.Person.CompanyName.ToLower().Contains(term))
                        || (d.Person.Email != null && d.Person.Email.ToLower().Contains(term))
                        || (d.Person.Phone != null && d.Person.Phone.ToLower().Contains(term))
                   ))
                || d.OpportunityItems.Any(i => i.ItemName.ToLower().Contains(term))
                || (d.OwnerUser != null && (
                        d.OwnerUser.FirstName.ToLower().Contains(term)
                        || d.OwnerUser.LastName.ToLower().Contains(term)
                        || (d.OwnerUser.FirstName + " " + d.OwnerUser.LastName).ToLower().Contains(term)
                   )));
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

        // SQL-side pagination via LIMIT/OFFSET. AsSplitQuery prevents the
        // OpportunityItems collection include from cartesian-multiplying rows.
        var items = await query
            .OrderByDescending(d => d.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(d => d.SalesStageNav)
            .Include(d => d.Person)
            .Include(d => d.OpportunityItems)
            .Include(d => d.OwnerUser)
            .AsSplitQuery()
            .ToListAsync();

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
