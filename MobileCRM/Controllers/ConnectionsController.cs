using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Connections;
using MobileCRM.DTOs.Inventory;
using MobileCRM.Filters;
using MobileCRM.Services.Connections;
using MobileCRM.Services.Inventory;

namespace MobileCRM.Controllers;

/// <summary>
/// Cross-project organization connections. Routes split by trust model:
///
/// * **/api/connections/...** — JWT-protected, admin-only. The local user
///   manages their org's pairings.
/// * **POST /api/connections/confirm** — anonymous server-to-server entry
///   point for the originating side. Authentication is the verification code
///   in the body (one-time, hashed at rest).
/// * **POST /api/connections/ingest, /revoke-remote, /rotate-remote** —
///   anonymous to <see cref="AuthorizeAttribute"/> but authenticated by the
///   <see cref="ConnectionKeyAuthAttribute"/> via <c>X-Connection-Key</c>.
/// </summary>
[ApiController]
[Route("api/connections")]
public class ConnectionsController : ControllerBase
{
    private readonly IConnectionService _service;
    private readonly IInventoryService _inventory;

    public ConnectionsController(IConnectionService service, IInventoryService inventory)
    {
        _service = service;
        _inventory = inventory;
    }

    // ───────── outbound (admin) endpoints ─────────

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var orgId = GetOrgId();
        return Ok(await _service.ListAsync(orgId, ct));
    }

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateConnectionRequest request, CancellationToken ct)
    {
        try
        {
            var res = await _service.CreateAsync(GetUserId(), GetOrgId(), request, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpPost("accept")]
    public async Task<IActionResult> Accept([FromBody] AcceptConnectionRequest request, CancellationToken ct)
    {
        try
        {
            var res = await _service.AcceptAsync(GetUserId(), GetOrgId(), request, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpPost("{connectionId:int}/revoke")]
    public async Task<IActionResult> Revoke(int connectionId, [FromBody] RevokeConnectionRequest? request, CancellationToken ct)
    {
        try
        {
            var res = await _service.RevokeAsync(GetOrgId(), connectionId, request ?? new RevokeConnectionRequest(), ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpPost("{connectionId:int}/rotate")]
    public async Task<IActionResult> Rotate(int connectionId, [FromBody] RotateKeysRequest? request, CancellationToken ct)
    {
        try
        {
            var res = await _service.RotateKeysAsync(GetOrgId(), connectionId, request ?? new RotateKeysRequest(), ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpPost("decode-token")]
    public IActionResult DecodeToken([FromBody] DecodeTokenRequest request)
    {
        try
        {
            return Ok(_service.DecodeToken(request.ConnectionToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [Authorize]
    [RequireOrganization]
    [RequireConnectionAdmin]
    [HttpGet("{connectionId:int}/events")]
    public async Task<IActionResult> Events(int connectionId, [FromQuery] int take = 50, CancellationToken ct = default)
    {
        try
        {
            if (take < 1 || take > 200) take = 50;
            var res = await _service.GetEventsAsync(GetOrgId(), connectionId, take, ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    // ───────── inbound (server-to-server) endpoints ─────────

    /// <summary>
    /// Called by the accepting remote with our verification code + their
    /// outbound key. Authenticated by the code (single-use). On success
    /// returns the outbound key the remote should use when calling US.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm([FromBody] ConfirmConnectionRequest request, CancellationToken ct)
    {
        try
        {
            var res = await _service.ConfirmAsync(request, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Inbound revoke notification. Authenticated by X-Connection-Key. We
    /// flip our side to revoked without trying to call back — the remote is
    /// already in the process of revoking.
    /// </summary>
    [AllowAnonymous]
    [ConnectionKeyAuth]
    [HttpPost("revoke-remote")]
    public async Task<IActionResult> RevokeRemote(CancellationToken ct)
    {
        var connectionId = (int)HttpContext.Items[ConnectionKeyAuthAttribute.ConnectionItemKey]!;
        var orgId = (int)HttpContext.Items[ConnectionKeyAuthAttribute.OrgItemKey]!;
        try
        {
            var res = await _service.RevokeAsync(orgId, connectionId,
                new RevokeConnectionRequest { Reason = "Revoked by remote" }, ct);
            return Ok(new { ok = true, connection = res });
        }
        catch (KeyNotFoundException)
        {
            return NotFound(new { ok = false, error = "not_found" });
        }
    }

    /// <summary>
    /// Inbound rotate-keys notification. The remote rotated the key WE use
    /// to call them — they push the new value here so we update our cipher
    /// stash. We never expose the value back to clients.
    /// </summary>
    [AllowAnonymous]
    [ConnectionKeyAuth]
    [HttpPost("rotate-remote")]
    public async Task<IActionResult> RotateRemote([FromBody] RotateRemotePayload payload, CancellationToken ct)
    {
        var connectionId = (int)HttpContext.Items[ConnectionKeyAuthAttribute.ConnectionItemKey]!;
        var orgId = (int)HttpContext.Items[ConnectionKeyAuthAttribute.OrgItemKey]!;
        if (string.IsNullOrWhiteSpace(payload.NewOutboundKey))
            return BadRequest(new { error = "newOutboundKey is required" });

        try
        {
            await _service.UpdateOutboundKeyAsync(orgId, connectionId, payload.NewOutboundKey, ct);
            return Ok(new { ok = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Inbound ingest — the remote pushing a payload at us. Authenticated by
    /// X-Connection-Key. The default implementation logs the size + an event;
    /// product can extend this with a typed handler chain later.
    /// </summary>
    [AllowAnonymous]
    [ConnectionKeyAuth]
    [HttpPost("ingest")]
    public async Task<IActionResult> Ingest([FromBody] System.Text.Json.JsonElement payload, CancellationToken ct)
    {
        var connectionId = (int)HttpContext.Items[ConnectionKeyAuthAttribute.ConnectionItemKey]!;
        var orgId = (int)HttpContext.Items[ConnectionKeyAuthAttribute.OrgItemKey]!;
        var kind = ExtractKindOrEmpty(payload);
        var summary = $"event={kind} bytes={payload.GetRawText().Length}";

        // Typed dispatch on `kind`. Unknown kinds still log + 200 so the
        // remote doesn't retry forever — they're forward-compat noise from
        // a newer PDMS, not failures.
        if (string.Equals(kind, "inventory.snapshot", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                // JsonElement.Deserialize<T> is a .NET 7+ extension. Round-trip
                // through the raw JSON for .NET 6 compatibility.
                var snapshot = System.Text.Json.JsonSerializer.Deserialize<InventorySnapshotPayload>(
                    payload.GetRawText(),
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (snapshot is null)
                {
                    await _service.IngestAsync(connectionId, summary + " parse=null", ct);
                    return BadRequest(new { ok = false, error = "snapshot_parse_failed" });
                }
                var applied = await _inventory.ApplySnapshotAsync(orgId, connectionId, snapshot, ct);
                await _service.IngestAsync(connectionId, $"{summary} projects={applied.projects} units={applied.units}", ct);
                return Ok(new { ok = true, projects = applied.projects, units = applied.units });
            }
            catch (System.Text.Json.JsonException ex)
            {
                await _service.IngestAsync(connectionId, summary + " parse_error", ct);
                return BadRequest(new { ok = false, error = "snapshot_parse_failed", message = ex.Message });
            }
        }

        await _service.IngestAsync(connectionId, summary, ct);
        return Ok(new { ok = true });
    }

    // ───────── helpers / payloads ─────────

    public class RotateRemotePayload
    {
        public string NewOutboundKey { get; set; } = string.Empty;
    }

    private static string ExtractKindOrEmpty(System.Text.Json.JsonElement el)
    {
        if (el.ValueKind != System.Text.Json.JsonValueKind.Object) return "";
        if (el.TryGetProperty("kind", out var kind) && kind.ValueKind == System.Text.Json.JsonValueKind.String)
            return kind.GetString() ?? "";
        return "";
    }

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
