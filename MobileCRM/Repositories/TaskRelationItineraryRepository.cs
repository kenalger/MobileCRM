using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class TaskRelationItineraryRepository : ITaskRelationItineraryRepository
{
    private readonly AppDbContext _context;

    public TaskRelationItineraryRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<TaskRelationItinerary?> GetByIdAsync(Guid id)
    {
        return await _context.TaskRelationItineraries
            .FirstOrDefaultAsync(r => r.Id == id);
    }

    public async Task<List<TaskRelationItinerary>> GetByItineraryIdAsync(Guid itineraryId)
    {
        return await _context.TaskRelationItineraries
            .Where(r => r.ItineraryId == itineraryId)
            .ToListAsync();
    }

    public async Task<List<TaskRelationItinerary>> GetByTaskIdAsync(int taskId)
    {
        return await _context.TaskRelationItineraries
            .Where(r => r.TaskId == taskId)
            .ToListAsync();
    }

    public async Task<TaskRelationItinerary> CreateAsync(TaskRelationItinerary relation)
    {
        _context.TaskRelationItineraries.Add(relation);
        await _context.SaveChangesAsync();
        return relation;
    }

    public async Task DeleteAsync(TaskRelationItinerary relation)
    {
        _context.TaskRelationItineraries.Remove(relation);
        await _context.SaveChangesAsync();
    }
}
