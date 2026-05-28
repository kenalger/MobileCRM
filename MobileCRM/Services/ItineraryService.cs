using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Itineraries;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class ItineraryService : IItineraryService
{
    private readonly IItineraryRepository _itineraryRepo;

    public ItineraryService(IItineraryRepository itineraryRepo)
    {
        _itineraryRepo = itineraryRepo;
    }

    public async Task<ItineraryResponse?> GetByIdAsync(Guid id, int organizationId, int ownerUserId)
    {
        var itinerary = await _itineraryRepo.GetByIdAsync(id, organizationId, ownerUserId);
        return itinerary == null ? null : MapToResponse(itinerary);
    }

    public async Task<PagedResponse<ItineraryResponse>> GetPagedAsync(
        int organizationId, int ownerUserId, int page, int pageSize,
        string? search = null, string? status = null)
    {
        var (items, totalCount) = await _itineraryRepo.GetPagedAsync(
            organizationId, ownerUserId, page, pageSize, search, status);

        return new PagedResponse<ItineraryResponse>
        {
            Items = items.Select(MapToResponse).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount
        };
    }

    public async Task<ItineraryResponse> CreateAsync(
        CreateItineraryRequest request, int ownerUserId, int organizationId)
    {
        var itinerary = new Itinerary
        {
            Id = Guid.NewGuid(),
            Title = request.Title,
            Description = request.Description,
            CreatedDate = DateTime.UtcNow,
            OwnerUserId = ownerUserId,
            Status = "Planned",
            OpportunityId = request.OpportunityId,
            OrganizationId = organizationId
        };

        await _itineraryRepo.CreateAsync(itinerary);
        return MapToResponse(itinerary);
    }

    public async Task<ItineraryResponse?> UpdateAsync(
        Guid id, UpdateItineraryRequest request, int organizationId, int ownerUserId)
    {
        var itinerary = await _itineraryRepo.GetByIdAsync(id, organizationId, ownerUserId);
        if (itinerary == null) return null;

        itinerary.Title = request.Title;
        itinerary.Description = request.Description;
        itinerary.Status = request.Status;
        itinerary.OpportunityId = request.OpportunityId;

        await _itineraryRepo.UpdateAsync(itinerary);
        return MapToResponse(itinerary);
    }

    public async Task<ItineraryResponse?> ChangeStatusAsync(
        Guid id, string status, int organizationId, int ownerUserId)
    {
        var itinerary = await _itineraryRepo.GetByIdAsync(id, organizationId, ownerUserId);
        if (itinerary == null) return null;

        itinerary.Status = status;
        await _itineraryRepo.UpdateAsync(itinerary);
        return MapToResponse(itinerary);
    }

    public async Task<bool> DeleteAsync(Guid id, int organizationId, int ownerUserId)
    {
        var itinerary = await _itineraryRepo.GetByIdAsync(id, organizationId, ownerUserId);
        if (itinerary == null) return false;

        await _itineraryRepo.DeleteAsync(itinerary);
        return true;
    }

    private static ItineraryResponse MapToResponse(Itinerary itinerary)
    {
        return new ItineraryResponse
        {
            Id = itinerary.Id,
            Title = itinerary.Title,
            Description = itinerary.Description,
            CreatedDate = itinerary.CreatedDate,
            OwnerUserId = itinerary.OwnerUserId,
            Status = itinerary.Status,
            OpportunityId = itinerary.OpportunityId,
            OrganizationId = itinerary.OrganizationId
        };
    }
}
