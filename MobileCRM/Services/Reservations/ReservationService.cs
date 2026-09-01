using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Reservations;
using MobileCRM.Models;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;

namespace MobileCRM.Services.Reservations;

public class ReservationService : IReservationService
{
    private readonly IReservationRepository _repo;
    private readonly IOpportunityRepository _opportunityRepo;
    private readonly IPersonRepository _personRepo;
    private readonly IOrganizationRepository _orgRepo;
    private readonly IConnectionRepository _connectionRepo;
    private readonly IConnectionCrypto _crypto;
    private readonly IRemoteConnectionClient _remote;
    private readonly ILogger<ReservationService> _log;

    public ReservationService(
        IReservationRepository repo,
        IOpportunityRepository opportunityRepo,
        IPersonRepository personRepo,
        IOrganizationRepository orgRepo,
        IConnectionRepository connectionRepo,
        IConnectionCrypto crypto,
        IRemoteConnectionClient remote,
        ILogger<ReservationService> log)
    {
        _repo = repo;
        _opportunityRepo = opportunityRepo;
        _personRepo = personRepo;
        _orgRepo = orgRepo;
        _connectionRepo = connectionRepo;
        _crypto = crypto;
        _remote = remote;
        _log = log;
    }

    // ──── Read endpoints (Phase 3) ────

    public async Task<PagedResponse<ReservationListItemResponse>> ListAsync(
        int organizationId, string? status, string? search, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1) page = 1;
        if (pageSize < 1) pageSize = 20;
        if (pageSize > 100) pageSize = 100;

