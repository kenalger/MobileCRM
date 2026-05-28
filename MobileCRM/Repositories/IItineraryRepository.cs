using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IItineraryRepository
{
    Task<Itinerary?> GetByIdAsync(Guid id, int organizationId, int ownerUserId);
    Task<(List<Itinerary> Items, int TotalCount)> GetPagedAsync(
        int organizationId,
        int ownerUserId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null);
    Task<Itinerary> CreateAsync(Itinerary itinerary);
    Task<Itinerary> UpdateAsync(Itinerary itinerary);
    Task DeleteAsync(Itinerary itinerary);
}
