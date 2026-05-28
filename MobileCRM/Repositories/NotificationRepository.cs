using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class NotificationRepository : INotificationRepository
{
    private readonly AppDbContext _context;

    public NotificationRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Notification> CreateAsync(Notification notification)
    {
        _context.Notifications.Add(notification);
        await _context.SaveChangesAsync();
        return notification;
    }

    public async Task CreateRangeAsync(IEnumerable<Notification> notifications)
    {
        _context.Notifications.AddRange(notifications);
        await _context.SaveChangesAsync();
    }

    public async Task<(List<Notification> Items, int TotalCount)> GetByUserAsync(
        int userId, int organizationId, int page, int pageSize, bool? isRead = null)
    {
        var query = _context.Notifications
            .Where(n => n.UserId == userId && n.OrganizationId == organizationId);

        if (isRead.HasValue)
            query = query.Where(n => n.IsRead == isRead.Value);

        var totalCount = await query.CountAsync();

        var ordered = await query
            .Include(n => n.Prospect)
            .OrderByDescending(n => n.CreatedAtUtc)
            .ToListAsync();

        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }

    public async Task<int> GetUnreadCountAsync(int userId, int organizationId)
    {
        return await _context.Notifications
            .CountAsync(n => n.UserId == userId && n.OrganizationId == organizationId && !n.IsRead);
    }

    public async Task<Notification?> GetByIdAsync(int id)
    {
        return await _context.Notifications.FindAsync(id);
    }

    public async Task UpdateAsync(Notification notification)
    {
        _context.Notifications.Update(notification);
        await _context.SaveChangesAsync();
    }

    public async Task<bool> ExistsAsync(
        int userId, int organizationId, Guid prospectId, string type, DateTime notificationDateUtc)
    {
        return await _context.Notifications.AnyAsync(n =>
            n.UserId == userId &&
            n.OrganizationId == organizationId &&
            n.ProspectId == prospectId &&
            n.Type == type &&
            n.NotificationDateUtc == notificationDateUtc);
    }
}
