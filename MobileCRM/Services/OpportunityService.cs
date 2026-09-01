using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Opportunities;
using MobileCRM.DTOs.Organizations;
using MobileCRM.Models;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;
using MobileCRM.Services.GoogleChat;
using MobileCRM.Services.Meta;

namespace MobileCRM.Services;

public class OpportunityService : IOpportunityService
{
    private readonly IOpportunityRepository _opportunityRepo;
    private readonly AppDbContext _context;
    private readonly IConnectionRepository _connectionRepo;
    private readonly IConnectionCrypto _crypto;
    private readonly IRemoteConnectionClient _remote;
    private readonly IGoogleChatService _chat;
    private readonly ILogger<OpportunityService> _log;

    public OpportunityService(
        IOpportunityRepository opportunityRepo,
        AppDbContext context,
        IConnectionRepository connectionRepo,
        IConnectionCrypto crypto,
        IRemoteConnectionClient remote,
        IGoogleChatService chat,
        ILogger<OpportunityService> log)
    {
        _opportunityRepo = opportunityRepo;
        _context = context;
        _connectionRepo = connectionRepo;
        _crypto = crypto;
        _remote = remote;
        _chat = chat;
        _log = log;
    }

    public async Task<OpportunityResponse?> GetByIdAsync(Guid id, int organizationId)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return opportunity == null ? null : MapToResponse(opportunity);
    }

    public async Task<PagedResponse<OpportunityResponse>> GetPagedAsync(
        int organizationId,
        int page,
        int pageSize,
        string? search,
        int? ownerUserId = null,
        IReadOnlyList<int>? salesStageIds = null,
        IReadOnlyList<string>? statuses = null,
        IReadOnlyList<string>? ratings = null,
        IReadOnlyList<int>? ownerUserIds = null,
        IReadOnlyList<Guid>? personIds = null,
        bool releasedOnly = false)
    {
        var (items, totalCount, totalAmount) = await _opportunityRepo.GetPagedAsync(
            organizationId, page, pageSize, search, ownerUserId, salesStageIds, statuses, ratings, ownerUserIds,
            personIds, releasedOnly);

        return new PagedResponse<OpportunityResponse>
        {
            Items = items.Select(MapToResponse).ToList(),
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            TotalAmount = totalAmount
        };
    }

    public async Task<OpportunityResponse> CreateAsync(CreateOpportunityRequest request, int ownerUserId, int organizationId)
    {
        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == organizationId)
            ?? throw new InvalidOperationException("Organization not found.");

        var normalizedItems = NormalizeIncomingItems(request.Items, request.Item);
        EnforceItemRules(organization.OrganizationType, normalizedItems, request.Item);

        var opportunityId = Guid.NewGuid();
        var opportunity = new Opportunity
        {
            Id = opportunityId,
            OrganizationId = organizationId,
            OwnerUserId = ownerUserId,
            Name = request.Name,
            Description = request.Description,
            // Keep the legacy single-item column populated for backward compatibility:
            // - if Items has exactly one row, mirror it into Item
            // - else fall back to whatever Item was sent (or empty)
            Item = ResolveLegacyItemColumn(normalizedItems, request.Item),
            Amount = request.Amount,
            ExpectedCloseDateUtc = request.ExpectedCloseDateUtc
                ?? await ResolveDefaultCloseDateAsync(request.PersonId, organizationId),
            Status = "Open",
            SalesStageId = request.SalesStageId,
            PersonId = request.PersonId,
            OpportunityItems = normalizedItems.Select(i => new OpportunityItem
            {
                Id = Guid.NewGuid(),
                OpportunityId = opportunityId,
                ItemName = i.ItemName,
                Quantity = i.Quantity,
                Price = i.Price
            }).ToList()
        };

        await _opportunityRepo.CreateAsync(opportunity);

        // ── History: DealCreated ──
        AddHistory(opportunityId, organizationId, "DealCreated", null, opportunity.Name, ownerUserId);
        await _context.SaveChangesAsync();

        var saved = await _opportunityRepo.GetByIdAsync(opportunity.Id, organizationId);
        await _chat.NotifyDealOwnerAsync(saved!.OwnerUser, saved, "New deal assigned to you");
        return MapToResponse(saved!);
    }

    /// <summary>
    /// Default expected close date for a newly-created deal when the caller
    /// didn't specify one. Deals whose linked contact originated from a Facebook
    /// Messenger lead (the contact's <see cref="Source"/> is
    /// <see cref="MetaConstants.MessengerSourceName"/>) get a calendar +1 month
    /// horizon; every other deal keeps the standard +30 days.
    /// </summary>
    private async Task<DateTime> ResolveDefaultCloseDateAsync(Guid? personId, int organizationId)
    {
        if (personId is Guid pid)
        {
            var sourceName = await _context.Persons
                .Where(p => p.Id == pid && p.OrganizationId == organizationId)
                .Select(p => p.Source != null ? p.Source.Name : null)
                .FirstOrDefaultAsync();

            if (string.Equals(sourceName, MetaConstants.MessengerSourceName, StringComparison.OrdinalIgnoreCase))
            {
                return DateTime.UtcNow.AddMonths(1);
            }
        }

        return DateTime.UtcNow.AddDays(30);
    }

    public async Task<OpportunityResponse?> UpdateAsync(Guid id, UpdateOpportunityRequest request, int organizationId, int changedByUserId = 0)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        // Snapshot pre-change values so we can record meaningful old/new pairs.
        var oldName = opportunity.Name;
        var oldAmount = opportunity.Amount;
        var oldStatus = opportunity.Status;
        var oldStageId = opportunity.SalesStageId;

        var organization = await _context.Organizations
            .FirstOrDefaultAsync(o => o.Id == organizationId)
            ?? throw new InvalidOperationException("Organization not found.");

        var normalizedItems = NormalizeIncomingItems(request.Items, request.Item);
        EnforceItemRules(organization.OrganizationType, normalizedItems, request.Item);

        opportunity.Name = request.Name;
        opportunity.Description = request.Description;
        opportunity.Item = ResolveLegacyItemColumn(normalizedItems, request.Item);
        opportunity.Amount = request.Amount;
        opportunity.ExpectedCloseDateUtc = request.ExpectedCloseDateUtc;
        opportunity.Status = request.Status;
        opportunity.SalesStageId = request.SalesStageId;
        opportunity.CloseReason = request.CloseReason;
        // Re-pointing a deal at a different contact deliberately does NOT rewrite
        // Activity.PersonId on activities already logged against it. Those rows
        // record who was actually contacted at the time; retro-stamping them onto
        // the new contact would fabricate interaction history. Consequence: an
        // old activity stays on the ORIGINAL contact's timeline even though the
        // deal now points elsewhere. That is the intended reading.
        opportunity.PersonId = request.PersonId;

        // Replace child items: remove existing tracked items, then explicitly Add the new
        // ones. Must AddRange before SaveChanges — assigning a new list to the navigation
        // and relying on the parent's Update() graph-walk would mark the new items as
        // Modified (their Guid.NewGuid() keys are non-default), causing
        // DbUpdateConcurrencyException when EF UPDATEs rows that don't exist.
        if (request.Items != null)
        {
            _context.OpportunityItems.RemoveRange(opportunity.OpportunityItems);
            var newItems = normalizedItems.Select(i => new OpportunityItem
            {
                Id = Guid.NewGuid(),
                OpportunityId = opportunity.Id,
                ItemName = i.ItemName,
                Quantity = i.Quantity,
                Price = i.Price
            }).ToList();
            _context.OpportunityItems.AddRange(newItems);
            opportunity.OpportunityItems = newItems;
        }

        await _opportunityRepo.UpdateAsync(opportunity);

        // ── History: DealUpdated (only emit when something material changed) ──
        if (oldName != opportunity.Name)
            AddHistory(opportunity.Id, organizationId, "DealUpdated", $"Name:{oldName}", $"Name:{opportunity.Name}", changedByUserId);
        if (oldAmount != opportunity.Amount)
            AddHistory(opportunity.Id, organizationId, "DealUpdated", $"Amount:{oldAmount}", $"Amount:{opportunity.Amount}", changedByUserId);
        if (oldStatus != opportunity.Status)
            AddHistory(opportunity.Id, organizationId, "DealUpdated", $"Status:{oldStatus}", $"Status:{opportunity.Status}", changedByUserId);
        if (oldStageId != opportunity.SalesStageId)
            AddHistory(opportunity.Id, organizationId, "StageChanged", oldStageId?.ToString(), opportunity.SalesStageId?.ToString(), changedByUserId);
        await _context.SaveChangesAsync();

        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<OpportunityResponse?> ChangeSalesStageAsync(Guid id, int? salesStageId, int organizationId, int changedByUserId = 0)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        var oldStageId = opportunity.SalesStageId;
        opportunity.SalesStageId = salesStageId;
        opportunity.UpdatedAtUtc = DateTime.UtcNow;
        await _opportunityRepo.UpdateAsync(opportunity);

        if (oldStageId != salesStageId)
        {
            AddHistory(opportunity.Id, organizationId, "StageChanged", oldStageId?.ToString(), salesStageId?.ToString(), changedByUserId);
            await _context.SaveChangesAsync();
        }

        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<OpportunityResponse?> ChangeStatusAsync(Guid id, string status, string? closeReason, int organizationId, int changedByUserId = 0)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        var oldStatus = opportunity.Status;
        opportunity.Status = status;
        opportunity.CloseReason = closeReason;
        opportunity.UpdatedAtUtc = DateTime.UtcNow;
        await _opportunityRepo.UpdateAsync(opportunity);

        if (oldStatus != status)
        {
            AddHistory(opportunity.Id, organizationId, "DealUpdated", $"Status:{oldStatus}", $"Status:{status}", changedByUserId);
            await _context.SaveChangesAsync();
        }

        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<OpportunityResponse?> ChangeRatingAsync(Guid id, string rating, int organizationId, int changedByUserId = 0)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        var oldRating = opportunity.Rating;
        opportunity.Rating = rating;
        opportunity.UpdatedAtUtc = DateTime.UtcNow;
        await _opportunityRepo.UpdateAsync(opportunity);

        if (oldRating != rating)
        {
            AddHistory(opportunity.Id, organizationId, "DealUpdated", $"Rating:{oldRating}", $"Rating:{rating}", changedByUserId);
            await _context.SaveChangesAsync();
        }

        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return MapToResponse(saved!);
    }

    /// <summary>
    /// Append a history row to the in-memory change tracker. Caller must
    /// SaveChangesAsync afterwards to persist (or rely on the repo's save).
    /// </summary>
    private void AddHistory(Guid opportunityId, int organizationId, string type, string? oldValue, string? newValue, int changedByUserId)
    {
        _context.OpportunityHistories.Add(new OpportunityHistory
        {
            Id = Guid.NewGuid(),
            OpportunityId = opportunityId,
            OrganizationId = organizationId,
            Type = type,
            OldValue = Truncate(oldValue, 500),
            NewValue = Truncate(newValue, 500),
            ChangedByUserId = changedByUserId == 0 ? null : changedByUserId,
            CreatedAtUtc = DateTime.UtcNow,
        });
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? value : (value.Length <= max ? value : value[..max]);

    public async Task<OpportunityResponse?> ReassignAsync(Guid id, int newOwnerUserId, string? reason, int reassignedByUserId, int organizationId)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        if (opportunity.OwnerUserId == newOwnerUserId)
            throw new InvalidOperationException("Prospect is already assigned to this user.");

        // Verify the new owner belongs to the same organization
        var isMember = await _context.OrganizationMembers
            .AnyAsync(m => m.UserId == newOwnerUserId && m.OrganizationId == organizationId);
        if (!isMember)
            throw new InvalidOperationException("The target user is not a member of this organization.");

        var previousOwnerId = opportunity.OwnerUserId;

        // Log reassignment history
        var history = new ProspectReassignmentHistory
        {
            OpportunityId = opportunity.Id,
            OrganizationId = organizationId,
            FromUserId = previousOwnerId,
            ToUserId = newOwnerUserId,
            ReassignedByUserId = reassignedByUserId,
            Reason = reason
        };
        _context.ProspectReassignmentHistories.Add(history);

        // Update owner
        opportunity.OwnerUserId = newOwnerUserId;
        opportunity.UpdatedAtUtc = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        await _chat.NotifyDealOwnerAsync(saved!.OwnerUser, saved, "Deal reassigned to you");
        return MapToResponse(saved!);
    }

    public async Task<OpportunityResponse?> ReleaseAsync(Guid id, int releasedByUserId, int organizationId, string? reason = null)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        if (opportunity.Status == "Won" || opportunity.Status == "Lost")
            throw new InvalidOperationException("Closed deals (Won / Lost) cannot be released.");

        if (opportunity.IsReleased) return MapToResponse(opportunity); // already released — no-op

        opportunity.IsReleased = true;
        opportunity.UpdatedAtUtc = DateTime.UtcNow;

        _context.OpportunityHistories.Add(new OpportunityHistory
        {
            Id = Guid.NewGuid(),
            OpportunityId = opportunity.Id,
            OrganizationId = organizationId,
            Type = "DealReleased",
            OldValue = $"OwnerUserId:{opportunity.OwnerUserId}",
            NewValue = string.IsNullOrWhiteSpace(reason) ? "Released to org" : Truncate($"Released: {reason}", 500),
            ChangedByUserId = releasedByUserId,
            CreatedAtUtc = DateTime.UtcNow,
        });

        await _context.SaveChangesAsync();
        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<OpportunityResponse?> ClaimAsync(Guid id, int claimingUserId, int organizationId)
    {
        var opportunity = await _opportunityRepo.GetByIdAsync(id, organizationId);
        if (opportunity == null) return null;

        if (!opportunity.IsReleased)
            throw new InvalidOperationException("This deal is not currently released.");

        // Claimer must be a non-disabled member of the same org. The tenant
        // gate above already proved the deal belongs to this org; this check
        // proves the user is a current member rather than (say) a former one.
        var isMember = await _context.OrganizationMembers
            .AnyAsync(m => m.UserId == claimingUserId
                && m.OrganizationId == organizationId
                && !m.User.IsDisabled);
        if (!isMember)
            throw new InvalidOperationException("You are not an active member of this organization.");

        var previousOwnerId = opportunity.OwnerUserId;

        // Treat a claim as a reassignment for audit purposes — same shape as
        // the manual Reassign action so the reassignment-history surface keeps
        // a complete record of who held the deal when.
        _context.ProspectReassignmentHistories.Add(new ProspectReassignmentHistory
        {
            OpportunityId = opportunity.Id,
            OrganizationId = organizationId,
            FromUserId = previousOwnerId,
            ToUserId = claimingUserId,
            ReassignedByUserId = claimingUserId, // self-claim
            Reason = "Claimed from released pool",
        });

        _context.OpportunityHistories.Add(new OpportunityHistory
        {
            Id = Guid.NewGuid(),
            OpportunityId = opportunity.Id,
            OrganizationId = organizationId,
            Type = "DealClaimed",
            OldValue = $"OwnerUserId:{previousOwnerId}",
            NewValue = $"OwnerUserId:{claimingUserId}",
            ChangedByUserId = claimingUserId,
            CreatedAtUtc = DateTime.UtcNow,
        });

        opportunity.OwnerUserId = claimingUserId;
        opportunity.IsReleased = false;
        opportunity.UpdatedAtUtc = DateTime.UtcNow;

        await _context.SaveChangesAsync();
        var saved = await _opportunityRepo.GetByIdAsync(id, organizationId);
        return MapToResponse(saved!);
    }

    public async Task<List<ReassignmentHistoryResponse>> GetReassignmentHistoryAsync(Guid opportunityId, int organizationId)
    {
        return await _context.ProspectReassignmentHistories
            .Where(r => r.OpportunityId == opportunityId && r.OrganizationId == organizationId)
            .Include(r => r.FromUser)
            .Include(r => r.ToUser)
            .Include(r => r.ReassignedByUser)
            .OrderByDescending(r => r.ReassignedAtUtc)
            .Select(r => new ReassignmentHistoryResponse
            {
                Id = r.Id,
                OpportunityId = r.OpportunityId,
                FromUserId = r.FromUserId,
                FromUserName = r.FromUser.FirstName + " " + r.FromUser.LastName,
                ToUserId = r.ToUserId,
                ToUserName = r.ToUser.FirstName + " " + r.ToUser.LastName,
                ReassignedByUserId = r.ReassignedByUserId,
                ReassignedByUserName = r.ReassignedByUser.FirstName + " " + r.ReassignedByUser.LastName,
                Reason = r.Reason,
                ReassignedAtUtc = r.ReassignedAtUtc
            })
            .ToListAsync();
    }

    // ── helpers ───────────────────────────────────────────────────────────

    /// <summary>
    /// Coerce the incoming request into a clean list of items, dropping rows that have
    /// no name. If the caller didn't supply an Items list at all but did supply a legacy
    /// Item string, return null so the update path knows not to touch child rows.
    /// </summary>
    private static List<OpportunityItemDTO> NormalizeIncomingItems(List<OpportunityItemDTO>? items, string? legacyItem)
    {
        if (items != null && items.Count > 0)
        {
            return items
                .Where(i => !string.IsNullOrWhiteSpace(i.ItemName))
                .Select(i => new OpportunityItemDTO
                {
                    Id = i.Id,
                    ItemName = i.ItemName.Trim(),
                    Quantity = i.Quantity,
                    Price = i.Price
                })
                .ToList();
        }

        // Caller only sent the legacy single Item string — synthesize a single child item
        // so downstream code uniformly works with the list.
        if (!string.IsNullOrWhiteSpace(legacyItem))
        {
            return new List<OpportunityItemDTO>
            {
                new() { ItemName = legacyItem.Trim(), Quantity = 1, Price = 0 }
            };
        }

        return new List<OpportunityItemDTO>();
    }

    /// <summary>
    /// When saving, prefer Items over the legacy Item. If exactly one item was sent,
    /// sync it back into the Item column so older clients still see something sensible.
    /// </summary>
    private static string ResolveLegacyItemColumn(List<OpportunityItemDTO> items, string? legacyItem)
    {
        if (items.Count == 1) return items[0].ItemName;
        if (items.Count > 1)  return string.Join(", ", items.Select(i => i.ItemName));
        return legacyItem ?? string.Empty;
    }

    /// <summary>
    /// Per-opportunity item-count rule, derived from the org's OrganizationType
    /// (the former BusinessType axis was folded into this on 2026-06-17):
    ///   REALTY → exactly one item (one property/unit per deal);
    ///   GENERAL / MANUFACTURING / unset → one or more items.
    /// </summary>
    private static void EnforceItemRules(string? organizationType, List<OpportunityItemDTO> items, string? legacyItem)
    {
        var hasLegacy = !string.IsNullOrWhiteSpace(legacyItem);

        if (string.Equals(organizationType, OrganizationTypes.Realty, StringComparison.OrdinalIgnoreCase))
        {
            if (items.Count > 1)
                throw new InvalidOperationException("Realty opportunities can only have one item.");

            if (items.Count == 0 && !hasLegacy)
                throw new InvalidOperationException("Realty opportunity must have one item.");
        }
        else
        {
            // GENERAL / MANUFACTURING (and legacy orgs that haven't set a type
            // yet) allow multiple line items; at least one is required.
            if (items.Count == 0 && !hasLegacy)
                throw new InvalidOperationException("An opportunity must have at least one item.");
        }
    }

    // ──── Convert to Dispatch (Movere handoff) ────

    public async Task<ConvertToDispatchResponse> ConvertToDispatchAsync(
        int organizationId, int currentUserId, Guid id, bool force, CancellationToken ct)
    {
        var deal = await _opportunityRepo.GetByIdAsync(id, organizationId)
            ?? throw new KeyNotFoundException("Deal not found.");

        if (!string.Equals(deal.Status, "Won", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only Won deals can be converted to a dispatch.");

        if (deal.PersonId is null)
            throw new InvalidOperationException("Deal has no contact — assign a contact before dispatching.");

        // Idempotency — short-circuit unless the caller explicitly forces a re-push.
        if (!force && deal.ConvertedToDispatchAtUtc.HasValue && deal.RemoteDispatchId.HasValue)
        {
            return new ConvertToDispatchResponse
            {
                Ok = true,
                AlreadyConverted = true,
                RemoteDispatchId = deal.RemoteDispatchId,
                ConvertedAtUtc = deal.ConvertedToDispatchAtUtc,
            };
        }

        var connection = await _connectionRepo.GetActiveMovereConnectionAsync(organizationId, ct)
            ?? throw new InvalidOperationException("No active Movere connection. Pair with a Movere workspace first.");
        if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
            throw new InvalidOperationException("This Movere connection has no outbound key stored. Revoke and re-pair.");

        var outboundKey = _crypto.Unprotect(connection.OutboundKeyCiphertext);

        var payload = BuildDispatchSnapshot(deal, organizationId);
        var result = await _remote.SendDispatchAsync(
            connection.RemoteSystem, connection.RemoteFunctionsUrl, outboundKey, payload, ct);

        if (!result.Ok || result.RemoteDispatchId is null)
        {
            throw new InvalidOperationException(
                $"Movere rejected the dispatch ({result.StatusCode}): {result.Error ?? "unknown error"}");
        }

        var now = DateTime.UtcNow;
        deal.ConvertedToDispatchAtUtc = now;
        deal.RemoteDispatchId = result.RemoteDispatchId;
        deal.UpdatedAtUtc = now;
        await _context.SaveChangesAsync(ct);

        return new ConvertToDispatchResponse
        {
            Ok = true,
            AlreadyConverted = false,
            RemoteDispatchId = result.RemoteDispatchId,
            ConvertedAtUtc = now,
        };
    }

    /// <summary>Builds the <c>deal.won</c> snapshot envelope sent to Movere's
    /// <c>receive-dispatch</c> route. Mirrors the PDMS reservation snapshot
    /// shape (see Skills/connectiontoacs.md).</summary>
    private static object BuildDispatchSnapshot(Opportunity d, int crmOrgId) => new
    {
        kind = "deal.won",
        schemaVersion = 1,
        source = new { crmOrgId, crmOpportunityId = d.Id },
        deal = new
        {
            name = d.Name,
            description = d.Description,
            status = d.Status,
            amount = d.Amount,
            rating = d.Rating,
            expectedCloseDateUtc = d.ExpectedCloseDateUtc,
            agent = new
            {
                id = d.OwnerUserId,
                name = FullName(d.OwnerUser),
                email = d.OwnerUser?.Email ?? string.Empty,
            },
            items = d.OpportunityItems?.Select(i => new
            {
                itemName = i.ItemName,
                quantity = i.Quantity,
                price = i.Price,
                lineTotal = i.Quantity * i.Price,
            }).ToList() ?? new(),
        },
        client = new
        {
            displayName = $"{d.Person?.FirstName} {d.Person?.LastName}".Trim(),
            personId = d.PersonId,
            email = d.Person?.Email,
            phone = d.Person?.Phone,
            companyName = d.Person?.CompanyName,
        },
    };

    private static string FullName(User? u) =>
        u is null ? string.Empty : $"{u.FirstName} {u.LastName}".Trim();

    internal static OpportunityResponse MapToResponse(Opportunity opportunity)
    {
        // Backward-compat read: if no child items but the legacy Item column has a value,
        // synthesize a single-item list so all clients can read uniformly from Items.
        var items = opportunity.OpportunityItems?
            .Select(i => new OpportunityItemDTO
            {
                Id = i.Id,
                ItemName = i.ItemName,
                Quantity = i.Quantity,
                Price = i.Price
            })
            .ToList() ?? new List<OpportunityItemDTO>();

        if (items.Count == 0 && !string.IsNullOrWhiteSpace(opportunity.Item))
        {
            items.Add(new OpportunityItemDTO
            {
                ItemName = opportunity.Item,
                Quantity = 1,
                Price = 0
            });
        }

        return new OpportunityResponse
        {
            Id = opportunity.Id,
            OrganizationId = opportunity.OrganizationId,
            OwnerUserId = opportunity.OwnerUserId,
            OwnerUserName = opportunity.OwnerUser != null
                ? $"{opportunity.OwnerUser.FirstName} {opportunity.OwnerUser.LastName}".Trim()
                : null,
            Name = opportunity.Name,
            Description = opportunity.Description,
            Item = opportunity.Item,
            Items = items,
            Amount = opportunity.Amount,
            ExpectedCloseDateUtc = opportunity.ExpectedCloseDateUtc,
            Status = opportunity.Status,
            Rating = opportunity.Rating,
            SalesStageId = opportunity.SalesStageId,
            SalesStageName = opportunity.SalesStageNav?.Name,
            CloseReason = opportunity.CloseReason,
            PersonId = opportunity.PersonId,
            PersonName = opportunity.Person != null
                ? $"{opportunity.Person.FirstName} {opportunity.Person.LastName}"
                : null,
            PersonCompanyName = opportunity.Person?.CompanyName,
            IsReleased = opportunity.IsReleased,
            ConvertedToDispatchAtUtc = opportunity.ConvertedToDispatchAtUtc,
            RemoteDispatchId = opportunity.RemoteDispatchId,
            TradingSalesOrderId = opportunity.TradingSalesOrderId,
            TradingSalesOrderNo = opportunity.TradingSalesOrderNo,
            TradingSalesOrderAtUtc = opportunity.TradingSalesOrderAtUtc,
            TradingSoApprovedStatus = opportunity.TradingSoApprovedStatus,
            TradingSoApprovedAtUtc = opportunity.TradingSoApprovedAtUtc,
            TradingSoApprovalNotifiedAtUtc = opportunity.TradingSoApprovalNotifiedAtUtc,
            CreatedAtUtc = opportunity.CreatedAtUtc,
            UpdatedAtUtc = opportunity.UpdatedAtUtc
        };
    }
}
