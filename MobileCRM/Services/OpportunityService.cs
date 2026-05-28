using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.DTOs.Common;
using MobileCRM.DTOs.Opportunities;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services;

public class OpportunityService : IOpportunityService
{
    private readonly IOpportunityRepository _opportunityRepo;
    private readonly AppDbContext _context;

    public OpportunityService(IOpportunityRepository opportunityRepo, AppDbContext context)
    {
        _opportunityRepo = opportunityRepo;
        _context = context;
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
        bool includeReleased = false,
        bool releasedOnly = false)
    {
        var (items, totalCount, totalAmount) = await _opportunityRepo.GetPagedAsync(
            organizationId, page, pageSize, search, ownerUserId, salesStageIds, statuses, ratings, ownerUserIds,
            includeReleased, releasedOnly);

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
        EnforceBusinessTypeRules(organization.BusinessType, normalizedItems, request.Item);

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
            ExpectedCloseDateUtc = request.ExpectedCloseDateUtc ?? DateTime.UtcNow.AddDays(30),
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
        return MapToResponse(saved!);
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
        EnforceBusinessTypeRules(organization.BusinessType, normalizedItems, request.Item);

        opportunity.Name = request.Name;
        opportunity.Description = request.Description;
        opportunity.Item = ResolveLegacyItemColumn(normalizedItems, request.Item);
        opportunity.Amount = request.Amount;
        opportunity.ExpectedCloseDateUtc = request.ExpectedCloseDateUtc;
        opportunity.Status = request.Status;
        opportunity.SalesStageId = request.SalesStageId;
        opportunity.CloseReason = request.CloseReason;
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

    private static void EnforceBusinessTypeRules(string businessType, List<OpportunityItemDTO> items, string? legacyItem)
    {
        var hasLegacy = !string.IsNullOrWhiteSpace(legacyItem);

        if (string.Equals(businessType, "Realty", StringComparison.OrdinalIgnoreCase))
        {
            if (items.Count > 1)
                throw new InvalidOperationException("Realty opportunities can only have one item.");

            if (items.Count == 0 && !hasLegacy)
                throw new InvalidOperationException("Realty opportunity must have one item.");
        }
        else if (string.Equals(businessType, "Trading", StringComparison.OrdinalIgnoreCase))
        {
            if (items.Count == 0 && !hasLegacy)
                throw new InvalidOperationException("Trading opportunity must have at least one item.");
        }
    }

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
            CreatedAtUtc = opportunity.CreatedAtUtc,
            UpdatedAtUtc = opportunity.UpdatedAtUtc
        };
    }
}
