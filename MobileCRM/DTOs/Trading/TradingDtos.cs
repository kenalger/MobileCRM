using System.ComponentModel.DataAnnotations;

namespace MobileCRM.DTOs.Trading;

/// <summary>
/// DTOs for the CRM → General Trading ERP sales-order bridge. The CRM reads the
/// ERP's companies / branches / inventory over PostgREST and pushes a Draft
/// sales order via the crm_create_sales_order RPC. GENERAL orgs only.
/// See Skills/generaltradingsalesorder.md.
/// </summary>
public class TradingStatusResponse
{
    /// <summary>True when the org is GENERAL and has an active GENTRADE connection.</summary>
    public bool IsEnabled { get; set; }
    /// <summary>True when a GENTRADE connection row exists (regardless of org type).</summary>
    public bool HasConnection { get; set; }
    /// <summary>Host of the connected ERP (display only), e.g. "ptoxtnfbztlavbtkwjdb.supabase.co".</summary>
    public string? Host { get; set; }
    /// <summary>The ERP company this connection is bound to (fixed by the token). Null when not connected.</summary>
    public int? CompanyId { get; set; }
    /// <summary>Display name of the bound ERP company (e.g. "LUFTCRETE").</summary>
    public string? CompanyName { get; set; }
    /// <summary>"not_general" | "no_connection" | null.</summary>
    public string? DisabledReason { get; set; }
}

/// <summary>Admin request to connect an org to the General Trading ERP. The single
/// <c>connectionToken</c> is a self-contained value (from the ERP's connectionCRM
/// registry) that encodes the project URL, the bound company id, and the key.</summary>
public class ConnectTradingRequest
{
    [Required]
    public string ConnectionToken { get; set; } = string.Empty;
}

public class TradingBranchDto
{
    public int Id { get; set; }
    public int CompanyId { get; set; }
    public string? Name { get; set; }
}

public class TradingInventoryItemDto
{
    public long Id { get; set; }
    public string? ItemCode { get; set; }
    public string? ItemName { get; set; }
    public string? Uom { get; set; }
    /// <summary>Resolved unit price: branch price → item selling price → 0.</summary>
    public decimal UnitPrice { get; set; }
}

public class CreateSalesOrderLineRequest
{
    /// <summary>Remote inventory_items.id. Null = free-text line.</summary>
    public long? InventoryItemId { get; set; }
    [MaxLength(100)] public string? ItemCode { get; set; }
    [MaxLength(300)] public string? ItemName { get; set; }
    [MaxLength(50)] public string? Uom { get; set; }

    [Range(typeof(decimal), "0.0001", "999999999")]
    public decimal Qty { get; set; }

    [Range(typeof(decimal), "0", "999999999")]
    public decimal UnitPrice { get; set; }
}

/// <summary>An ERP customer (dbinternal <c>customers</c>) for the linking picker.</summary>
public class TradingCustomerDto
{
    public long Id { get; set; }
    public string? Fullname { get; set; }
    public string? Tin { get; set; }
    public string? MobileNumber { get; set; }
    public string? Email { get; set; }
    public string? CustomerTypeName { get; set; }
    public bool CreditHold { get; set; }
    public decimal? CreditLimitAmount { get; set; }
}

/// <summary>A CRM contact ↔ ERP customer link (the source of truth for the SO customer).</summary>
public class CustomerLinkResponse
{
    public Guid Id { get; set; }
    public Guid PersonId { get; set; }
    public string? PersonName { get; set; }
    public int ErpCompanyId { get; set; }
    public long ErpCustomerId { get; set; }
    public string? ErpCustomerName { get; set; }
    public DateTime LinkedAtUtc { get; set; }
}

/// <summary>Admin request to link a CRM contact to an existing ERP customer.</summary>
public class CreateCustomerLinkRequest
{
    [Required] public Guid PersonId { get; set; }
    [Required] public long ErpCustomerId { get; set; }
}

public class CreateSalesOrderRequest
{
    // CompanyId is NOT accepted from the client — it's fixed by the connection's
    // bound company (from the connectionCRM token). Only the branch is per-order.
    [Required] public int BranchId { get; set; }

    /// <summary>The CRM contact the order is billed to. When set, the server resolves the
    /// ERP customerId from this contact's TradingCustomerLink (the source of truth) and
    /// <see cref="CustomerId"/>/<see cref="CustomerName"/> below are ignored. If the contact
    /// has no link, the push is rejected (code <c>contact_not_linked</c>).</summary>
    public Guid? PersonId { get; set; }

    [MaxLength(300)] public string? CustomerName { get; set; }
    public long? CustomerId { get; set; }

    public DateTime? OrderDate { get; set; }
    public DateTime? DeliveryDate { get; set; }

    [MaxLength(1000)] public string? Remarks { get; set; }
    [MaxLength(500)] public string? SalesAddress { get; set; }

    /// <summary>Optional CRM opportunity id — stashed as birReference
    /// (CRM:&lt;orgId&gt;:&lt;dealId&gt;) on the ERP order for traceability.</summary>
    public Guid? OpportunityId { get; set; }

    [MinLength(1)]
    public List<CreateSalesOrderLineRequest> Lines { get; set; } = new();
}

/// <summary>Create an ERP customer from an unlinked CRM contact's own fields, then link it.
/// The fallback for decision #2 in Skills/contactcustomerlink.md — used when the contact has
/// no counterpart in the ERP yet. The bound company is taken from the connection, never the
/// client.</summary>
public class AutoCreateCustomerLinkRequest
{
    public Guid PersonId { get; set; }
}

/// <summary>The live ERP status of a previously pushed sales order. Read back by the
/// approval sync (TRADING_SO_STATUS_HANDOFF.md) — the CRM never writes it.</summary>
public class TradingSalesOrderStatusDto
{
    /// <summary>Remote sales_orders.id — matches Opportunity.TradingSalesOrderId.</summary>
    public long Id { get; set; }
    public string? SoNo { get; set; }
    /// <summary>Draft | Approved | Partial | Delivered | Closed | Cancelled | Rejected.</summary>
    public string? Status { get; set; }
    public decimal? GrandTotal { get; set; }
}

/// <summary>Outcome of one approval-sync sweep. Returned by the on-demand endpoint and
/// logged by the background worker.</summary>
public class TradingSoSyncResult
{
    /// <summary>Orgs swept (1 for the per-org call).</summary>
    public int OrganizationsScanned { get; set; }
    /// <summary>Deals with a pushed SO and no notification yet.</summary>
    public int DealsChecked { get; set; }
    /// <summary>Orders found approved-or-beyond in the ERP this sweep.</summary>
    public int ApprovalsFound { get; set; }
    /// <summary>Notifications actually written.</summary>
    public int NotificationsSent { get; set; }
    /// <summary>Orgs whose sweep threw (logged, not fatal to the rest).</summary>
    public int OrganizationsFailed { get; set; }
}

public class CreateSalesOrderResponse
{
    /// <summary>Remote sales_orders.id.</summary>
    public long Id { get; set; }
    public string? SoNo { get; set; }
    public decimal GrandTotal { get; set; }
    public string? Status { get; set; }
}
