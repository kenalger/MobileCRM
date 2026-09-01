using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class PersonRepository : IPersonRepository
{
    private readonly AppDbContext _context;

    public PersonRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<Person?> GetByIdAsync(Guid id, int organizationId)
    {
        return await _context.Persons
            .Include(p => p.Source)
            .Include(p => p.OwnerUser)
            .FirstOrDefaultAsync(p => p.Id == id && p.OrganizationId == organizationId);
    }

    public async Task<(List<Person> Items, int TotalCount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null,
        int? sourceId = null,
        int? ownerUserId = null,
        bool includeUnowned = false,
        bool unownedOnly = false)
    {
        var query = _context.Persons
            .Include(p => p.Source)
            .Include(p => p.OwnerUser)
            .Where(p => p.OrganizationId == organizationId);

        // Filter precedence:
        //   unownedOnly        → only contacts with no owner (powers the Unowned tab).
        //   ownerUserId set    → contacts owned by that user, optionally OR null
        //                        when includeUnowned is true (powers "My Contacts"
        //                        showing both my own + claimable unowned contacts).
        //   neither            → no owner filter (admin "all contacts" view).
        if (unownedOnly)
        {
            query = query.Where(p => p.OwnerUserId == null);
        }
        else if (ownerUserId.HasValue)
        {
            query = includeUnowned
                ? query.Where(p => p.OwnerUserId == ownerUserId.Value || p.OwnerUserId == null)
                : query.Where(p => p.OwnerUserId == ownerUserId.Value);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(p =>
                p.FirstName.ToLower().Contains(term) ||
                p.LastName.ToLower().Contains(term) ||
                (p.Email != null && p.Email.ToLower().Contains(term)) ||
                (p.Phone != null && p.Phone.Contains(term)) ||
                (p.CompanyName != null && p.CompanyName.ToLower().Contains(term)));
        }

        if (!string.IsNullOrEmpty(status))
            query = query.Where(p => p.Status == status);

        if (sourceId.HasValue)
            query = query.Where(p => p.SourceId == sourceId.Value);

        var totalCount = await query.CountAsync();

        // Use in-memory pagination — SQL Server 2008 does not support OFFSET...FETCH
        var ordered = await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .ToListAsync();
        var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        return (items, totalCount);
    }

    public async Task<Person> CreateAsync(Person person)
    {
        _context.Persons.Add(person);
        await _context.SaveChangesAsync();
        return person;
    }

    public async Task<Person> UpdateAsync(Person person)
    {
        person.UpdatedAtUtc = DateTime.UtcNow;
        _context.Persons.Update(person);
        await _context.SaveChangesAsync();
        return person;
    }

    public async Task<bool> ExistsAsync(Guid id, int organizationId)
    {
        return await _context.Persons.AnyAsync(p => p.Id == id && p.OrganizationId == organizationId);
    }
}
