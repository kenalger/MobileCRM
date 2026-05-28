using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface ISourceRepository
{
    Task<Source?> GetByIdAsync(int id, int organizationId);
    Task<List<Source>> GetAllAsync(int organizationId, string? search = null, bool? isActive = null);
    Task<bool> ExistsByNameAsync(string name, int organizationId, int? excludeId = null);
    Task<Source> CreateAsync(Source source);
    Task<Source> UpdateAsync(Source source);
    Task DeleteAsync(Source source);
}
