using MobileCRM.DTOs.ActivityTypes;

namespace MobileCRM.Services;

public interface IActivityTypeService
{
    Task<ActivityTypeResponse?> GetByIdAsync(int id, int organizationId);
    Task<List<ActivityTypeResponse>> ListAsync(int organizationId, ListActivityTypeRequest request);
    Task<List<ActivityTypeResponse>> GetActiveAsync(int organizationId);
    Task<ActivityTypeResponse> CreateAsync(CreateActivityTypeRequest request, int createdBy, int organizationId);
    Task<ActivityTypeResponse?> EditAsync(EditActivityTypeRequest request, int updatedBy, int organizationId);
    Task<ActivityTypeResponse?> DisableAsync(int id, int updatedBy, int organizationId);
    Task<ActivityTypeResponse?> EnableAsync(int id, int updatedBy, int organizationId);
    Task EnsureSeededAsync(int organizationId, int createdBy);
}
