using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface INotificationRepository
{
    Task<Notification> CreateAsync(Notification notification);
    Task CreateRangeAsync(IEnumerable<Notification> notifications);
    Task<(List<Notification> Items, int TotalCount)> GetByUserAsync(
        int userId, int organizationId, int page, int pageSize, bool? isRead = null);
    Task<int> GetUnreadCountAsync(int userId, int organizationId);
    Task<Notification?> GetByIdAsync(int id);
    Task UpdateAsync(Notification notification);
    Task<bool> ExistsAsync(int userId, int organizationId, Guid prospectId, string type, DateTime notificationDateUtc);
}
