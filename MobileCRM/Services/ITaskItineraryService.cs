using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.TaskItineraries;

namespace MobileCRM.Services;

public interface ITaskItineraryService
{
    Task<TaskItineraryResponse?> GetByIdAsync(int id, int organizationId);
    Task<TaskItineraryResponse?> GetByIdForUserAsync(int id, int userId);
    Task<PagedResponse<TaskItineraryResponse>> GetPagedAsync(
        int organizationId, int page, int pageSize,
        string? search, int? ownerUserId = null, string? status = null);
    Task<PagedResponse<TaskItineraryResponse>> GetPagedByUserInvolvementAsync(
        int userId, int page, int pageSize,
        string? search, string? status = null);
    Task<TaskItineraryResponse> CreateAsync(
        CreateTaskItineraryRequest request, int ownerUserId, int organizationId);
    Task<TaskItineraryResponse> CreateAsync(
        CreateTaskItineraryRequest request, int ownerUserId, int createdByUserId, int organizationId);
    Task<TaskItineraryResponse?> UpdateForUserAsync(
        int id, UpdateTaskItineraryRequest request, int userId);
    Task<TaskItineraryResponse?> UpdateAsync(
        int id, UpdateTaskItineraryRequest request, int organizationId);
    Task<TaskItineraryResponse?> ChangeStatusForUserAsync(
        int id, string status, int userId);
    Task<TaskItineraryResponse?> ChangeStatusAsync(
        int id, string status, int organizationId);
    Task<bool> DeleteForUserAsync(int id, int userId);
    Task<bool> DeleteAsync(int id, int organizationId);
    Task<TaskItineraryResponse?> ReassignForUserAsync(int id, int newOwnerUserId, int userId);
}
