using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Reservations;
using MobileCRM.Filters;
using MobileCRM.Services.Reservations;

namespace MobileCRM.Controllers;

/// <summary>
/// Realty reservations — converts won deals into the formal F-SAM-004
/// reservation record. Gated to REALTY-typed orgs via
/// <see cref="RequireRealtyOrgAttribute"/>. Approval restricted to
/// Admin / CoAdmin (see Skills/Reservation.md § 6).
/// </summary>
[ApiController]
[Route("api/reservations")]
[Authorize]
[RequireOrganization]
[RequireRealtyOrg]
public class ReservationsController : ControllerBase
{
    private readonly IReservationService _service;

    public ReservationsController(IReservationService service)
    {
        _service = service;
    }

    // ────────── Read endpoints (Phase 3) ──────────

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? status = null,
        [FromQuery] string? search = null,
        CancellationToken ct = default)
    {
        var res = await _service.ListAsync(GetOrgId(), status, search, page, pageSize, ct);
        return Ok(res);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        try
        {
            var res = await _service.GetByIdAsync(GetOrgId(), id, ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    /// <summary>
    /// Returns the active (non-cancelled) reservation for a deal, or 404. Used
    /// by the deal detail page to decide whether to render "Convert to
    /// Reservation" or "View Reservation".
    /// </summary>
    [HttpGet("by-deal/{opportunityId:guid}")]
    public async Task<IActionResult> GetByDeal(Guid opportunityId, CancellationToken ct)
    {
        var res = await _service.GetByDealAsync(GetOrgId(), opportunityId, ct);
        if (res is null) return NotFound(new { message = "No active reservation for this deal." });
        return Ok(res);
    }

    // ────────── Lifecycle endpoints ──────────

    /// <summary>
    /// Phase 4 — Convert a deal into a Draft reservation. 409 if the deal
    /// already has a non-cancelled reservation (the response body carries the
    /// existing id so the frontend can route to it).
    /// </summary>
    [HttpPost("from-deal/{opportunityId:guid}")]
    public async Task<IActionResult> CreateFromDeal(Guid opportunityId, CancellationToken ct)
    {
        try
        {
            var res = await _service.CreateFromDealAsync(GetOrgId(), GetUserId(), opportunityId, ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("active_reservation_exists:"))
        {
            // Surface the existing reservation so the frontend can redirect to it
            // without an extra round-trip.
            var parts = ex.Message.Split(':', 3);
            return Conflict(new
            {
                error = "active_reservation_exists",
                message = "This deal already has an active reservation.",
                reservationId = parts.Length > 1 ? parts[1] : null,
                reservationNumber = parts.Length > 2 ? parts[2] : null,
            });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Phase 5 — save edits while Draft.</summary>
    [HttpPost("{id:guid}/save-draft")]
    public async Task<IActionResult> SaveDraft(Guid id, [FromBody] SaveReservationDraftRequest request, CancellationToken ct)
    {
        try
        {
            await _service.SaveDraftAsync(GetOrgId(), GetUserId(), id, request, ct);
            return Ok(new { ok = true });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Phase 5 — Draft → Pending. Requires acknowledgment + payment mode + fee details.</summary>
    [HttpPost("{id:guid}/submit")]
    public async Task<IActionResult> Submit(Guid id, [FromBody] SubmitReservationRequest request, CancellationToken ct)
    {
        try
        {
            await _service.SubmitAsync(GetOrgId(), GetUserId(), id, request, ct);
            return Ok(new { ok = true });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Phase 6 — Admin/CoAdmin only. Pending → Approved. Records approver + timestamp.</summary>
    [HttpPost("{id:guid}/approve")]
    public async Task<IActionResult> Approve(Guid id, [FromBody] ApproveReservationRequest? request, CancellationToken ct)
    {
        try
        {
            await _service.ApproveAsync(GetOrgId(), GetUserId(), GetRole(), id, request ?? new ApproveReservationRequest(), ct);
            return Ok(new { ok = true });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(403, new { message = ex.Message });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Phase 10 — re-snapshot items[] from the source deal. Draft only.
    /// Use to recover reservations created before Phase 9 (no items rows yet) or
    /// when the deal's items were edited after the original convert.</summary>
    [HttpPost("{id:guid}/resync-items")]
    public async Task<IActionResult> ResyncItems(Guid id, CancellationToken ct)
    {
        try
        {
            var count = await _service.ResyncItemsFromDealAsync(GetOrgId(), GetUserId(), id, ct);
            return Ok(new { ok = true, items = count });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    /// <summary>Phase 6 — cancel from any non-Cancelled status. Frees the unique-index slot.</summary>
    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelReservationRequest request, CancellationToken ct)
    {
        try
        {
            await _service.CancelAsync(GetOrgId(), GetUserId(), id, request, ct);
            return Ok(new { ok = true });
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
    }

    // ────────── Phase 15 — PDMS handoff ──────────

    /// <summary>Push an Approved reservation to PDMS. Idempotent: re-calling
    /// returns the cached remote id unless <c>?force=true</c> is passed.</summary>
    [HttpPost("{id:guid}/push-to-pdms")]
    public async Task<IActionResult> PushToPdms(Guid id, [FromQuery] bool force, CancellationToken ct)
    {
        try
        {
            var res = await _service.PushToPdmsAsync(GetOrgId(), GetUserId(), id, force, ct);
            return Ok(res);
        }
        catch (KeyNotFoundException ex) { return NotFound(new { message = ex.Message }); }
        catch (InvalidOperationException ex) { return BadRequest(new { message = ex.Message }); }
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

    private string GetRole() => User.FindFirst("Role")?.Value ?? string.Empty;
}
