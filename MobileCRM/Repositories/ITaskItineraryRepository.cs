using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface ITaskItineraryRepository
{
    Task<Task_Itinerary?> GetByIdAsync(int id, int organizationId);
    Task<Task_Itinerary?> GetByIdForUserAsync(int id, int userId);
    Task<(List<Task_Itinerary> Items, int TotalCount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        int? ownerUserId = null,
        string? status = null);
    Task<(List<Task_Itinerary> Items, int TotalCount)> GetPagedByUserInvolvementAsync(
        int userId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null);
    Task<Task_Itinerary> CreateAsync(Task_Itinerary task);
    Task<Task_Itinerary> UpdateAsync(Task_Itinerary task);
    Task DeleteAsync(Task_Itinerary task);
    Task<string> GetOwnerNameAsync(int userId);
    Task<Dictionary<int, string>> GetOwnerNamesAsync(IEnumerable<int> userIds);
}
