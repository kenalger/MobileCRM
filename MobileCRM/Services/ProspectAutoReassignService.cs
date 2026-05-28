using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Services;

/// <summary>
/// Background service that periodically checks for open prospects whose
/// expected close date has passed. These prospects are automatically
/// reassigned to the organization member with the highest number of won deals.
/// </summary>
public class ProspectAutoReassignService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly ILogger<ProspectAutoReassignService> _logger;

    public ProspectAutoReassignService(
        IServiceProvider serviceProvider,
        IConfiguration configuration,
        ILogger<ProspectAutoReassignService> logger)
    {
        _serviceProvider = serviceProvider;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = _configuration.GetValue("ProspectAutoReassign:Enabled", true);
        if (!enabled)
        {
            _logger.LogInformation("Prospect auto-reassign service is disabled.");
            return;
        }

        var intervalMinutes = _configuration.GetValue("ProspectAutoReassign:IntervalMinutes", 60);
        _logger.LogInformation(
            "Prospect auto-reassign service started. Running every {Interval} minutes.",
            intervalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessOverdueProspectsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during prospect auto-reassignment.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(intervalMinutes), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ProcessOverdueProspectsAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var pushService = scope.ServiceProvider.GetRequiredService<IOneSignalPushService>();

        var now = DateTime.UtcNow;

        // Find all open prospects whose expected close date has passed
        var overdueProspects = await context.Opportunities
            .Where(o => o.Status == "Open"
                        && o.ExpectedCloseDateUtc != null
                        && o.ExpectedCloseDateUtc <= now)
            .ToListAsync();

        if (overdueProspects.Count == 0) return;

        _logger.LogInformation("Found {Count} overdue prospects to auto-reassign.", overdueProspects.Count);

        // Group by organization so we compute the top seller per org once
        var grouped = overdueProspects.GroupBy(o => o.OrganizationId);

        foreach (var orgGroup in grouped)
        {
            var orgId = orgGroup.Key;

            // Find the member with the highest number of won opportunities in this org
            var topSeller = await context.Opportunities
                .Where(o => o.OrganizationId == orgId && o.Status == "Won")
                .GroupBy(o => o.OwnerUserId)
                .Select(g => new { UserId = g.Key, WinCount = g.Count() })
                .OrderByDescending(x => x.WinCount)
                .FirstOrDefaultAsync();

            if (topSeller == null)
            {
                _logger.LogWarning(
                    "Org {OrgId}: no members with won deals — skipping auto-reassignment for {Count} prospects.",
                    orgId, orgGroup.Count());
                continue;
            }

            // Verify the top seller is still an active, non-disabled member
            // of the organization. A disabled user's account is hidden
            // org-wide, so reassigning prospects to them would violate the
            // disabled-account spec.
            var isActiveMember = await context.OrganizationMembers
                .AnyAsync(m => m.UserId == topSeller.UserId
                    && m.OrganizationId == orgId
                    && !m.User.IsDisabled);

            if (!isActiveMember)
            {
                _logger.LogWarning(
                    "Org {OrgId}: top seller (UserId {UserId}) is no longer an active member — skipping.",
                    orgId, topSeller.UserId);
                continue;
            }

            var pushMessages = new List<OneSignalMessage>();

            foreach (var prospect in orgGroup)
            {
                // Skip if already owned by the top seller
                if (prospect.OwnerUserId == topSeller.UserId)
                    continue;

                var previousOwnerId = prospect.OwnerUserId;

                // Log reassignment history
                context.ProspectReassignmentHistories.Add(new ProspectReassignmentHistory
                {
                    OpportunityId = prospect.Id,
                    OrganizationId = orgId,
                    FromUserId = previousOwnerId,
                    ToUserId = topSeller.UserId,
                    ReassignedByUserId = topSeller.UserId, // system action — attributed to recipient
                    Reason = "Auto-reassigned: expected close date passed without resolution"
                });

                // Create notification for the new owner
                context.Set<Notification>().Add(new Notification
                {
                    UserId = topSeller.UserId,
                    OrganizationId = orgId,
                    ProspectId = prospect.Id,
                    Type = "AutoReassign",
                    Message = $"\"{prospect.Name}\" was automatically reassigned to you because it passed its expected close date.",
                    NotificationDateUtc = now.Date
                });

                // Create notification for the previous owner
                context.Set<Notification>().Add(new Notification
                {
                    UserId = previousOwnerId,
                    OrganizationId = orgId,
                    ProspectId = prospect.Id,
                    Type = "AutoReassign",
                    Message = $"\"{prospect.Name}\" was automatically reassigned because it passed its expected close date.",
                    NotificationDateUtc = now.Date
                });

                // Queue push notifications
                pushMessages.Add(new OneSignalMessage
                {
                    ExternalUserId = topSeller.UserId.ToString(),
                    Title = "Prospect Reassigned to You",
                    Body = $"\"{prospect.Name}\" was auto-reassigned to you (top sales performer).",
                    Data = new Dictionary<string, string>
                    {
                        ["type"] = "auto_reassign",
                        ["prospectId"] = prospect.Id.ToString()
                    }
                });

                pushMessages.Add(new OneSignalMessage
                {
                    ExternalUserId = previousOwnerId.ToString(),
                    Title = "Prospect Reassigned",
                    Body = $"\"{prospect.Name}\" was auto-reassigned because it passed its expected close date.",
                    Data = new Dictionary<string, string>
                    {
                        ["type"] = "auto_reassign",
                        ["prospectId"] = prospect.Id.ToString()
                    }
                });

                // Reassign the prospect
                prospect.OwnerUserId = topSeller.UserId;
                prospect.UpdatedAtUtc = now;

                _logger.LogInformation(
                    "Auto-reassigned prospect {ProspectId} ({Name}) from user {From} to top seller {To} (wins: {Wins}) in org {Org}.",
                    prospect.Id, prospect.Name, previousOwnerId, topSeller.UserId, topSeller.WinCount, orgId);
            }

            await context.SaveChangesAsync();

            // Send push notifications (fire-and-forget, non-critical)
            if (pushMessages.Count > 0)
            {
                try
                {
                    await pushService.SendAsync(pushMessages);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send push notifications for auto-reassignment in org {OrgId}.", orgId);
                }
            }
        }
    }
}
