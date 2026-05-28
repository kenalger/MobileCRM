using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IActivityTypeRepository
{
    Task<ActivityType?> GetByIdAsync(int id, int organizationId);
    Task<ActivityType?> GetByNameAsync(string name, int organizationId);
    Task<List<ActivityType>> GetAllAsync(int organizationId, string? search = null, string? category = null, bool? isActive = null);
    Task<List<ActivityType>> GetActiveAsync(int organizationId);
    Task<bool> ExistsByNameAsync(string name, int organizationId, int? excludeId = null);
    Task<ActivityType> CreateAsync(ActivityType activityType);
    Task<ActivityType> UpdateAsync(ActivityType activityType);
    Task<bool> AnyForOrganizationAsync(int organizationId);
    Task SeedDefaultsAsync(int organizationId, int createdBy);
}
