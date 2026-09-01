using MobileCRM.Models;

namespace MobileCRM.Repositories;

/// <summary>
/// CRM-side store for CRM-contact ↔ ERP-customer links (the source of truth for
/// the Sales Order customer). All lookups are tenant-scoped by OrganizationId and
/// further scoped by ErpCompanyId (the connection's bound company).
/// See Skills/contactcustomerlink.md.
/// </summary>
public interface ITradingCustomerLinkRepository
{
    /// <summary>Active links for the org + bound company, searchable by contact name or
    /// ERP customer name. Person is eager-loaded for display.</summary>
    Task<(List<TradingCustomerLink> Items, int TotalCount)> GetPagedAsync(
        int organizationId, int erpCompanyId, string? search, int page, int pageSize, CancellationToken ct);

    /// <summary>The active link for a contact within the bound company, or null.</summary>
    Task<TradingCustomerLink?> GetByPersonAsync(int organizationId, int erpCompanyId, Guid personId, CancellationToken ct);

    /// <summary>A link by id, scoped to the org (any active state).</summary>
    Task<TradingCustomerLink?> GetByIdAsync(int organizationId, Guid id, CancellationToken ct);

    Task AddAsync(TradingCustomerLink link, CancellationToken ct);
    Task SaveAsync(CancellationToken ct);
}
