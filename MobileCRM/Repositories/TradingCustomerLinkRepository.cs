using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class TradingCustomerLinkRepository : ITradingCustomerLinkRepository
{
    private readonly AppDbContext _db;
    public TradingCustomerLinkRepository(AppDbContext db) { _db = db; }

    public async Task<(List<TradingCustomerLink> Items, int TotalCount)> GetPagedAsync(
        int organizationId, int erpCompanyId, string? search, int page, int pageSize, CancellationToken ct)
    {
        var q = _db.TradingCustomerLinks
            .Include(l => l.Person)
            .Where(l => l.OrganizationId == organizationId
                     && l.ErpCompanyId == erpCompanyId
                     && l.IsActive);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = $"%{search.Trim()}%";
            q = q.Where(l =>
                EF.Functions.ILike(l.Person.FirstName, term) ||
                EF.Functions.ILike(l.Person.LastName, term) ||
                (l.ErpCustomerName != null && EF.Functions.ILike(l.ErpCustomerName, term)));
        }

        var total = await q.CountAsync(ct);

        if (page < 1) page = 1;
        pageSize = Math.Clamp(pageSize, 1, 100);

        var items = await q
            .OrderByDescending(l => l.LinkedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }

    public Task<TradingCustomerLink?> GetByPersonAsync(int organizationId, int erpCompanyId, Guid personId, CancellationToken ct) =>
        _db.TradingCustomerLinks
            .Include(l => l.Person)
            .FirstOrDefaultAsync(l =>
                l.OrganizationId == organizationId &&
                l.ErpCompanyId == erpCompanyId &&
                l.PersonId == personId &&
                l.IsActive, ct);

    public Task<TradingCustomerLink?> GetByIdAsync(int organizationId, Guid id, CancellationToken ct) =>
        _db.TradingCustomerLinks
            .FirstOrDefaultAsync(l => l.OrganizationId == organizationId && l.Id == id, ct);

    public async Task AddAsync(TradingCustomerLink link, CancellationToken ct)
    {
        _db.TradingCustomerLinks.Add(link);
        await _db.SaveChangesAsync(ct);
    }

    public Task SaveAsync(CancellationToken ct) => _db.SaveChangesAsync(ct);
}
