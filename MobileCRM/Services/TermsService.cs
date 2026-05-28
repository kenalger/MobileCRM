using MobileCRM.DTOs.Terms;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class TermsService : ITermsService
{
    private readonly ITermsRepository _termsRepo;

    public TermsService(ITermsRepository termsRepo)
    {
        _termsRepo = termsRepo;
    }

    public TermsResponse GetCurrent()
    {
        return new TermsResponse
        {
            Version = TermsContent.CurrentVersion,
            Content = TermsContent.Content,
            LastUpdatedUtc = TermsContent.LastUpdatedUtc,
        };
    }

    public async Task<TermsStatusResponse> GetStatusAsync(int userId)
    {
        var latest = await _termsRepo.GetLatestForUserAsync(userId);
        var hasAccepted = latest != null && latest.AcceptedVersion == TermsContent.CurrentVersion;

        return new TermsStatusResponse
        {
            CurrentVersion = TermsContent.CurrentVersion,
            HasAcceptedCurrent = hasAccepted,
            AcceptedVersion = latest?.AcceptedVersion,
            AcceptedDateUtc = latest?.AcceptedDate,
        };
    }

    public async Task<AcceptTermsResponse> AcceptAsync(int userId, string version)
    {
        if (string.IsNullOrWhiteSpace(version))
            throw new InvalidOperationException("Version is required.");

        if (version != TermsContent.CurrentVersion)
            throw new InvalidOperationException(
                $"Version mismatch. The current Terms version is {TermsContent.CurrentVersion}.");

        // Idempotent: if the user already accepted this version, return the
        // existing record instead of inserting a duplicate.
        var existing = await _termsRepo.GetByUserAndVersionAsync(userId, version);
        if (existing != null)
        {
            return new AcceptTermsResponse
            {
                AcceptedVersion = existing.AcceptedVersion,
                AcceptedDateUtc = existing.AcceptedDate,
            };
        }

        var record = await _termsRepo.CreateAsync(new UserTermsAcceptance
        {
            UserId = userId,
            AcceptedVersion = version,
            AcceptedDate = DateTime.UtcNow,
        });

        return new AcceptTermsResponse
        {
            AcceptedVersion = record.AcceptedVersion,
            AcceptedDateUtc = record.AcceptedDate,
        };
    }
}
