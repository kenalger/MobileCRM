using MobileCRM.DTOs.Trading;

namespace MobileCRM.Services.Trading;

/// <summary>
/// CRM → General Trading ERP bridge. Reads reference data (companies, branches,
/// inventory) and pushes a Draft sales order via the ERP's crm_create_sales_order
/// RPC over HTTPS / PostgREST. Gated on OrganizationType == GENERAL + an active
/// GENTRADE connection. Read methods degrade to empty lists when disabled; write
/// methods throw InvalidOperationException with a user-facing message.
/// See Skills/generaltradingsalesorder.md.
/// </summary>
public interface ITradingErpService
{
    /// <summary>Whether the feature is enabled for this org (GENERAL + active connection).</summary>
    Task<TradingStatusResponse> GetStatusAsync(int organizationId, CancellationToken ct);

    /// <summary>Admin: connect via a self-contained connectionCRM token (decodes to
    /// URL + bound company + key), verified live before saving. Replaces any existing
    /// GENTRADE connection for the org.</summary>
    Task ConnectAsync(int organizationId, int userId, ConnectTradingRequest request, CancellationToken ct);

    /// <summary>Admin: revoke the org's GENTRADE connection (burns the stored key).</summary>
    Task DisconnectAsync(int organizationId, CancellationToken ct);

    /// <summary>Admin/diagnostic: the raw ERP `companies` list, read with the org's
    /// stored connection key. The key is project-wide (valid across every company),
    /// so any org with an active GENTRADE connection can enumerate them. Read-only.
    /// Needed because CRM org id != ERP companyId and the mapping must never be
    /// hardcoded (Skills/generaltradingsalesorder.md).</summary>
    Task<string> GetCompaniesRawAsync(int organizationId, CancellationToken ct);

    /// <summary>Diagnostic: sample customers/branches/items under a candidate company id,
    /// to determine whether the ERP's child tables key off companies.id or companies.companyId.
    /// Read-only.</summary>
    Task<string> ProbeCompanyRawAsync(int organizationId, int candidateCompanyId, CancellationToken ct);

    /// <summary>Branches of the connection's bound company.</summary>
    Task<List<TradingBranchDto>> GetBranchesAsync(int organizationId, CancellationToken ct);

    /// <summary>Inventory for the bound company + given branch, with branch-resolved prices.</summary>
    Task<List<TradingInventoryItemDto>> GetInventoryAsync(
        int organizationId, int branchId, string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>Push a Draft sales order. <paramref name="preparedBy"/> is the CRM
    /// user's display name (stored on the ERP order's preparedBy/createdBy).</summary>
    Task<CreateSalesOrderResponse> CreateSalesOrderAsync(
        int organizationId, string preparedBy, CreateSalesOrderRequest request, CancellationToken ct);

    /// <summary>Live ERP status of previously pushed sales orders, by remote id. Scoped
    /// to the connection's bound company, so an id belonging to another company simply
    /// does not come back. Read-only; degrades to an empty list when disabled.
    /// Backs the approval sync — see TRADING_SO_STATUS_HANDOFF.md.</summary>
    Task<List<TradingSalesOrderStatusDto>> GetSalesOrderStatusesAsync(
        int organizationId, IEnumerable<long> salesOrderIds, CancellationToken ct);

    // ───────── contact ↔ customer linking (Skills/contactcustomerlink.md) ─────────

    /// <summary>ERP customers of the bound company, searchable by name/TIN — the pool
    /// the user links contacts to. Degrades to empty when disabled.</summary>
    Task<List<TradingCustomerDto>> GetCustomersAsync(
        int organizationId, string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>Existing CRM-contact ↔ ERP-customer links for the org's bound company.</summary>
    Task<List<CustomerLinkResponse>> GetLinksAsync(
        int organizationId, string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>The link for a single contact within the bound company, or null when unlinked.</summary>
    Task<CustomerLinkResponse?> GetLinkByPersonAsync(int organizationId, Guid personId, CancellationToken ct);

    /// <summary>Admin: link a CRM contact to an existing ERP customer. Verifies the customer
    /// belongs to the bound company (live read-back) and enforces one active link per contact.</summary>
    Task<CustomerLinkResponse> CreateLinkAsync(
        int organizationId, int userId, CreateCustomerLinkRequest request, CancellationToken ct);

    /// <summary>Admin: create an ERP customer from an unlinked contact's fields, then link it.
    /// This is the only CRM path that WRITES to the live ERP besides the sales-order push.
    /// Prefers the ERP RPC <c>crm_create_customer</c>; falls back to a direct PostgREST insert
    /// if that RPC was never installed. Links to an existing customer instead of inserting when
    /// one already carries the same name in the bound company.</summary>
    Task<CustomerLinkResponse> AutoCreateLinkAsync(
        int organizationId, int userId, string createdBy,
        AutoCreateCustomerLinkRequest request, CancellationToken ct);

    /// <summary>Admin: soft-unlink a contact from its ERP customer.</summary>
    Task DeleteLinkAsync(int organizationId, Guid linkId, CancellationToken ct);
}
