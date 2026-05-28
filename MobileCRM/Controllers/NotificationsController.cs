using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.Filters;
using MobileCRM.Services;

namespace MobileCRM.Controllers;

[ApiController]
[Route("api/notifications")]
[Authorize]
[RequireOrganization]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;
    private readonly ICurrentUser _currentUser;

    public NotificationsController(INotificationService notificationService, ICurrentUser currentUser)
    {
        _notificationService = notificationService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] bool? isRead = null)
    {
        if (page < 1) page = 1;
        if (pageSize < 1 || pageSize > 100) pageSize = 20;

        var result = await _notificationService.GetByUserAsync(
            GetUserId(), GetOrgId(), page, pageSize, isRead);
        return Ok(result);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount()
    {
        var result = await _notificationService.GetUnreadCountAsync(GetUserId(), GetOrgId());
        return Ok(result);
    }

    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkAsRead(int id)
    {
        var result = await _notificationService.MarkAsReadAsync(id, GetUserId(), GetOrgId());
        if (result == null) return NotFound();
        return Ok(result);
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllAsRead()
    {
        await _notificationService.MarkAllAsReadAsync(GetUserId(), GetOrgId());
        return NoContent();
    }

    /// <summary>
    /// Triggers notification generation for the current user.
    /// Call this on login or as a daily check.
    /// </summary>
    [HttpPost("generate")]
    public async Task<IActionResult> Generate()
    {
        await _notificationService.GenerateNotificationsAsync(GetUserId(), GetOrgId());
        var count = await _notificationService.GetUnreadCountAsync(GetUserId(), GetOrgId());
        return Ok(count);
    }

    private int GetUserId() => _currentUser.UserId;
    private int GetOrgId() => _currentUser.OrganizationId;
}
