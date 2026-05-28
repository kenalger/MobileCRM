using MobileCRM.DTOs.SalesStages;

namespace MobileCRM.Services;

public interface ISalesStageService
{
    Task<SalesStageResponse?> GetByIdAsync(int id, int organizationId);
    Task<List<SalesStageResponse>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null);
    Task<SalesStageResponse> CreateAsync(CreateSalesStageRequest request, int organizationId);
    Task<SalesStageResponse?> UpdateAsync(int id, UpdateSalesStageRequest request, int organizationId);
    Task<List<SalesStageResponse>> ReorderAsync(List<int> stageIds, int organizationId);
    Task<bool> DeleteAsync(int id, int organizationId);
}
