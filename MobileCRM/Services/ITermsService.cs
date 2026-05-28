using MobileCRM.DTOs.Terms;

namespace MobileCRM.Services;

public interface ITermsService
{
    TermsResponse GetCurrent();
    Task<TermsStatusResponse> GetStatusAsync(int userId);
    Task<AcceptTermsResponse> AcceptAsync(int userId, string version);
}
