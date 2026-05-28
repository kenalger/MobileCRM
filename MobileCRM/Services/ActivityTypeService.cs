using MobileCRM.DTOs.ActivityTypes;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class ActivityTypeService : IActivityTypeService
{
    private readonly IActivityTypeRepository _repo;

    public ActivityTypeService(IActivityTypeRepository repo)
    {
        _repo = repo;
    }

    public async Task<ActivityTypeResponse?> GetByIdAsync(int id, int organizationId)
    {
        var entity = await _repo.GetByIdAsync(id, organizationId);
        return entity == null ? null : MapToResponse(entity);
    }

    public async Task<List<ActivityTypeResponse>> ListAsync(int organizationId, ListActivityTypeRequest request)
    {
        var items = await _repo.GetAllAsync(organizationId, request.Search, request.Category, request.IsActive);
        return items.Select(MapToResponse).ToList();
    }

    public async Task<List<ActivityTypeResponse>> GetActiveAsync(int organizationId)
    {
        var items = await _repo.GetActiveAsync(organizationId);
        return items.Select(MapToResponse).ToList();
    }

    public async Task<ActivityTypeResponse> CreateAsync(CreateActivityTypeRequest request, int createdBy, int organizationId)
    {
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Activity type name is required.");

        var exists = await _repo.ExistsByNameAsync(name, organizationId);
        if (exists)
            throw new InvalidOperationException($"An activity type named '{name}' already exists.");

        var entity = new ActivityType
        {
            OrganizationId = organizationId,
            Name = name,
            Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            SequenceNo = request.SequenceNo,
            IsSystemDefault = false,
            IsActive = true,
            CreatedBy = createdBy,
            CreatedDate = DateTime.UtcNow,
        };

        await _repo.CreateAsync(entity);
        return MapToResponse(entity);
    }

    public async Task<ActivityTypeResponse?> EditAsync(EditActivityTypeRequest request, int updatedBy, int organizationId)
    {
        var entity = await _repo.GetByIdAsync(request.Id, organizationId);
        if (entity == null) return null;

        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Activity type name is required.");

        var exists = await _repo.ExistsByNameAsync(name, organizationId, excludeId: entity.Id);
        if (exists)
            throw new InvalidOperationException($"An activity type named '{name}' already exists.");

        entity.Name = name;
        entity.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        entity.SequenceNo = request.SequenceNo;
        entity.IsActive = request.IsActive;
        entity.UpdatedBy = updatedBy;

        await _repo.UpdateAsync(entity);
        return MapToResponse(entity);
    }

    public async Task<ActivityTypeResponse?> DisableAsync(int id, int updatedBy, int organizationId)
    {
        var entity = await _repo.GetByIdAsync(id, organizationId);
        if (entity == null) return null;

        entity.IsActive = false;
        entity.UpdatedBy = updatedBy;
        await _repo.UpdateAsync(entity);
        return MapToResponse(entity);
    }

    public async Task<ActivityTypeResponse?> EnableAsync(int id, int updatedBy, int organizationId)
    {
        var entity = await _repo.GetByIdAsync(id, organizationId);
        if (entity == null) return null;

        entity.IsActive = true;
        entity.UpdatedBy = updatedBy;
        await _repo.UpdateAsync(entity);
        return MapToResponse(entity);
    }

    public async Task EnsureSeededAsync(int organizationId, int createdBy)
    {
        await _repo.SeedDefaultsAsync(organizationId, createdBy);
    }

    private static ActivityTypeResponse MapToResponse(ActivityType e)
    {
        return new ActivityTypeResponse
        {
            Id = e.Id,
            OrganizationId = e.OrganizationId,
            Code = e.Code,
            Name = e.Name,
            Category = e.Category,
            Description = e.Description,
            SequenceNo = e.SequenceNo,
            IsSystemDefault = e.IsSystemDefault,
            IsActive = e.IsActive,
            CreatedBy = e.CreatedBy,
            CreatedDate = e.CreatedDate,
            UpdatedBy = e.UpdatedBy,
            UpdatedDate = e.UpdatedDate,
        };
    }
}
