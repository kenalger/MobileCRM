using System.ComponentModel.DataAnnotations;

namespace MobileCRM.Models;

/// <summary>
/// Maps a CRM contact (<see cref="Person"/>) to a General Trading ERP customer
/// (dbinternal <c>customers.id</c>). This link is the <b>source of truth</b> for the
/// ERP <c>customerId</c> a Sales Order is billed to — the SO push resolves the
/// customer from here rather than free-typing a name.
/// Scoped by <see cref="OrganizationId"/> (tenant) and <see cref="ErpCompanyId"/>
/// (the GENTRADE connection's bound company). See Skills/contactcustomerlink.md.
/// </summary>
public class TradingCustomerLink
{
    public Guid Id { get; set; }

    /// <summary>Tenant scope — every query filters this first.</summary>
    public int OrganizationId { get; set; }

    /// <summary>The CRM contact this link is for.</summary>
    public Guid PersonId { get; set; }

    /// <summary>The ERP company this link is scoped to (the connection's bound company).</summary>
    public int ErpCompanyId { get; set; }

    /// <summary>The ERP <c>customers.id</c> — the truth.</summary>
    public long ErpCustomerId { get; set; }

    /// <summary>Snapshot of the ERP customer <c>fullname</c> at link time (display resilience).</summary>
    [MaxLength(300)]
    public string? ErpCustomerName { get; set; }

    /// <summary>The GENTRADE OrganizationConnection this link was made through (informational —
    /// no FK constraint, so links survive a connection revoke/reconnect to the same company).</summary>
    public int? OrganizationConnectionId { get; set; }

    public int LinkedByUserId { get; set; }

    /// <summary>Soft-unlink flag. The unique index only covers active links.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime LinkedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    // Navigation
    public Person Person { get; set; } = null!;
}
