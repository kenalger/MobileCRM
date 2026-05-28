using MobileCRM.DTOs.SalesStages;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class SalesStageService : ISalesStageService
{
    private readonly ISalesStageRepository _repo;

    public SalesStageService(ISalesStageRepository repo)
    {
        _repo = repo;
    }

    public async Task<SalesStageResponse?> GetByIdAsync(int id, int organizationId)
    {
        var stage = await _repo.GetByIdAsync(id, organizationId);
        return stage == null ? null : MapToResponse(stage);
    }

    public async Task<List<SalesStageResponse>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null)
    {
        var stages = await _repo.GetAllAsync(organizationId, search, isActive);
        return stages.Select(MapToResponse).ToList();
    }

    public async Task<SalesStageResponse> CreateAsync(CreateSalesStageRequest request, int organizationId)
    {
        var exists = await _repo.ExistsByNameAsync(request.Name.Trim(), organizationId);
        if (exists)
            throw new InvalidOperationException($"A sales stage named '{request.Name.Trim()}' already exists.");

        // Auto-assign next display order
        var maxOrder = await _repo.GetMaxDisplayOrderAsync(organizationId);

        var stage = new SalesStage
        {
            OrganizationId = organizationId,
            Name = request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            DisplayOrder = maxOrder + 1,
        };

        await _repo.CreateAsync(stage);
        return MapToResponse(stage);
    }

    public async Task<SalesStageResponse?> UpdateAsync(int id, UpdateSalesStageRequest request, int organizationId)
    {
        var stage = await _repo.GetByIdAsync(id, organizationId);
        if (stage == null) return null;

        var exists = await _repo.ExistsByNameAsync(request.Name.Trim(), organizationId, excludeId: id);
        if (exists)
            throw new InvalidOperationException($"A sales stage named '{request.Name.Trim()}' already exists.");

        stage.Name = request.Name.Trim();
        stage.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        stage.DisplayOrder = request.DisplayOrder;
        stage.IsActive = request.IsActive;

        await _repo.UpdateAsync(stage);
        return MapToResponse(stage);
    }

    public async Task<List<SalesStageResponse>> ReorderAsync(List<int> stageIds, int organizationId)
    {
        var allStages = await _repo.GetAllAsync(organizationId);

        // Build a lookup of existing stages
        var lookup = allStages.ToDictionary(s => s.Id);

        // Validate all IDs belong to this org
        foreach (var id in stageIds)
        {
            if (!lookup.ContainsKey(id))
                throw new InvalidOperationException($"Sales stage with ID {id} not found.");
        }

        // Update display order based on position in the list
        var toUpdate = new List<SalesStage>();
        for (var i = 0; i < stageIds.Count; i++)
        {
            var stage = lookup[stageIds[i]];
            if (stage.DisplayOrder != i)
            {
                stage.DisplayOrder = i;
                toUpdate.Add(stage);
            }
        }

        if (toUpdate.Count > 0)
        {
            await _repo.UpdateManyAsync(toUpdate);
        }

        // Return fresh list in new order
        var updated = await _repo.GetAllAsync(organizationId);
        return updated.Select(MapToResponse).ToList();
    }

    public async Task<bool> DeleteAsync(int id, int organizationId)
    {
        var stage = await _repo.GetByIdAsync(id, organizationId);
        if (stage == null) return false;

        await _repo.DeleteAsync(stage);

        // Re-sequence remaining stages so there are no gaps
        var remaining = await _repo.GetAllAsync(organizationId);
        var toUpdate = new List<SalesStage>();
        for (var i = 0; i < remaining.Count; i++)
        {
            if (remaining[i].DisplayOrder != i)
            {
                remaining[i].DisplayOrder = i;
                toUpdate.Add(remaining[i]);
            }
        }

        if (toUpdate.Count > 0)
        {
            await _repo.UpdateManyAsync(toUpdate);
        }

        return true;
    }

    private static SalesStageResponse MapToResponse(SalesStage stage)
    {
        return new SalesStageResponse
        {
            Id = stage.Id,
            OrganizationId = stage.OrganizationId,
            Name = stage.Name,
            Description = stage.Description,
            DisplayOrder = stage.DisplayOrder,
            IsActive = stage.IsActive,
            CreatedAtUtc = stage.CreatedAtUtc,
            UpdatedAtUtc = stage.UpdatedAtUtc,
        };
    }
}
