using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class ItineraryRepository : IItineraryRepository
{
    private readonly AppDbContext _context;

    public ItineraryRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Itinerary?> GetByIdAsync(Guid id, int organizationId, int ownerUserId)
    {
        return await _context.Itineraries
            .FirstOrDefaultAsync(i => i.Id == id
                && i.OrganizationId == organizationId
                && i.OwnerUserId == ownerUserId);
    }

    public async Task<(List<Itinerary> Items, int TotalCount)> GetPagedAsync(
        int organizationId,
        int ownerUserId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null)
    {
        var query = _context.Itineraries
            .Where(i => i.OrganizationId == organizationId && i.OwnerUserId == ownerUserId);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(i => i.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(i =>
                i.Title.ToLower().Contains(term) ||
                i.Description.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync();

        // Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
        var ordered = await query
            .OrderByDescending(i => i.CreatedDate)
            .ToListAsync();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }

    public async Task<Itinerary> CreateAsync(Itinerary itinerary)
    {
        _context.Itineraries.Add(itinerary);
        await _context.SaveChangesAsync();
        return itinerary;
    }

    public async Task<Itinerary> UpdateAsync(Itinerary itinerary)
    {
        _context.Itineraries.Update(itinerary);
        await _context.SaveChangesAsync();
        return itinerary;
    }

    public async Task DeleteAsync(Itinerary itinerary)
    {
        _context.Itineraries.Remove(itinerary);
        await _context.SaveChangesAsync();
    }
}
