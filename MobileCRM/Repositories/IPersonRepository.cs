using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IPersonRepository
{
    Task<Person?> GetByIdAsync(Guid id, int organizationId);
    Task<(List<Person> Items, int TotalCount)> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search = null,
        string? status = null,
        int? sourceId = null,
        int? ownerUserId = null,
        bool includeUnowned = false,
        bool unownedOnly = false);
    Task<Person> CreateAsync(Person person);
    Task<Person> UpdateAsync(Person person);
    Task<bool> ExistsAsync(Guid id, int organizationId);
}
