using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MobileCRM.Data;
using MobileCRM.Models;
using Npgsql;
using NpgsqlTypes;

namespace MobileCRM.Repositories;

public class ReservationRepository : IReservationRepository
{
    private readonly AppDbContext _db;
    private readonly ILogger<ReservationRepository> _log;
    public ReservationRepository(AppDbContext db, ILogger<ReservationRepository> log)
    {
        _db = db;
        _log = log;
    }

    public async Task<(List<Reservation> items, int totalCount)> ListAsync(
        int organizationId, string? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        var q = _db.Reservations
            .Include(r => r.Person)
            .Include(r => r.AgentUser)
            .Include(r => r.ApprovedByUser)
            .Include(r => r.Opportunity)
            .Where(r => r.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(status))
            q = q.Where(r => r.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            q = q.Where(r =>
                EF.Functions.ILike(r.ReservationNumber, $"%{s}%") ||
                EF.Functions.ILike(r.ProjectName, $"%{s}%") ||
                EF.Functions.ILike(r.Person.FirstName + " " + r.Person.LastName, $"%{s}%"));
        }

        var total = await q.CountAsync(ct);
        var items = await q
            .OrderByDescending(r => r.CreatedAtUtc)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return (items, total);
    }

    public Task<Reservation?> GetByIdAsync(int organizationId, Guid id, CancellationToken ct) =>
        _db.Reservations
            .Include(r => r.Person)
            .Include(r => r.AgentUser)
            .Include(r => r.ApprovedByUser)
            .Include(r => r.CancelledByUser)
            .Include(r => r.Opportunity)
            .Include(r => r.PaymentTerms)
            .Include(r => r.Items.OrderBy(i => i.SortOrder))
            .Include(r => r.StatusEvents.OrderBy(e => e.CreatedAtUtc))
                .ThenInclude(e => e.ActorUser)
            .FirstOrDefaultAsync(r => r.OrganizationId == organizationId && r.Id == id, ct);

    public Task<Reservation?> GetActiveForOpportunityAsync(int organizationId, Guid opportunityId, CancellationToken ct) =>
        _db.Reservations
            .Include(r => r.Person)
            .Include(r => r.AgentUser)
            .Where(r => r.OrganizationId == organizationId
                     && r.OpportunityId == opportunityId
                     && r.Status != ReservationStatuses.Cancelled)
            .OrderByDescending(r => r.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

    public async Task<Reservation> AddAsync(Reservation reservation, CancellationToken ct)
    {
        _db.Reservations.Add(reservation);
        await _db.SaveChangesAsync(ct);
        return reservation;
    }

    public async Task SaveAsync(CancellationToken ct)
    {
        // "Client Wins" recovery for stale-tracking concurrency exceptions.
        //
        // When EF Core issues an UPDATE/DELETE and the WHERE clause matches
        // 0 rows, it throws DbUpdateConcurrencyException — the docs framing
        // is "data changed since load." In practice the cause in this app
        // has been *phantom* tracked entities: an entity ended up in the
        // change tracker (Modified) whose row never existed in the DB, so
        // the UPDATE has nothing to match.
        //
        // The fix is the textbook resolution:
        //   * If the row genuinely doesn't exist anymore (or never did),
        //     detach the entry so it stops blocking the save.
        //   * Otherwise refresh the entry's OriginalValues from the DB and
        //     let the modified values flow through.
        // Then retry SaveChangesAsync. One retry is enough; if it still
        // fails the underlying problem is real, not a tracker mismatch.
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            _log.LogWarning("Concurrency mismatch on SaveAsync — recovering {Count} entries: {Entries}",
                ex.Entries.Count,
                string.Join(", ", ex.Entries.Select(e => $"{e.Entity.GetType().Name}[{e.State}]")));

            foreach (var entry in ex.Entries)
            {
                var dbValues = await entry.GetDatabaseValuesAsync(ct);
                if (dbValues is null)
                {
                    // Row doesn't exist. For an UPDATE this means EF was
                    // about to update a non-existent row — detach so the
                    // save can proceed without it.
                    if (entry.State == EntityState.Modified
                        || entry.State == EntityState.Deleted)
                    {
                        _log.LogWarning("Detaching phantom {Type} (Modified/Deleted with no DB row)",
                            entry.Entity.GetType().Name);
                        entry.State = EntityState.Detached;
                    }
                    else if (entry.State == EntityState.Added)
                    {
                        // Added with no DB row is the normal pre-insert
                        // state — nothing to recover from here; rethrow.
                        throw;
                    }
                }
                else
                {
                    entry.OriginalValues.SetValues(dbValues);
                }
            }
            await _db.SaveChangesAsync(ct);
        }
    }