        var (rows, total) = await _repo.ListAsync(organizationId, status, search, page, pageSize, ct);
        return new PagedResponse<ReservationListItemResponse>
        {
            Items = rows.Select(MapList).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = total,
            TotalAmount = rows.Sum(r => r.GrandTotal),
        };
    }

    public async Task<ReservationDetailResponse> GetByIdAsync(int organizationId, Guid id, CancellationToken ct)
    {
        var row = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");
        return MapDetail(row);
    }

    public async Task<ReservationDetailResponse?> GetByDealAsync(int organizationId, Guid opportunityId, CancellationToken ct)
    {
        var row = await _repo.GetActiveForOpportunityAsync(organizationId, opportunityId, ct);
        if (row is null) return null;
        // List query doesn't include payment terms / items / events —
        // re-fetch the full row for the detail response.
        var full = await _repo.GetByIdAsync(organizationId, row.Id, ct);
        return full is null ? null : MapDetail(full);
    }

    // ──── Lifecycle (Phase 4–6) ────

    public async Task<CreateReservationResponse> CreateFromDealAsync(int organizationId, int currentUserId, Guid opportunityId, CancellationToken ct)
    {
        var existing = await _repo.GetActiveForOpportunityAsync(organizationId, opportunityId, ct);
        if (existing is not null)
        {
            throw new InvalidOperationException(
                $"active_reservation_exists:{existing.Id}:{existing.ReservationNumber}");
        }

        var deal = await _opportunityRepo.GetByIdAsync(opportunityId, organizationId)
            ?? throw new KeyNotFoundException("Deal not found.");

        if (deal.PersonId is null)
            throw new InvalidOperationException("Deal has no contact — assign a contact before converting.");

        // Snapshot EVERY OpportunityItem — trading-mode REALTY deals can pick
        // multiple units. Headline `Unit*` fields on the parent row mirror
        // items[0] for back-compat with single-unit form-style displays.
        var dealItems = deal.OpportunityItems.ToList();
        var firstItem = dealItems.FirstOrDefault();
        var (firstUnitNumber, firstUnitTypeCode) = ParseUnitLabel(firstItem?.ItemName);

        var now = DateTime.UtcNow;
        var number = await ReservationNumberGenerator.NextAsync(_repo, organizationId, now, ct);

        // Transfer fees (6.5%) are "exclusive" per F-SAM-004 — paid by the
        // buyer separately at turnover, not part of the reservation. Net /
        // Grand are just TCP minus Discount.
        var tcp = deal.Amount;

        var reservation = new Reservation
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            OpportunityId = opportunityId,
            PersonId = deal.PersonId.Value,
            AgentUserId = deal.OwnerUserId,
            ReservationNumber = number,
            ReservationDate = now.Date,

            ProjectName = deal.Name,
            UnitNumber = firstUnitNumber,
            UnitTypeCode = firstUnitTypeCode,
            // ProjectLocation, FloorAreaSqm, RemoteUnitId left null — rep fills in on the view page.

            TotalContractPrice = tcp,
            DiscountAmount = 0m,
            NetTotal = tcp,
            TransferFeeRate = 0m,
            TransferFees = 0m,
            GrandTotal = tcp,

            ReservationFeeAmount = ReservationConstants.DefaultReservationFee,

            Status = ReservationStatuses.Draft,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        // Snapshot every deal item as a ReservationItem. Parses the dotted
        // "L08 · EXP-626" inventory format when present; falls back to the raw
        // label as the unit number for free-text items.
        var sortOrder = 0;
        foreach (var src in dealItems)
        {
            var (parsedNumber, parsedCode) = ParseUnitLabel(src.ItemName);
            var qty = src.Quantity == 0 ? 1m : src.Quantity;
            var price = src.Price;
            reservation.Items.Add(new ReservationItem
            {
                Id = Guid.NewGuid(),
                ReservationId = reservation.Id,
                ItemName = src.ItemName ?? string.Empty,
                UnitNumber = parsedNumber,
                UnitTypeCode = parsedCode,
                Quantity = qty,
                Price = price,
                LineTotal = qty * price,
                SortOrder = sortOrder++,
            });
        }

        // First status event — provides the audit anchor for the timeline.
        reservation.StatusEvents.Add(new ReservationStatusEvent
        {
            FromStatus = string.Empty,
            ToStatus = ReservationStatuses.Draft,
            ActorUserId = currentUserId,
            Notes = dealItems.Count > 1
                ? $"Converted from deal {deal.Name} with {dealItems.Count} units"
                : $"Converted from deal {deal.Name}",
            CreatedAtUtc = now,
        });

        await _repo.AddAsync(reservation, ct);

        return new CreateReservationResponse
        {
            Id = reservation.Id,
            ReservationNumber = reservation.ReservationNumber,
        };
    }

    /// <summary>Pull "Lot · UnitType" out of the legacy free-text item label
    /// (e.g. "L08 · EXP-626"). Returns nulls when the label doesn't match the
    /// dotted format, leaving the rep to fill in by hand on the view page.</summary>
    private static (string? unitNumber, string? unitTypeCode) ParseUnitLabel(string? label)
    {
        if (string.IsNullOrWhiteSpace(label)) return (null, null);
        var parts = label.Split(" · ", 2);
        if (parts.Length == 2) return (parts[0].Trim(), parts[1].Trim());
        return (label.Trim(), null);
    }

    public async Task SaveDraftAsync(int organizationId, int currentUserId, Guid id, SaveReservationDraftRequest request, CancellationToken ct)
    {
        var r = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");

        if (r.Status != ReservationStatuses.Draft)
            throw new InvalidOperationException("Only drafts can be edited.");

        // Buyer / scheduling
        if (request.ReservationDate.HasValue) r.ReservationDate = AsUtcDate(request.ReservationDate.Value);
        if (request.ProjectLocation is not null) r.ProjectLocation = Trim(request.ProjectLocation, 200);
        if (request.CoAssistedByUserId.HasValue) r.CoAssistedByUserId = request.CoAssistedByUserId;

        // BuyerResidence + CoBuyers were removed from the form 2026-06-04 (user
        // feedback: not useful in practice). BuyerResidence column kept so
        // historical rows still parse; CoBuyers table was dropped entirely.

        // Pricing — discount drives net/transfer/grand. We recompute every time
        // so the row always reflects the latest discount the rep typed.
        if (request.DiscountAmount.HasValue) r.DiscountAmount = request.DiscountAmount.Value;
        RecomputePricing(r);

        // Payment mode
        if (request.PaymentMode is not null)
        {
            var mode = request.PaymentMode;
            if (!ReservationPaymentModes.IsValid(mode))
                throw new InvalidOperationException($"Unsupported payment mode '{mode}'.");
            r.PaymentMode = mode;
        }

        // Reservation fee
        if (request.ReservationFeeAmount.HasValue) r.ReservationFeeAmount = request.ReservationFeeAmount.Value;
        if (request.ReservationFeeMethod is not null)
        {
            if (!ReservationFeeMethods.IsValid(request.ReservationFeeMethod))
                throw new InvalidOperationException($"Unsupported fee method '{request.ReservationFeeMethod}'.");
            r.ReservationFeeMethod = request.ReservationFeeMethod;
        }
        if (request.ReservationFeeCheckNo is not null) r.ReservationFeeCheckNo = Trim(request.ReservationFeeCheckNo, 50);
        if (request.ReservationFeeCheckDate.HasValue) r.ReservationFeeCheckDate = AsUtcDate(request.ReservationFeeCheckDate.Value);
        if (request.ReservationFeeBranch is not null) r.ReservationFeeBranch = Trim(request.ReservationFeeBranch, 100);
        if (request.ReservationFeePurpose is not null) r.ReservationFeePurpose = Trim(request.ReservationFeePurpose, 200);

        r.UpdatedAtUtc = DateTime.UtcNow;

        // Direct UPDATE on the Reservations row — bypasses EF's change tracker
        // entirely. Avoids the phantom-tracking concurrency exception we saw
        // when EF tried to UPDATE deleted/missing child rows alongside the
        // Reservation save. See repo.UpdateReservationDirectAsync.
        var affected = await _repo.UpdateReservationDirectAsync(r, ct);
        if (affected == 0)
            throw new KeyNotFoundException("Reservation was modified or deleted by another process.");

        // PaymentTerms is handled separately — it's a 1:1 child table.
        // The upsert clears the tracker first so prior loads don't poison it.
        if (request.PaymentTerms is not null)
        {
            var terms = r.PaymentTerms ?? new ReservationPaymentTerms
            {
                Id = Guid.NewGuid(),
                ReservationId = r.Id,
            };
            ApplyPaymentTerms(terms, request.PaymentTerms);
            await _repo.UpsertPaymentTermsAsync(terms, ct);
        }
    }

    public async Task SubmitAsync(int organizationId, int currentUserId, Guid id, SubmitReservationRequest request, CancellationToken ct)
    {
        if (!request.NonRefundableAcknowledged)
            throw new InvalidOperationException("You must acknowledge the non-refundable terms before submitting.");

        var r = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");

        if (r.Status != ReservationStatuses.Draft)
            throw new InvalidOperationException("Only drafts can be submitted.");

        // Phase 1 hard requirements: payment mode + fee method picked.
        if (!ReservationPaymentModes.IsValid(r.PaymentMode))
            throw new InvalidOperationException("Pick a payment mode before submitting.");
        if (!ReservationFeeMethods.IsValid(r.ReservationFeeMethod))
            throw new InvalidOperationException("Pick a reservation fee method (Cash or Check).");
        if (r.ReservationFeeMethod == ReservationFeeMethods.Check
            && string.IsNullOrWhiteSpace(r.ReservationFeeCheckNo))
            throw new InvalidOperationException("Check number is required when the fee is paid by check.");

        // Pricing is locked from here on. Recompute once more to be sure.
        RecomputePricing(r);

        var now = DateTime.UtcNow;
        r.NonRefundableAcknowledgedAtUtc = now;
        r.SubmittedAtUtc = now;
        var prev = r.Status;
        r.Status = ReservationStatuses.Pending;
        r.UpdatedAtUtc = now;

        // Direct UPDATE — same rationale as SaveDraftAsync: avoid phantom
        // tracking from the .Include'd entity graph.
        var affected = await _repo.UpdateReservationDirectAsync(r, ct);
        if (affected == 0)
            throw new KeyNotFoundException("Reservation was modified or deleted by another process.");

        // Add the status event independently — uses a cleared tracker so
        // it can't pull along any phantom state from the earlier load.
        await _repo.AddStatusEventAsync(new ReservationStatusEvent
        {
            ReservationId = r.Id,
            FromStatus = prev,
            ToStatus = r.Status,
            ActorUserId = currentUserId,
            Notes = "Submitted for approval",
            CreatedAtUtc = now,
        }, ct);
    }

    private static void ApplyPaymentTerms(ReservationPaymentTerms target, PaymentTermsDraft src)
    {
        if (src.RemainingBalance.HasValue) target.RemainingBalance = src.RemainingBalance;
        if (src.BalanceDueDate.HasValue) target.BalanceDueDate = AsUtcDate(src.BalanceDueDate.Value);
        if (src.DownPaymentAmount.HasValue) target.DownPaymentAmount = src.DownPaymentAmount;
        if (src.DownPaymentPercent.HasValue) target.DownPaymentPercent = src.DownPaymentPercent;
        if (src.DownPaymentMonths.HasValue) target.DownPaymentMonths = src.DownPaymentMonths;
        if (src.PromoNote is not null) target.PromoNote = Trim(src.PromoNote, 200);
        if (src.MonthlyPayment.HasValue) target.MonthlyPayment = src.MonthlyPayment;
        if (src.TermFrom.HasValue) target.TermFrom = AsUtcDate(src.TermFrom.Value);
        if (src.TermTo.HasValue) target.TermTo = AsUtcDate(src.TermTo.Value);
        if (src.BalloonAmount.HasValue) target.BalloonAmount = src.BalloonAmount;
        if (src.BalloonDate.HasValue) target.BalloonDate = AsUtcDate(src.BalloonDate.Value);
        if (src.BalancePercent.HasValue) target.BalancePercent = src.BalancePercent;
        if (src.LenderName is not null) target.LenderName = Trim(src.LenderName, 100);
        if (src.LenderRatio is not null) target.LenderRatio = Trim(src.LenderRatio, 10);
    }

    private static void RecomputePricing(Reservation r)
    {
        // Per F-SAM-004: "Exclusive of MOVE IN and TRANSFER fees (6.5%)".
        // Those fees are paid by the buyer separately at unit turnover and
        // are NOT part of the reservation's contract pricing. The reservation
        // tracks: TCP, Discount, Net Total. Grand Total mirrors Net Total.
        // TransferFeeRate / TransferFees columns are kept in the schema so
        // older reservations keep parsing, but always set to 0 from now on.
        r.NetTotal = Math.Max(0, r.TotalContractPrice - r.DiscountAmount);
        r.TransferFeeRate = 0m;
        r.TransferFees = 0m;
        r.GrandTotal = r.NetTotal;
    }

    private static string? Trim(string? s, int max) =>
        s is null ? null : (s.Length <= max ? s : s[..max]);

    /// <summary>
    /// Forces a DateTime into <see cref="DateTimeKind.Utc"/> so it can be
    /// written to Postgres <c>timestamp with time zone</c> columns. Required
    /// because Npgsql 6+ refuses to write <c>Kind=Unspecified</c> values
    /// (which is what JSON deserialization produces) — the only-UTC error.
    /// We use this on every DateTime that comes off a request DTO before
    /// it lands on the entity, alongside <c>.Date</c> to strip the time.
    /// </summary>
    private static DateTime AsUtcDate(DateTime d) =>
        DateTime.SpecifyKind(d.Date, DateTimeKind.Utc);

    public async Task ApproveAsync(int organizationId, int currentUserId, string currentUserRole, Guid id, ApproveReservationRequest request, CancellationToken ct)
    {
        // Approval is Admin/CoAdmin only. The role claim comes from the JWT;
        // we check it server-side instead of trusting a separate flag. Match
        // is case-sensitive against the canonical role names used elsewhere
        // in the CRM (Admin, CoAdmin, Supervisor, Member).
        if (currentUserRole != "Admin" && currentUserRole != "CoAdmin")
            throw new UnauthorizedAccessException("Only Admin or CoAdmin can approve reservations.");

        var r = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");

        if (r.Status != ReservationStatuses.Pending)
            throw new InvalidOperationException("Only pending reservations can be approved.");

        var now = DateTime.UtcNow;
        var prev = r.Status;
        r.Status = ReservationStatuses.Approved;
        r.ApprovedByUserId = currentUserId;
        r.ApprovedAtUtc = now;
        r.UpdatedAtUtc = now;

        // Same pattern as SaveDraftAsync — direct UPDATE, then status event
        // through a cleared tracker. Bypasses phantom-tracking issues.
        var affected = await _repo.UpdateReservationDirectAsync(r, ct);
        if (affected == 0)
            throw new KeyNotFoundException("Reservation was modified or deleted by another process.");

        await _repo.AddStatusEventAsync(new ReservationStatusEvent
        {
            ReservationId = r.Id,
            FromStatus = prev,
            ToStatus = r.Status,
            ActorUserId = currentUserId,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? "Approved" : request.Notes,
            CreatedAtUtc = now,
        }, ct);
    }

    public async Task<int> ResyncItemsFromDealAsync(int organizationId, int currentUserId, Guid id, CancellationToken ct)
    {
        var r = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");

        if (r.Status != ReservationStatuses.Draft)
            throw new InvalidOperationException("Only drafts can be re-synced from the source deal.");

        var deal = await _opportunityRepo.GetByIdAsync(r.OpportunityId, organizationId)
            ?? throw new InvalidOperationException("Source deal not found.");

        var dealItems = deal.OpportunityItems.ToList();

        // Replace wholesale — items are the snapshot. Existing rows get
        // removed first so the audit reflects a clean re-snapshot. EF picks
        // up both ends because Items is owned via cascade.
        var existing = r.Items.ToList();
        foreach (var old in existing) r.Items.Remove(old);

        var sortOrder = 0;
        foreach (var src in dealItems)
        {
            var (parsedNumber, parsedCode) = ParseUnitLabel(src.ItemName);
            var qty = src.Quantity == 0 ? 1m : src.Quantity;
            var price = src.Price;
            r.Items.Add(new ReservationItem
            {
                Id = Guid.NewGuid(),
                ReservationId = r.Id,
                ItemName = src.ItemName ?? string.Empty,
                UnitNumber = parsedNumber,
                UnitTypeCode = parsedCode,
                Quantity = qty,
                Price = price,
                LineTotal = qty * price,
                SortOrder = sortOrder++,
            });
        }

        // Refresh the headline single-unit fields too so the Property card
        // mirrors items[0] consistently.
        var first = dealItems.FirstOrDefault();
        var (firstUnitNumber, firstUnitTypeCode) = ParseUnitLabel(first?.ItemName);
        r.UnitNumber = firstUnitNumber;
        r.UnitTypeCode = firstUnitTypeCode;

        // Refresh TCP from the deal in case the rep updated the deal amount
        // since the original conversion. Re-derive Net/Transfer/Grand using
        // the existing DiscountAmount.
        r.TotalContractPrice = deal.Amount;
        RecomputePricing(r);

        var now = DateTime.UtcNow;
        r.UpdatedAtUtc = now;
        r.StatusEvents.Add(new ReservationStatusEvent
        {
            ReservationId = r.Id,
            FromStatus = r.Status,
            ToStatus = r.Status,
            ActorUserId = currentUserId,
            Notes = $"Re-synced {dealItems.Count} item(s) from deal {deal.Name}",
            CreatedAtUtc = now,
        });

        await _repo.SaveAsync(ct);
        return dealItems.Count;
    }

    public async Task CancelAsync(int organizationId, int currentUserId, Guid id, CancelReservationRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new InvalidOperationException("Cancellation reason is required.");

        var r = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");

        if (r.Status == ReservationStatuses.Cancelled)
            throw new InvalidOperationException("Reservation is already cancelled.");

        var now = DateTime.UtcNow;
        var prev = r.Status;
        r.Status = ReservationStatuses.Cancelled;
        r.CancelledAtUtc = now;
        r.CancellationReason = Trim(request.Reason, 500);
        r.CancelledByUserId = currentUserId;
        r.UpdatedAtUtc = now;

        var affected = await _repo.UpdateReservationDirectAsync(r, ct);
        if (affected == 0)
            throw new KeyNotFoundException("Reservation was modified or deleted by another process.");

        await _repo.AddStatusEventAsync(new ReservationStatusEvent
        {
            ReservationId = r.Id,
            FromStatus = prev,
            ToStatus = r.Status,
            ActorUserId = currentUserId,
            Notes = $"Cancelled: {r.CancellationReason}",
            CreatedAtUtc = now,
        }, ct);
    }

    // ──── Phase 15: PDMS handoff ────

    public async Task<PushReservationResponse> PushToPdmsAsync(
        int organizationId, int currentUserId, Guid id, bool force, CancellationToken ct)
    {
        var r = await _repo.GetByIdAsync(organizationId, id, ct)
            ?? throw new KeyNotFoundException("Reservation not found.");

        if (r.Status != ReservationStatuses.Approved)
            throw new InvalidOperationException("Only Approved reservations can be pushed to PDMS.");

        // Idempotency — short-circuit unless caller explicitly forces a re-push.
        if (!force && r.PushedToPdmsAtUtc.HasValue && r.RemotePdmsReservationId.HasValue)
        {
            return new PushReservationResponse
            {
                Ok = true,
                AlreadyPushed = true,
                RemoteReservationId = r.RemotePdmsReservationId,
                PushedAtUtc = r.PushedToPdmsAtUtc,
            };
        }

        var connection = await _connectionRepo.GetActivePdmsConnectionAsync(organizationId, ct)
            ?? throw new InvalidOperationException("No active PDMS connection. Pair with a PDMS workspace first.");
        if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
            throw new InvalidOperationException("This PDMS connection has no outbound key stored. Revoke and re-pair.");

        var outboundKey = _crypto.Unprotect(connection.OutboundKeyCiphertext);

        var payload = BuildReservationSnapshot(r, organizationId);
        var result = await _remote.SendReservationAsync(
            connection.RemoteSystem, connection.RemoteFunctionsUrl, outboundKey, payload, ct);

        if (!result.Ok || result.RemoteReservationId is null)
        {
            throw new InvalidOperationException(
                $"PDMS rejected the reservation ({result.StatusCode}): {result.Error ?? "unknown error"}");
        }

        var now = DateTime.UtcNow;
        r.PushedToPdmsAtUtc = now;
        r.RemotePdmsReservationId = result.RemoteReservationId;
        r.UpdatedAtUtc = now;

        r.StatusEvents.Add(new ReservationStatusEvent
        {
            ReservationId = r.Id,
            FromStatus = r.Status,
            ToStatus = r.Status,
            ActorUserId = currentUserId,
            Notes = $"Pushed to PDMS (remote id {result.RemoteReservationId}).",
            CreatedAtUtc = now,
        });

        await _repo.SaveAsync(ct);

        return new PushReservationResponse
        {
            Ok = true,
            AlreadyPushed = false,
            RemoteReservationId = result.RemoteReservationId,
            PushedAtUtc = now,
        };
    }

    /// <summary>Builds the <c>reservation.approved</c> snapshot envelope sent
    /// to PDMS's <c>receive-reservation</c> endpoint. Schema documented in
    /// <c>Skills/PDMSReservationHandoff.md</c> § 4.</summary>
    private static object BuildReservationSnapshot(Reservation r, int crmOrgId) => new
    {
        kind = "reservation.approved",
        schemaVersion = 1,
        source = new { crmOrgId, crmReservationId = r.Id },
        reservation = new
        {
            number = r.ReservationNumber,
            status = r.Status,
            reservationDate = r.ReservationDate,
            approvedAtUtc = r.ApprovedAtUtc,
            agent = new
            {
                id = r.AgentUserId,
                name = FullName(r.AgentUser),
                email = r.AgentUser?.Email ?? string.Empty,
            },
            totals = new
            {
                totalContractPrice = r.TotalContractPrice,
                discountAmount = r.DiscountAmount,
                netTotal = r.NetTotal,
                grandTotal = r.GrandTotal,
                reservationFeeAmount = r.ReservationFeeAmount,
            },
            paymentTerms = r.PaymentTerms is null ? null : new
            {
                mode = r.PaymentMode,
                downPaymentAmount = r.PaymentTerms.DownPaymentAmount,
                downPaymentPercent = r.PaymentTerms.DownPaymentPercent,
                downPaymentMonths = r.PaymentTerms.DownPaymentMonths,
                monthlyPayment = r.PaymentTerms.MonthlyPayment,
                termFrom = r.PaymentTerms.TermFrom,
                termTo = r.PaymentTerms.TermTo,
                balloonAmount = r.PaymentTerms.BalloonAmount,
                balloonDate = r.PaymentTerms.BalloonDate,
                balancePercent = r.PaymentTerms.BalancePercent,
                lenderName = r.PaymentTerms.LenderName,
                lenderRatio = r.PaymentTerms.LenderRatio,
            },
            project = new
            {
                name = r.ProjectName,
                location = r.ProjectLocation,
                remoteProjectId = (string?)null,
            },
            items = r.Items?.OrderBy(i => i.SortOrder).Select(i => new
            {
                itemName = i.ItemName,
                unitNumber = i.UnitNumber,
                unitTypeCode = i.UnitTypeCode,
                remoteUnitId = i.RemoteUnitId,
                quantity = i.Quantity,
                price = i.Price,
                lineTotal = i.LineTotal,
            }).ToList() ?? new(),
        },
        client = new
        {
            displayName = $"{r.Person?.FirstName} {r.Person?.LastName}".Trim(),
            personId = r.PersonId,
            email = r.Person?.Email,
            phone = r.Person?.Phone,
            companyName = r.Person?.CompanyName,
        },
    };

    // ──── Mapping ────

    private static ReservationListItemResponse MapList(Reservation r) => new()
    {
        Id = r.Id,
        ReservationNumber = r.ReservationNumber,
        OpportunityId = r.OpportunityId,
        DealName = r.Opportunity?.Name ?? string.Empty,
        CustomerName = $"{r.Person?.FirstName} {r.Person?.LastName}".Trim(),
        ProjectName = r.ProjectName,
        UnitNumber = r.UnitNumber,
        GrandTotal = r.GrandTotal,
        Status = r.Status,
        AgentName = FullName(r.AgentUser),
        ApprovedByName = r.ApprovedByUser is null ? null : FullName(r.ApprovedByUser),
        ApprovedAtUtc = r.ApprovedAtUtc,
        CreatedAtUtc = r.CreatedAtUtc,
        UpdatedAtUtc = r.UpdatedAtUtc,
    };

    private static ReservationDetailResponse MapDetail(Reservation r) => new()
    {
        Id = r.Id,
        ReservationNumber = r.ReservationNumber,
        Status = r.Status,
        OpportunityId = r.OpportunityId,
        DealName = r.Opportunity?.Name ?? string.Empty,
        PersonId = r.PersonId,
        CustomerName = $"{r.Person?.FirstName} {r.Person?.LastName}".Trim(),
        AgentUserId = r.AgentUserId,
        AgentName = FullName(r.AgentUser),
        CoAssistedByUserId = r.CoAssistedByUserId,
        ReservationDate = r.ReservationDate,
        BuyerResidence = r.BuyerResidence,
        Items = r.Items
            .OrderBy(i => i.SortOrder)
            .Select(i => new ReservationItemResponse
            {
                Id = i.Id,
                ItemName = i.ItemName,
                UnitNumber = i.UnitNumber,
                UnitTypeCode = i.UnitTypeCode,
                FloorAreaSqm = i.FloorAreaSqm,
                RemoteUnitId = i.RemoteUnitId,
                Quantity = i.Quantity,
                Price = i.Price,
                LineTotal = i.LineTotal,
                SortOrder = i.SortOrder,
            })
            .ToList(),
        ProjectName = r.ProjectName,
        ProjectLocation = r.ProjectLocation,
        UnitTypeCode = r.UnitTypeCode,
        UnitNumber = r.UnitNumber,
        FloorAreaSqm = r.FloorAreaSqm,
        RemoteUnitId = r.RemoteUnitId,
        TotalContractPrice = r.TotalContractPrice,
        DiscountAmount = r.DiscountAmount,
        NetTotal = r.NetTotal,
        TransferFeeRate = r.TransferFeeRate,
        TransferFees = r.TransferFees,
        GrandTotal = r.GrandTotal,
        PaymentMode = r.PaymentMode,
        PaymentTerms = r.PaymentTerms is null ? null : new ReservationPaymentTermsResponse
        {
            RemainingBalance = r.PaymentTerms.RemainingBalance,
            BalanceDueDate = r.PaymentTerms.BalanceDueDate,
            DownPaymentAmount = r.PaymentTerms.DownPaymentAmount,
            DownPaymentPercent = r.PaymentTerms.DownPaymentPercent,
            DownPaymentMonths = r.PaymentTerms.DownPaymentMonths,
            PromoNote = r.PaymentTerms.PromoNote,
            MonthlyPayment = r.PaymentTerms.MonthlyPayment,
            TermFrom = r.PaymentTerms.TermFrom,
            TermTo = r.PaymentTerms.TermTo,
            BalloonAmount = r.PaymentTerms.BalloonAmount,
            BalloonDate = r.PaymentTerms.BalloonDate,
            BalancePercent = r.PaymentTerms.BalancePercent,
            LenderName = r.PaymentTerms.LenderName,
            LenderRatio = r.PaymentTerms.LenderRatio,
        },
        ReservationFeeAmount = r.ReservationFeeAmount,
        ReservationFeeMethod = r.ReservationFeeMethod,
        ReservationFeeCheckNo = r.ReservationFeeCheckNo,
        ReservationFeeCheckDate = r.ReservationFeeCheckDate,
        ReservationFeeBranch = r.ReservationFeeBranch,
        ReservationFeePurpose = r.ReservationFeePurpose,
        NonRefundableAcknowledgedAtUtc = r.NonRefundableAcknowledgedAtUtc,
        ApprovedByUserId = r.ApprovedByUserId,
        ApprovedByName = r.ApprovedByUser is null ? null : FullName(r.ApprovedByUser),
        ApprovedAtUtc = r.ApprovedAtUtc,
        SubmittedAtUtc = r.SubmittedAtUtc,
        CancelledAtUtc = r.CancelledAtUtc,
        CancellationReason = r.CancellationReason,
        CancelledByUserId = r.CancelledByUserId,
        CancelledByName = r.CancelledByUser is null ? null : FullName(r.CancelledByUser),
        CreatedAtUtc = r.CreatedAtUtc,
        UpdatedAtUtc = r.UpdatedAtUtc,
        PushedToPdmsAtUtc = r.PushedToPdmsAtUtc,
        RemotePdmsReservationId = r.RemotePdmsReservationId,
        StatusEvents = r.StatusEvents
            .OrderBy(e => e.CreatedAtUtc)
            .Select(e => new ReservationStatusEventResponse
            {
                Id = e.Id,
                FromStatus = e.FromStatus,
                ToStatus = e.ToStatus,
                ActorUserId = e.ActorUserId,
                ActorName = FullName(e.ActorUser),
                Notes = e.Notes,
                CreatedAtUtc = e.CreatedAtUtc,
            })
            .ToList(),
    };

    private static string FullName(User? u) =>
        u is null ? string.Empty : $"{u.FirstName} {u.LastName}".Trim();
}
