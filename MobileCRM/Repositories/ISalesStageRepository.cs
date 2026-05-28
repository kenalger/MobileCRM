using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface ISalesStageRepository
{
    Task<SalesStage?> GetByIdAsync(int id, int organizationId);
    Task<List<SalesStage>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null);
    Task<bool> ExistsByNameAsync(string name, int organizationId, int? excludeId = null);
    Task<int> GetMaxDisplayOrderAsync(int organizationId);
    Task<SalesStage> CreateAsync(SalesStage salesStage);
    Task<SalesStage> UpdateAsync(SalesStage salesStage);
    Task UpdateManyAsync(List<SalesStage> stages);
    Task DeleteAsync(SalesStage salesStage);
}
