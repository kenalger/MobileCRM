using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Meta;
using MobileCRM.Filters;
using MobileCRM.Services.Meta;

namespace MobileCRM.Controllers;

/// <summary>
/// Org-facing Meta (Facebook Page) management + read-only conversation inbox.
/// Credential writes are admin-only. The inbound webhook lives separately on
/// <see cref="MetaWebhookController"/>. See Skills/meta.md §5.
/// </summary>
[ApiController]
[Route("api/meta")]
[Authorize]
[RequireOrganization]
public class MetaController : ControllerBase
{
    private readonly IMetaService _service;

    public MetaController(IMetaService service)
    {
        _service = service;
    }

    [HttpGet("page-connection")]
    public async Task<IActionResult> GetConnection(CancellationToken ct)
    {
        var conn = await _service.GetConnectionAsync(GetOrgId(), CallbackUrl(), ct);
        return conn == null ? NotFound(new { message = "No Facebook Page is connected." }) : Ok(conn);
    }

    [HttpPost("page-connection")]
    [RequireAdmin]
    public async Task<IActionResult> ConnectPage([FromBody] ConnectPageRequest request, CancellationToken ct)
    {
        try
        {
            var res = await _service.ConnectPageAsync(GetOrgId(), GetUserId(), request, CallbackUrl(), ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { message = ex.Message });
        }
    }

    // POST (not PUT/DELETE) by convention — these controllers expose GET + POST only.
    [HttpPost("page-connection/update")]
    [RequireAdmin]
    public async Task<IActionResult> UpdateConnection([FromBody] UpdatePageConnectionRequest request, CancellationToken ct)
    {
        try
        {
            var res = await _service.UpdateConnectionAsync(GetOrgId(), request, CallbackUrl(), ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [HttpPost("page-connection/disconnect")]
    [RequireAdmin]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        try
        {
            await _service.DisconnectAsync(GetOrgId(), ct);
            return Ok(new { message = "Disconnected." });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    // Pull the Page's Messenger conversations from the Graph API and mirror
    // inbound messages into the CRM. Used while the inbound webhook isn't
    // delivering yet (pre-App-Review). POST (not PUT) by house convention.
    [HttpPost("page-connection/sync")]
    [RequireAdmin]
    public async Task<IActionResult> Sync(CancellationToken ct)
    {
        try
        {
            return Ok(await _service.SyncConversationsAsync(GetOrgId(), ct));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet("conversations")]
    public async Task<IActionResult> ListConversations([FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Ok(await _service.ListConversationsAsync(GetOrgId(), page, pageSize, ct));

    [HttpGet("conversations/{id:guid}/messages")]
    public async Task<IActionResult> GetMessages(Guid id, [FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken ct = default)
    {
        try
        {
            return Ok(await _service.GetMessagesAsync(GetOrgId(), id, page, pageSize, ct));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>The public URL Meta should POST webhook events to.</summary>
    private string CallbackUrl() => $"{Request.Scheme}://{Request.Host}/api/meta/webhook";

    private int GetUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0";
        return int.TryParse(raw, out var id) ? id : 0;
    }

    private int GetOrgId()
    {
        var raw = User.FindFirst("OrganizationId")?.Value ?? "0";
        return int.TryParse(raw, out var id) ? id : 0;
    }
}
