using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MobileCRM.DTOs.Trading;
using MobileCRM.Filters;
using MobileCRM.Services.Trading;

namespace MobileCRM.Controllers;

/// <summary>
/// CRM → General Trading ERP sales-order bridge (GENERAL orgs only). Reads the
/// ERP's companies / branches / inventory to compose an order, then pushes it as
/// a Draft sales order via the ERP's crm_create_sales_order RPC. Read endpoints
/// degrade to empty lists when the feature is disabled; /status is the
/// authoritative enable signal the frontend should gate on.
/// See Skills/generaltradingsalesorder.md.
/// </summary>
[ApiController]
[Route("api/trading")]
[Authorize]
[RequireOrganization]
public class TradingSalesOrderController : ControllerBase
{
    private readonly ITradingErpService _service;
    private readonly ITradingSoStatusService _soStatus;

    public TradingSalesOrderController(ITradingErpService service, ITradingSoStatusService soStatus)
    {
        _service = service;
        _soStatus = soStatus;
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct)
        => Ok(await _service.GetStatusAsync(GetOrgId(), ct));

    /// <summary>
    /// Runs the sales-order approval sweep for the caller's org immediately, instead of
    /// waiting on the background worker's timer. Same code path as the worker, so it is
    /// also how the feature is tested without a redeploy. Notifies only — it never
    /// changes a deal's status. See TRADING_SO_STATUS_HANDOFF.md.
    /// </summary>
    [HttpPost("sync-so-status")]
    [RequireAdmin]
    public async Task<IActionResult> SyncSalesOrderStatus(CancellationToken ct)
    {
        try
        {
            return Ok(await _soStatus.SyncOrgAsync(GetOrgId(), ct));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    [HttpPost("connect")]
    [RequireAdmin]
    public async Task<IActionResult> Connect([FromBody] ConnectTradingRequest request, CancellationToken ct)
    {
        try
        {
            await _service.ConnectAsync(GetOrgId(), GetUserId(), request, ct);
            return Ok(new { ok = true });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    [HttpPost("disconnect")]
    [RequireAdmin]
    public async Task<IActionResult> Disconnect(CancellationToken ct)
    {
        try
        {
            await _service.DisconnectAsync(GetOrgId(), ct);
            return Ok(new { ok = true });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { ok = false, message = ex.Message });
        }
    }

    /// <summary>Branches of the connection's bound company.</summary>
    /// <summary>Read-only discovery of the ERP's company list (id → name). Exists because
    /// CRM org id != ERP companyId and that mapping must never be hardcoded. Uses the
    /// caller org's stored connection key, which is valid project-wide.</summary>
    [HttpGet("companies")]
    [RequireAdmin]
    public async Task<IActionResult> Companies(CancellationToken ct)
    {
        try
        {
            return Content(await _service.GetCompaniesRawAsync(GetOrgId(), ct), "application/json");
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    /// <summary>Diagnostic: sample ERP child-table rows under a candidate company id.</summary>
    [HttpGet("probe")]
    [RequireAdmin]
    public async Task<IActionResult> Probe([FromQuery] int companyId, CancellationToken ct)
    {
        try
        {
            return Content(await _service.ProbeCompanyRawAsync(GetOrgId(), companyId, ct), "application/json");
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    [HttpGet("branches")]
    public async Task<IActionResult> Branches(CancellationToken ct)
        => Ok(await _service.GetBranchesAsync(GetOrgId(), ct));

    [HttpGet("inventory")]
    public async Task<IActionResult> Inventory(
        [FromQuery] int branchId,
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _service.GetInventoryAsync(GetOrgId(), branchId, search, page, pageSize, ct));

    [HttpPost("sales-orders")]
    [RequireAdmin]
    public async Task<IActionResult> CreateSalesOrder([FromBody] CreateSalesOrderRequest request, CancellationToken ct)
    {
        try
        {
            var res = await _service.CreateSalesOrderAsync(GetOrgId(), GetUserName(), request, ct);
            return Ok(res);
        }
        catch (InvalidOperationException ex)
        {
            // Surface the "unlinked contact" case with a code so the client can offer
            // the link / auto-create-customer step. See Skills/contactcustomerlink.md.
            var code = ex.Message.Contains("not linked", StringComparison.OrdinalIgnoreCase)
                ? "contact_not_linked" : null;
            return BadRequest(new { ok = false, code, message = ex.Message });
        }
    }

    // ───────── contact ↔ ERP customer linking (Skills/contactcustomerlink.md) ─────────

    /// <summary>ERP customers of the connection's bound company — the pool to link contacts to.</summary>
    [HttpGet("customers")]
    public async Task<IActionResult> Customers(
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _service.GetCustomersAsync(GetOrgId(), search, page, pageSize, ct));

    /// <summary>Existing CRM-contact ↔ ERP-customer links for the org.</summary>
    [HttpGet("customer-links")]
    public async Task<IActionResult> CustomerLinks(
        [FromQuery] string? search = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _service.GetLinksAsync(GetOrgId(), search, page, pageSize, ct));

    /// <summary>Resolve a single contact's link (the SO customer picker calls this).</summary>
    [HttpGet("customer-links/by-person/{personId:guid}")]
    public async Task<IActionResult> CustomerLinkByPerson(Guid personId, CancellationToken ct)
    {
        var link = await _service.GetLinkByPersonAsync(GetOrgId(), personId, ct);
        return link is null ? NotFound(new { ok = false, code = "not_linked" }) : Ok(link);
    }

    [HttpPost("customer-links")]
    [RequireAdmin]
    public async Task<IActionResult> CreateCustomerLink([FromBody] CreateCustomerLinkRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _service.CreateLinkAsync(GetOrgId(), GetUserId(), request, ct));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { ok = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            var status = ex.Message.Contains("already linked", StringComparison.OrdinalIgnoreCase) ? 409 : 400;
            return StatusCode(status, new { ok = false, message = ex.Message });
        }
    }

    [HttpDelete("customer-links/{linkId:guid}")]
    [RequireAdmin]
    public async Task<IActionResult> DeleteCustomerLink(Guid linkId, CancellationToken ct)
    {
        try
        {
            await _service.DeleteLinkAsync(GetOrgId(), linkId, ct);
            return Ok(new { ok = true });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { ok = false, message = ex.Message });
        }
    }

    /// <summary>Create an ERP customer from an unlinked contact and link it — the escape hatch
    /// when the contact has no counterpart in the ERP yet. WRITES to the live ERP.</summary>
    [HttpPost("customer-links/auto-create")]
    [RequireAdmin]
    public async Task<IActionResult> AutoCreateCustomerLink(
        [FromBody] AutoCreateCustomerLinkRequest request, CancellationToken ct)
    {
        try
        {
            return Ok(await _service.AutoCreateLinkAsync(GetOrgId(), GetUserId(), GetUserName(), request, ct));
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { ok = false, message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { ok = false, message = ex.Message });
        }
    }

    // ───────── claim helpers (mirrors the per-controller convention) ─────────

    private int GetOrgId()
    {
        var raw = User.FindFirst("OrganizationId")?.Value ?? "0";
        return int.TryParse(raw, out var id) ? id : 0;
    }

    private int GetUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "0";
        return int.TryParse(raw, out var id) ? id : 0;
    }

    private string GetUserName()
        => User.FindFirst("Name")?.Value
        ?? User.FindFirst(ClaimTypes.Name)?.Value
        ?? "CRM User";
}
