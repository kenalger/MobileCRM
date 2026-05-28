using MobileCRM.DTOs.Sources;

namespace MobileCRM.Services;

public interface ISourceService
{
    Task<SourceResponse?> GetByIdAsync(int id, int organizationId);
    Task<List<SourceResponse>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null);
    Task<SourceResponse> CreateAsync(CreateSourceRequest request, int organizationId);
    Task<SourceResponse?> UpdateAsync(int id, UpdateSourceRequest request, int organizationId);
    Task<bool> DeleteAsync(int id, int organizationId);
}
