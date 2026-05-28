using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class TaskItineraryRepository : ITaskItineraryRepository
{
    private readonly AppDbContext _context;

    public TaskItineraryRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Task_Itinerary?> GetByIdAsync(int id, int organizationId)
    {
        return await _context.TaskItineraries
            .FirstOrDefaultAsync(t => t.Id == id && t.OrganizationId == organizationId);
    }

    public async Task<Task_Itinerary?> GetByIdForUserAsync(int id, int userId)
    {
        return await _context.TaskItineraries
            .FirstOrDefaultAsync(t => t.Id == id
                && (t.CreatedByUserId == userId || t.OwnerUserId == userId));
    }

    public async Task<(List<Task_Itinerary> Items, int TotalCount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        int? ownerUserId = null,
        string? status = null)
    {
        var query = _context.TaskItineraries
            .Where(t => t.OrganizationId == organizationId);

        if (ownerUserId.HasValue)
            query = query.Where(t => t.OwnerUserId == ownerUserId.Value);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(t => t.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(t => t.Description.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync();

        // Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
        var ordered = await query
            .OrderByDescending(t => t.Timestamp)
            .ToListAsync();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }

    public async Task<(List<Task_Itinerary> Items, int TotalCount)> GetPagedByUserInvolvementAsync(
        int userId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null)
    {
        var query = _context.TaskItineraries
            .Where(t => t.CreatedByUserId == userId || t.OwnerUserId == userId);

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(t => t.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(t => t.Description.ToLower().Contains(term));
        }

        var totalCount = await query.CountAsync();

        // Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
        var ordered = await query
            .OrderByDescending(t => t.Timestamp)
            .ToListAsync();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }

    public async Task<Task_Itinerary> CreateAsync(Task_Itinerary task)
    {
        _context.TaskItineraries.Add(task);
        await _context.SaveChangesAsync();
        return task;
    }

    public async Task<Task_Itinerary> UpdateAsync(Task_Itinerary task)
    {
        _context.TaskItineraries.Update(task);
        await _context.SaveChangesAsync();
        return task;
    }

    public async Task DeleteAsync(Task_Itinerary task)
    {
        _context.TaskItineraries.Remove(task);
        await _context.SaveChangesAsync();
    }

    public async Task<string> GetOwnerNameAsync(int userId)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Id == userId);
        return user != null ? $"{user.FirstName} {user.LastName}" : string.Empty;
    }

    public async Task<Dictionary<int, string>> GetOwnerNamesAsync(IEnumerable<int> userIds)
    {
        var ids = userIds.Distinct().ToList();
        var users = await _context.Users
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, Name = u.FirstName + " " + u.LastName })
            .ToListAsync();
        return users.ToDictionary(u => u.Id, u => u.Name);
    }
}