    public async Task<int> UpdateReservationDirectAsync(Reservation r, CancellationToken ct)
    {
        // Raw-SQL UPDATE via explicit NpgsqlParameter objects so EF/Npgsql
        // doesn't have to infer types — which fails on bare nulls and on
        // DBNull.Value with the "store type mapping for properties of type
        // 'DBNull'" error. We type every parameter so NULLs go in cleanly.
        //
        // We bypass EF's change tracker entirely because phantom-tracked
        // entities (from .Include navigations whose backing rows were
        // dropped, e.g. CoBuyers) were causing 0-rows-affected concurrency
        // errors on the implicit UPDATE EF would otherwise generate.
        const string sql = @"
UPDATE ""Reservations"" SET
    ""ReservationDate""               = @p0,
    ""BuyerResidence""                = @p1,
    ""ProjectName""                    = @p2,
    ""ProjectLocation""                = @p3,
    ""UnitTypeCode""                   = @p4,
    ""UnitNumber""                     = @p5,
    ""FloorAreaSqm""                   = @p6,
    ""RemoteUnitId""                   = @p7,
    ""TotalContractPrice""             = @p8,
    ""DiscountAmount""                 = @p9,
    ""NetTotal""                       = @p10,
    ""TransferFeeRate""                = @p11,
    ""TransferFees""                   = @p12,
    ""GrandTotal""                     = @p13,
    ""PaymentMode""                    = @p14,
    ""ReservationFeeAmount""           = @p15,
    ""ReservationFeeMethod""           = @p16,
    ""ReservationFeeCheckNo""          = @p17,
    ""ReservationFeeCheckDate""        = @p18,
    ""ReservationFeeBranch""           = @p19,
    ""ReservationFeePurpose""          = @p20,
    ""NonRefundableAcknowledgedAtUtc"" = @p21,
    ""ApprovedByUserId""               = @p22,
    ""ApprovedAtUtc""                  = @p23,
    ""Status""                         = @p24,
    ""SubmittedAtUtc""                 = @p25,
    ""CancelledAtUtc""                 = @p26,
    ""CancellationReason""             = @p27,
    ""CancelledByUserId""              = @p28,
    ""UpdatedAtUtc""                   = @p29,
    ""CoAssistedByUserId""             = @p30,
    ""PushedToPdmsAtUtc""              = @p31,
    ""RemotePdmsReservationId""        = @p32
WHERE ""Id"" = @pId AND ""OrganizationId"" = @pOrg";

        var parameters = new[]
        {
            Tz   ("@p0",  r.ReservationDate),
            Str  ("@p1",  r.BuyerResidence),
            Str  ("@p2",  r.ProjectName),
            Str  ("@p3",  r.ProjectLocation),
            Str  ("@p4",  r.UnitTypeCode),
            Str  ("@p5",  r.UnitNumber),
            Num  ("@p6",  r.FloorAreaSqm),
            Str  ("@p7",  r.RemoteUnitId),
            Num  ("@p8",  r.TotalContractPrice),
            Num  ("@p9",  r.DiscountAmount),
            Num  ("@p10", r.NetTotal),
            Num  ("@p11", r.TransferFeeRate),
            Num  ("@p12", r.TransferFees),
            Num  ("@p13", r.GrandTotal),
            Str  ("@p14", r.PaymentMode),
            Num  ("@p15", r.ReservationFeeAmount),
            Str  ("@p16", r.ReservationFeeMethod),
            Str  ("@p17", r.ReservationFeeCheckNo),
            Tz   ("@p18", r.ReservationFeeCheckDate),
            Str  ("@p19", r.ReservationFeeBranch),
            Str  ("@p20", r.ReservationFeePurpose),
            Tz   ("@p21", r.NonRefundableAcknowledgedAtUtc),
            Int  ("@p22", r.ApprovedByUserId),
            Tz   ("@p23", r.ApprovedAtUtc),
            Str  ("@p24", r.Status),
            Tz   ("@p25", r.SubmittedAtUtc),
            Tz   ("@p26", r.CancelledAtUtc),
            Str  ("@p27", r.CancellationReason),
            Int  ("@p28", r.CancelledByUserId),
            Tz   ("@p29", r.UpdatedAtUtc),
            Int  ("@p30", r.CoAssistedByUserId),
            Tz   ("@p31", r.PushedToPdmsAtUtc),
            Uuid ("@p32", r.RemotePdmsReservationId),
            Uuid ("@pId",  r.Id),
            Int  ("@pOrg", r.OrganizationId),
        };

        return await _db.Database.ExecuteSqlRawAsync(sql, parameters, ct);
    }

