using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface ITaskRelationItineraryRepository
{
    Task<TaskRelationItinerary?> GetByIdAsync(Guid id);
    Task<List<TaskRelationItinerary>> GetByItineraryIdAsync(Guid itineraryId);
    Task<List<TaskRelationItinerary>> GetByTaskIdAsync(int taskId);
    Task<TaskRelationItinerary> CreateAsync(TaskRelationItinerary relation);
    Task DeleteAsync(TaskRelationItinerary relation);
}
