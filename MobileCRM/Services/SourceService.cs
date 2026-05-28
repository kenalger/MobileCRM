using MobileCRM.DTOs.Sources;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class SourceService : ISourceService
{
    private readonly ISourceRepository _sourceRepo;

    public SourceService(ISourceRepository sourceRepo)
    {
        _sourceRepo = sourceRepo;
    }

    public async Task<SourceResponse?> GetByIdAsync(int id, int organizationId)
    {
        var source = await _sourceRepo.GetByIdAsync(id, organizationId);
        return source == null ? null : MapToResponse(source);
    }

    public async Task<List<SourceResponse>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null)
    {
        var sources = await _sourceRepo.GetAllAsync(organizationId, search, isActive);
        return sources.Select(MapToResponse).ToList();
    }

    public async Task<SourceResponse> CreateAsync(CreateSourceRequest request, int organizationId)
    {
        var exists = await _sourceRepo.ExistsByNameAsync(request.Name.Trim(), organizationId);
        if (exists)
            throw new InvalidOperationException($"A source named '{request.Name.Trim()}' already exists.");

        var source = new Source
        {
            OrganizationId = organizationId,
            Name = request.Name.Trim(),
        };

        await _sourceRepo.CreateAsync(source);
        return MapToResponse(source);
    }

    public async Task<SourceResponse?> UpdateAsync(int id, UpdateSourceRequest request, int organizationId)
    {
        var source = await _sourceRepo.GetByIdAsync(id, organizationId);
        if (source == null) return null;

        var exists = await _sourceRepo.ExistsByNameAsync(request.Name.Trim(), organizationId, excludeId: id);
        if (exists)
            throw new InvalidOperationException($"A source named '{request.Name.Trim()}' already exists.");

        source.Name = request.Name.Trim();
        source.IsActive = request.IsActive;

        await _sourceRepo.UpdateAsync(source);
        return MapToResponse(source);
    }

    public async Task<bool> DeleteAsync(int id, int organizationId)
    {
        var source = await _sourceRepo.GetByIdAsync(id, organizationId);
        if (source == null) return false;

        await _sourceRepo.DeleteAsync(source);
        return true;
    }

    private static SourceResponse MapToResponse(Source source)
    {
        return new SourceResponse
        {
            Id = source.Id,
            OrganizationId = source.OrganizationId,
            Name = source.Name,
            IsActive = source.IsActive,
            CreatedAtUtc = source.CreatedAtUtc,
            UpdatedAtUtc = source.UpdatedAtUtc,
        };
    }
}
