using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Notifications;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class NotificationService : INotificationService
{
    private readonly INotificationRepository _notificationRepo;
    private readonly AppDbContext _context;
    private readonly IExpoPushService _pushService;
    private readonly IDevicePushTokenRepository _tokenRepo;

    public NotificationService(
        INotificationRepository notificationRepo,
        AppDbContext context,
        IExpoPushService pushService,
        IDevicePushTokenRepository tokenRepo)
    {
        _notificationRepo = notificationRepo;
        _context = context;
        _pushService = pushService;
        _tokenRepo = tokenRepo;
    }

    public async Task<PagedResponse<NotificationResponse>> GetByUserAsync(
        int userId, int organizationId, int page, int pageSize, bool? isRead = null)
    {
        var (items, totalCount) = await _notificationRepo.GetByUserAsync(
            userId, organizationId, page, pageSize, isRead);

        return new PagedResponse<NotificationResponse>
        {
            Items = items.Select(MapToResponse).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
        };
    }

    public async Task<UnreadCountResponse> GetUnreadCountAsync(int userId, int organizationId)
    {
        var count = await _notificationRepo.GetUnreadCountAsync(userId, organizationId);
        return new UnreadCountResponse { Count = count };
    }

    public async Task<NotificationResponse?> MarkAsReadAsync(int notificationId, int userId, int organizationId)
    {
        var notification = await _notificationRepo.GetByIdAsync(notificationId);
        if (notification == null || notification.UserId != userId || notification.OrganizationId != organizationId)
            return null;

        notification.IsRead = true;
        await _notificationRepo.UpdateAsync(notification);
        return MapToResponse(notification);
    }

    public async Task MarkAllAsReadAsync(int userId, int organizationId)
    {
        var unread = await _context.Notifications
            .Where(n => n.UserId == userId && n.OrganizationId == organizationId && !n.IsRead)
            .ToListAsync();

        foreach (var n in unread)
            n.IsRead = true;

        await _context.SaveChangesAsync();
    }

    public async Task GenerateNotificationsAsync(int userId, int organizationId)
    {
        var today = DateTime.UtcNow.Date;
        var newNotifications = new List<Notification>();

        // Get all prospects owned by this user that are not Won or Lost
        var activeProspects = await _context.Opportunities
            .Where(o => o.OrganizationId == organizationId
                     && o.OwnerUserId == userId
                     && o.Status != "Won"
                     && o.Status != "Lost")
            .ToListAsync();

        foreach (var prospect in activeProspects)
        {
            // ── PendingProspect notification ──
            var pendingExists = await _notificationRepo.ExistsAsync(
                userId, organizationId, prospect.Id, "PendingProspect", today);

            if (!pendingExists)
            {
                newNotifications.Add(new Notification
                {
                    UserId = userId,
                    OrganizationId = organizationId,
                    ProspectId = prospect.Id,
                    Type = "PendingProspect",
                    Message = $"\"{prospect.Name}\" is still {prospect.Status}. Take action to move it forward.",
                    IsRead = false,
                    CreatedAtUtc = DateTime.UtcNow,
                    NotificationDateUtc = today,
                });
            }

            // ── NoActivity notification ──
            var activityExists = await _notificationRepo.ExistsAsync(
                userId, organizationId, prospect.Id, "NoActivity", today);

            if (!activityExists)
            {
                // Mirror the deal timeline's read-time union: the contact's
                // pre-deal activities count as activity on this deal, so a deal
                // whose contact was already worked is not nagged as untouched.
                var hasActivityToday = await _context.Activities
                    .AnyAsync(a => (a.OpportunityId == prospect.Id
                                    || (prospect.PersonId != null
                                        && a.OpportunityId == null
                                        && a.PersonId == prospect.PersonId))
                                && a.Timestamp.Date == today);

                var totalActivities = await _context.Activities
                    .CountAsync(a => a.OpportunityId == prospect.Id
                                  || (prospect.PersonId != null
                                      && a.OpportunityId == null
                                      && a.PersonId == prospect.PersonId));

                if (!hasActivityToday || totalActivities == 0)
                {
                    var message = totalActivities == 0
                        ? $"\"{prospect.Name}\" has no activities yet. Log your first activity."
                        : $"\"{prospect.Name}\" has no activity logged today. Keep the momentum going.";

                    newNotifications.Add(new Notification
                    {
                        UserId = userId,
                        OrganizationId = organizationId,
                        ProspectId = prospect.Id,
                        Type = "NoActivity",
                        Message = message,
                        IsRead = false,
                        CreatedAtUtc = DateTime.UtcNow,
                        NotificationDateUtc = today,
                    });
                }
            }
        }

        if (newNotifications.Count > 0)
        {
            await _notificationRepo.CreateRangeAsync(newNotifications);

            // Send push notifications to all registered devices for this user
            await SendPushNotificationsAsync(userId, newNotifications);
        }
    }

    private async Task SendPushNotificationsAsync(int userId, List<Notification> notifications)
    {
        // Look up every device this user has registered (a user may have phone + tablet).
        var tokens = await _tokenRepo.GetByUserAsync(userId);
        if (tokens.Count == 0) return; // user has no registered device — nothing to send

        // Build a single payload (per-device fan-out happens below).
        string title;
        string body;
        Dictionary<string, string> data;

        if (notifications.Count == 1)
        {
            var n = notifications[0];
            title = n.Type == "PendingProspect" ? "Pending Prospect" : "No Activity";
            body = n.Message;
            data = new Dictionary<string, string>
            {
                ["notificationId"] = n.Id.ToString(),
                ["prospectId"] = n.ProspectId?.ToString() ?? "",
                ["type"] = n.Type,
            };
        }
        else
        {
            var pendingCount = notifications.Count(n => n.Type == "PendingProspect");
            var noActivityCount = notifications.Count(n => n.Type == "NoActivity");

            var parts = new List<string>();
            if (pendingCount > 0) parts.Add($"{pendingCount} pending prospect{(pendingCount > 1 ? "s" : "")}");
            if (noActivityCount > 0) parts.Add($"{noActivityCount} prospect{(noActivityCount > 1 ? "s" : "")} with no activity");

            title = "CRM Notifications";
            body = $"You have {string.Join(" and ", parts)} that need attention.";
            data = new Dictionary<string, string>
            {
                ["type"] = "summary",
                ["count"] = notifications.Count.ToString(),
            };
        }

        // Expo's push API takes per-device messages (the `to` field is the token).
        // Sent in a single batched request.
        var pushMessages = tokens.Select(t => new ExpoPushMessage
        {
            To = t.Token,
            Title = title,
            Body = body,
            Data = data,
        });

        await _pushService.SendAsync(pushMessages);
    }

    private static NotificationResponse MapToResponse(Notification n) => new()
    {
        Id = n.Id,
        UserId = n.UserId,
        ProspectId = n.ProspectId,
        ProspectName = n.Prospect?.Name,
        Type = n.Type,
        Message = n.Message,
        IsRead = n.IsRead,
        CreatedAtUtc = n.CreatedAtUtc,
    };
}