    // Small typed-parameter helpers. Each one returns an NpgsqlParameter with
    // the right NpgsqlDbType so a NULL value goes in correctly typed (which
    // is what tripped DBNull.Value earlier — EF needs an explicit store type).
    private static NpgsqlParameter Str(string name, string? value) =>
        new(name, NpgsqlDbType.Varchar) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Num(string name, decimal value) =>
        new(name, NpgsqlDbType.Numeric) { Value = value };

    private static NpgsqlParameter Num(string name, decimal? value) =>
        new(name, NpgsqlDbType.Numeric) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Int(string name, int value) =>
        new(name, NpgsqlDbType.Integer) { Value = value };

    private static NpgsqlParameter Int(string name, int? value) =>
        new(name, NpgsqlDbType.Integer) { Value = (object?)value ?? DBNull.Value };

    private static NpgsqlParameter Tz(string name, DateTime value) =>
        new(name, NpgsqlDbType.TimestampTz) { Value = DateTime.SpecifyKind(value, DateTimeKind.Utc) };

    private static NpgsqlParameter Tz(string name, DateTime? value) =>
        new(name, NpgsqlDbType.TimestampTz)
        {
            Value = value.HasValue
                ? (object)DateTime.SpecifyKind(value.Value, DateTimeKind.Utc)
                : DBNull.Value,
        };

    private static NpgsqlParameter Uuid(string name, Guid value) =>
        new(name, NpgsqlDbType.Uuid) { Value = value };

    private static NpgsqlParameter Uuid(string name, Guid? value) =>
        new(name, NpgsqlDbType.Uuid) { Value = (object?)value ?? DBNull.Value };

    public async Task AddStatusEventAsync(ReservationStatusEvent ev, CancellationToken ct)
    {
        // Detach all currently-tracked entities first — we don't want a
        // stale change-tracker entry to ride along with this INSERT and
        // re-trigger a phantom UPDATE.
        _db.ChangeTracker.Clear();
        _db.ReservationStatusEvents.Add(ev);
        await _db.SaveChangesAsync(ct);
    }

    public async Task UpsertPaymentTermsAsync(ReservationPaymentTerms terms, CancellationToken ct)
    {
        _db.ChangeTracker.Clear();
        var existing = await _db.ReservationPaymentTerms
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.ReservationId == terms.ReservationId, ct);

        if (existing is null)
        {
            _db.ReservationPaymentTerms.Add(terms);
        }
        else
        {
            // Preserve the existing Id so we update in place rather than
            // creating a second row (the table has a unique index on
            // ReservationId so a second row would PK-conflict anyway).
            terms.Id = existing.Id;
            _db.ReservationPaymentTerms.Update(terms);
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<int> NextSequenceForYearAsync(int organizationId, int year, CancellationToken ct)
    {
        // Count existing rows in the org/year bucket. Good enough for a sequence
        // — we don't need monotonic-strict, just "next slot". If we ever hit
        // serious concurrency we'll move to a per-org sequence table.
        var prefix = $"RSV-{year:0000}-";
        var count = await _db.Reservations
            .Where(r => r.OrganizationId == organizationId && r.ReservationNumber.StartsWith(prefix))
            .CountAsync(ct);
        return count + 1;
    }
}
