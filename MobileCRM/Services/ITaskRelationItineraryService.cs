using MobileCRM.DTOs.TaskItineraries;
using MobileCRM.DTOs.TaskRelationItineraries;

namespace MobileCRM.Services;

public interface ITaskRelationItineraryService
{
    Task<List<TaskItineraryResponse>> GetTasksByItineraryIdAsync(Guid itineraryId, int organizationId);
    Task<List<TaskRelationItineraryResponse>> GetByTaskIdAsync(int taskId);
    Task<TaskRelationItineraryResponse> CreateAsync(CreateTaskRelationItineraryRequest request);
    Task<bool> DeleteAsync(Guid id);
}
