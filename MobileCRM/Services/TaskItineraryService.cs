using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.TaskItineraries;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class TaskItineraryService : ITaskItineraryService
{
    private readonly ITaskItineraryRepository _taskRepo;

    public TaskItineraryService(ITaskItineraryRepository taskRepo)
    {
        _taskRepo = taskRepo;
    }

    // Used by admin endpoints (org-scoped)
    public async Task<TaskItineraryResponse?> GetByIdAsync(int id, int organizationId)
    {
        var task = await _taskRepo.GetByIdAsync(id, organizationId);
        if (task == null) return null;
        return await MapToResponseWithName(task);
    }

    // Used by regular user endpoints (user-scoped: creator OR assignee)
    public async Task<TaskItineraryResponse?> GetByIdForUserAsync(int id, int userId)
    {
        var task = await _taskRepo.GetByIdForUserAsync(id, userId);
        if (task == null) return null;
        return await MapToResponseWithName(task);
    }

    // Used by admin endpoints (org-scoped)
    public async Task<PagedResponse<TaskItineraryResponse>> GetPagedAsync(
        int organizationId, int page, int pageSize,
        string? search, int? ownerUserId = null, string? status = null)
    {
        var (items, totalCount) = await _taskRepo.GetPagedAsync(
            organizationId, page, pageSize, search, ownerUserId, status);

        var userIds = items.Select(t => t.OwnerUserId).Distinct();
        var names = await _taskRepo.GetOwnerNamesAsync(userIds);

        var mapped = items.Select(t =>
        {
            var r = MapToResponse(t);
            r.OwnerUserName = names.GetValueOrDefault(t.OwnerUserId, string.Empty);
            return r;
        }).ToList();

        return new PagedResponse<TaskItineraryResponse>
        {
            Items = mapped,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    // Used by regular user endpoints (user-scoped: creator OR assignee)
    public async Task<PagedResponse<TaskItineraryResponse>> GetPagedByUserInvolvementAsync(
        int userId, int page, int pageSize,
        string? search, string? status = null)
    {
        var (items, totalCount) = await _taskRepo.GetPagedByUserInvolvementAsync(
            userId, page, pageSize, search, status);

        var userIds = items.Select(t => t.OwnerUserId).Distinct();
        var names = await _taskRepo.GetOwnerNamesAsync(userIds);

        var mapped = items.Select(t =>
        {
            var r = MapToResponse(t);
            r.OwnerUserName = names.GetValueOrDefault(t.OwnerUserId, string.Empty);
            return r;
        }).ToList();

        return new PagedResponse<TaskItineraryResponse>
        {
            Items = mapped,
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    // Self-created task (creator == owner)
    public async Task<TaskItineraryResponse> CreateAsync(
        CreateTaskItineraryRequest request, int ownerUserId, int organizationId)
    {
        return await CreateAsync(request, ownerUserId, ownerUserId, organizationId);
    }

    // Admin-created task (creator != owner)
    public async Task<TaskItineraryResponse> CreateAsync(
        CreateTaskItineraryRequest request, int ownerUserId, int createdByUserId, int organizationId)
    {
        var task = new Task_Itinerary
        {
            Description = request.Description,
            OpportunityId = request.OpportunityId,
            Timestamp = DateTime.UtcNow,
            OrganizationId = organizationId,
            Status = "Pending",
            Priority = request.Priority,
            CompleteAt = request.CompleteAt,
            OwnerUserId = ownerUserId,
            CreatedByUserId = createdByUserId
        };

        await _taskRepo.CreateAsync(task);
        return await MapToResponseWithName(task);
    }

    // Used by regular user endpoints (user-scoped access check)
    public async Task<TaskItineraryResponse?> UpdateForUserAsync(
        int id, UpdateTaskItineraryRequest request, int userId)
    {
        var task = await _taskRepo.GetByIdForUserAsync(id, userId);
        if (task == null) return null;

        task.Description = request.Description;
        task.OpportunityId = request.OpportunityId;
        task.Status = request.Status;
        task.Priority = request.Priority;
        task.CompleteAt = request.CompleteAt;

        await _taskRepo.UpdateAsync(task);
        return await MapToResponseWithName(task);
    }

    // Used by admin endpoints (org-scoped)
    public async Task<TaskItineraryResponse?> UpdateAsync(
        int id, UpdateTaskItineraryRequest request, int organizationId)
    {
        var task = await _taskRepo.GetByIdAsync(id, organizationId);
        if (task == null) return null;

        task.Description = request.Description;
        task.OpportunityId = request.OpportunityId;
        task.Status = request.Status;
        task.Priority = request.Priority;
        task.CompleteAt = request.CompleteAt;

        await _taskRepo.UpdateAsync(task);
        return await MapToResponseWithName(task);
    }

    // Used by regular user endpoints (user-scoped access check)
    public async Task<TaskItineraryResponse?> ChangeStatusForUserAsync(
        int id, string status, int userId)
    {
        var task = await _taskRepo.GetByIdForUserAsync(id, userId);
        if (task == null) return null;

        task.Status = status;
        await _taskRepo.UpdateAsync(task);
        return await MapToResponseWithName(task);
    }

    // Used by admin endpoints (org-scoped)
    public async Task<TaskItineraryResponse?> ChangeStatusAsync(
        int id, string status, int organizationId)
    {
        var task = await _taskRepo.GetByIdAsync(id, organizationId);
        if (task == null) return null;

        task.Status = status;
        await _taskRepo.UpdateAsync(task);
        return await MapToResponseWithName(task);
    }

    // Used by regular user endpoints (user-scoped access check)
    public async Task<bool> DeleteForUserAsync(int id, int userId)
    {
        var task = await _taskRepo.GetByIdForUserAsync(id, userId);
        if (task == null) return false;

        await _taskRepo.DeleteAsync(task);
        return true;
    }

    // Used by admin endpoints (org-scoped)
    public async Task<bool> DeleteAsync(int id, int organizationId)
    {
        var task = await _taskRepo.GetByIdAsync(id, organizationId);
        if (task == null) return false;

        await _taskRepo.DeleteAsync(task);
        return true;
    }

    public async Task<TaskItineraryResponse?> ReassignForUserAsync(int id, int newOwnerUserId, int userId)
    {
        var task = await _taskRepo.GetByIdForUserAsync(id, userId);
        if (task == null) return null;

        task.OwnerUserId = newOwnerUserId;
        await _taskRepo.UpdateAsync(task);
        return await MapToResponseWithName(task);
    }

    private async Task<TaskItineraryResponse> MapToResponseWithName(Task_Itinerary task)
    {
        var name = await _taskRepo.GetOwnerNameAsync(task.OwnerUserId);
        return new TaskItineraryResponse
        {
            Id = task.Id,
            Description = task.Description,
            OpportunityId = task.OpportunityId,
            Timestamp = task.Timestamp,
            OrganizationId = task.OrganizationId,
            Status = task.Status,
            Priority = task.Priority,
            CompleteAt = task.CompleteAt,
            OwnerUserId = task.OwnerUserId,
            OwnerUserName = name,
            CreatedByUserId = task.CreatedByUserId
        };
    }

    private static TaskItineraryResponse MapToResponse(Task_Itinerary task)
    {
        return new TaskItineraryResponse
        {
            Id = task.Id,
            Description = task.Description,
            OpportunityId = task.OpportunityId,
            Timestamp = task.Timestamp,
            OrganizationId = task.OrganizationId,
            Status = task.Status,
            Priority = task.Priority,
            CompleteAt = task.CompleteAt,
            OwnerUserId = task.OwnerUserId,
            CreatedByUserId = task.CreatedByUserId
        };
    }
}
