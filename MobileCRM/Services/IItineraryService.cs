using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Itineraries;

namespace MobileCRM.Services;

public interface IItineraryService
{
    Task<ItineraryResponse?> GetByIdAsync(Guid id, int organizationId, int ownerUserId);
    Task<PagedResponse<ItineraryResponse>> GetPagedAsync(
        int organizationId, int ownerUserId, int page, int pageSize,
        string? search = null, string? status = null);
    Task<ItineraryResponse> CreateAsync(
        CreateItineraryRequest request, int ownerUserId, int organizationId);
    Task<ItineraryResponse?> UpdateAsync(
        Guid id, UpdateItineraryRequest request, int organizationId, int ownerUserId);
    Task<ItineraryResponse?> ChangeStatusAsync(
        Guid id, string status, int organizationId, int ownerUserId);
    Task<bool> DeleteAsync(Guid id, int organizationId, int ownerUserId);
}
