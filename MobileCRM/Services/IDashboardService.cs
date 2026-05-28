using MobileCRM.DTOs.Dashboard;

namespace MobileCRM.Services;

public interface IDashboardService
{
    Task<DashboardSummaryResponse> GetSummaryAsync(int organizationId, int userId);
    Task<List<ActivityItemResponse>> GetRecentActivityAsync(int organizationId, int userId, int limit);
    Task<MyDataResponse> GetMyDataAsync(int organizationId, int userId);
    Task<InsightsResponse> GetInsightsAsync(int organizationId, DateTime? startDate = null, DateTime? endDate = null);
    /// <summary>
    /// Compact payload powering the Admin/Supervisor dashboard landing tile row
    /// + embedded top-10 leaderboard.
    /// </summary>
    Task<AdminLandingResponse> GetAdminLandingAsync(int organizationId);
    Task<MemberPerformanceResponse?> GetMemberPerformanceAsync(int organizationId, int userId, DateTime? startDate = null, DateTime? endDate = null);
    /// <summary>
    /// Returns two "needs attention" deal lists for the current user:
    /// (a) deals with zero activities ever, and (b) Open deals with no
    /// activity movement in the last <paramref name="staleDays"/> days.
    /// </summary>
    Task<StaleDealsResponse> GetStaleDealsAsync(int organizationId, int userId, int staleDays = 3);
}
