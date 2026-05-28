using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface ITermsRepository
{
    Task<UserTermsAcceptance?> GetLatestForUserAsync(int userId);
    Task<UserTermsAcceptance?> GetByUserAndVersionAsync(int userId, string version);
    Task<UserTermsAcceptance> CreateAsync(UserTermsAcceptance acceptance);
}
