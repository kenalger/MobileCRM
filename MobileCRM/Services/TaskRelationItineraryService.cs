using MobileCRM.DTOs.TaskItineraries;
using MobileCRM.DTOs.TaskRelationItineraries;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class TaskRelationItineraryService : ITaskRelationItineraryService
{
    private readonly ITaskRelationItineraryRepository _relationRepo;
    private readonly ITaskItineraryRepository _taskRepo;

    public TaskRelationItineraryService(
        ITaskRelationItineraryRepository relationRepo,
        ITaskItineraryRepository taskRepo)
    {
        _relationRepo = relationRepo;
        _taskRepo = taskRepo;
    }

    public async Task<List<TaskItineraryResponse>> GetTasksByItineraryIdAsync(Guid itineraryId, int organizationId)
    {
        var relations = await _relationRepo.GetByItineraryIdAsync(itineraryId);
        var tasks = new List<TaskItineraryResponse>();

        foreach (var rel in relations)
        {
            var task = await _taskRepo.GetByIdAsync(rel.TaskId, organizationId);
            if (task != null)
            {
                tasks.Add(new TaskItineraryResponse
                {
                    Id = task.Id,
                    Description = task.Description,
                    OpportunityId = task.OpportunityId,
                    Timestamp = task.Timestamp,
                    OrganizationId = task.OrganizationId,
                    Status = task.Status,
                    Priority = task.Priority,
                    CompleteAt = task.CompleteAt,
                    OwnerUserId = task.OwnerUserId
                });
            }
        }

        return tasks;
    }

    public async Task<List<TaskRelationItineraryResponse>> GetByTaskIdAsync(int taskId)
    {
        var relations = await _relationRepo.GetByTaskIdAsync(taskId);
        return relations.Select(r => new TaskRelationItineraryResponse
        {
            Id = r.Id,
            ItineraryId = r.ItineraryId,
            TaskId = r.TaskId
        }).ToList();
    }

    public async Task<TaskRelationItineraryResponse> CreateAsync(CreateTaskRelationItineraryRequest request)
    {
        var relation = new TaskRelationItinerary
        {
            Id = Guid.NewGuid(),
            ItineraryId = request.ItineraryId,
            TaskId = request.TaskId
        };

        await _relationRepo.CreateAsync(relation);

        return new TaskRelationItineraryResponse
        {
            Id = relation.Id,
            ItineraryId = relation.ItineraryId,
            TaskId = relation.TaskId
        };
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var relation = await _relationRepo.GetByIdAsync(id);
        if (relation == null) return false;

        await _relationRepo.DeleteAsync(relation);
        return true;
    }
}
