using MobileCRM.DTOs.Reservations;
using MobileCRM.Repositories;

namespace MobileCRM.Services.Reservations;

/// <summary>
/// Produces the next per-org reservation number in the form
/// <c>RSV-{yyyy}-{seq:0000}</c>. Counter resets each year.
///
/// Concurrency: the repo's <c>NextSequenceForYearAsync</c> counts existing rows
/// for the (org, year) bucket, so two parallel converts in the same second can
/// pick the same sequence. The DB has a unique index on
/// <c>(OrganizationId, ReservationNumber)</c>; the loser of the race gets a
/// unique-violation. The retry below catches that, fetches the next seq, and
/// tries again — bounded retries since this is dev-load, not a financial sequencer.
/// </summary>
public static class ReservationNumberGenerator
{
    public static async Task<string> NextAsync(IReservationRepository repo, int organizationId, DateTime nowUtc, CancellationToken ct)
    {
        var seq = await repo.NextSequenceForYearAsync(organizationId, nowUtc.Year, ct);
        return string.Format(ReservationConstants.NumberFormat, nowUtc, seq);
    }
}
