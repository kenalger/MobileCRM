using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Notifications;

namespace MobileCRM.Services;

public interface INotificationService
{
    Task<PagedResponse<NotificationResponse>> GetByUserAsync(
        int userId, int organizationId, int page, int pageSize, bool? isRead = null);
    Task<UnreadCountResponse> GetUnreadCountAsync(int userId, int organizationId);
    Task<NotificationResponse?> MarkAsReadAsync(int notificationId, int userId, int organizationId);
    Task MarkAllAsReadAsync(int userId, int organizationId);

    /// <summary>
    /// Generates notifications for the given user's prospects.
    /// Called on login or via a daily-check endpoint.
    /// - PendingProspect: status is not Won or Lost
    /// - NoActivity: no activities logged today (or ever)
    /// Skips duplicates for the same condition on the same day.
    /// Also sends push notifications to registered devices.
    /// </summary>
    Task GenerateNotificationsAsync(int userId, int organizationId);
}
