using MobileCRM.DTOs.ActivityKpis;

namespace MobileCRM.Services;

public interface IActivityKpiService
{
    Task<ActivityKpiResponse> CreateAsync(CreateActivityKpiRequest request, int assignedByUserId, int organizationId);
    Task<ActivityKpiResponse?> UpdateAsync(int id, UpdateActivityKpiRequest request, int organizationId);
    Task<ActivityKpiResponse?> GetByIdAsync(int id, int organizationId);
    Task<List<ActivityKpiResponse>> GetAllAsync(int organizationId, int? salesUserId = null, bool includeDisabled = false);
    Task<List<ActivityKpiResponse>> GetMineAsync(int salesUserId, int organizationId);
    Task<KpiReportResponse> GetReportAsync(int organizationId, int? salesUserId, DateTime? from, DateTime? to);
    Task<ContactActivityReportResponse> GetContactActivityReportAsync(int organizationId, DateTime? from, DateTime? to);
}
