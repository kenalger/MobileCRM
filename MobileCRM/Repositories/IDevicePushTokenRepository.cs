using MobileCRM.Models;

namespace MobileCRM.Repositories;

public interface IDevicePushTokenRepository
{
    /// <summary>
    /// Insert or update by token (a single physical device may rotate users
    /// over time; the token is the natural unique key).
    /// </summary>
    Task<DevicePushToken> UpsertAsync(int userId, int organizationId, string token, string platform);

    Task<List<DevicePushToken>> GetByUserAsync(int userId);

    /// <summary>True if a row was deleted.</summary>
    Task<bool> DeleteByTokenAsync(string token);

    Task DeleteAllForUserAsync(int userId);
}
