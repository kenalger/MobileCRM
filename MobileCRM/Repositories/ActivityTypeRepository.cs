using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class ActivityTypeRepository : IActivityTypeRepository
{
    private readonly AppDbContext _context;

    public ActivityTypeRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<ActivityType?> GetByIdAsync(int id, int organizationId)
    {
        return await _context.ActivityTypes
            .FirstOrDefaultAsync(a => a.Id == id && a.OrganizationId == organizationId);
    }

    public async Task<ActivityType?> GetByNameAsync(string name, int organizationId)
    {
        var n = name.Trim().ToLower();
        return await _context.ActivityTypes
            .FirstOrDefaultAsync(a => a.OrganizationId == organizationId && a.Name.ToLower() == n);
    }

    public async Task<List<ActivityType>> GetAllAsync(
        int organizationId, string? search = null, string? category = null, bool? isActive = null)
    {
        var query = _context.ActivityTypes.Where(a => a.OrganizationId == organizationId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.ToLower();
            query = query.Where(a =>
                a.Name.ToLower().Contains(term) ||
                (a.Category != null && a.Category.ToLower().Contains(term)));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var c = category.Trim().ToLower();
            query = query.Where(a => a.Category != null && a.Category.ToLower() == c);
        }

        if (isActive.HasValue)
            query = query.Where(a => a.IsActive == isActive.Value);

        return await query
            .OrderBy(a => a.SequenceNo)
            .ThenBy(a => a.Name)
            .ToListAsync();
    }

    public async Task<List<ActivityType>> GetActiveAsync(int organizationId)
    {
        return await _context.ActivityTypes
            .Where(a => a.OrganizationId == organizationId && a.IsActive)
            .OrderBy(a => a.SequenceNo)
            .ThenBy(a => a.Name)
            .ToListAsync();
    }

    public async Task<bool> ExistsByNameAsync(string name, int organizationId, int? excludeId = null)
    {
        var n = name.Trim().ToLower();
        var query = _context.ActivityTypes
            .Where(a => a.OrganizationId == organizationId && a.Name.ToLower() == n);

        if (excludeId.HasValue)
            query = query.Where(a => a.Id != excludeId.Value);

        return await query.AnyAsync();
    }

    public async Task<ActivityType> CreateAsync(ActivityType activityType)
    {
        _context.ActivityTypes.Add(activityType);
        await _context.SaveChangesAsync();
        return activityType;
    }

    public async Task<ActivityType> UpdateAsync(ActivityType activityType)
    {
        activityType.UpdatedDate = DateTime.UtcNow;
        _context.ActivityTypes.Update(activityType);
        await _context.SaveChangesAsync();
        return activityType;
    }

    public async Task<bool> AnyForOrganizationAsync(int organizationId)
    {
        return await _context.ActivityTypes.AnyAsync(a => a.OrganizationId == organizationId);
    }

    /// <summary>
    /// Seeds the three default activity types (Message, Call, Meeting) for an
    /// organization. Identity is the stable <see cref="ActivityType.Code"/>
    /// slug, so editing the display Name of a seeded default does not cause
    /// re-seeding (no duplicates). Also backfills Code on rows that match by
    /// legacy Name but have not yet been linked to a slug.
    /// </summary>
    public async Task SeedDefaultsAsync(int organizationId, int createdBy)
    {
        var defaults = new[]
        {
            new { Code = "message", Name = "Message", Category = "Communication", Sequence = 1 },
            new { Code = "call",    Name = "Call",    Category = "Communication", Sequence = 2 },
            new { Code = "meeting", Name = "Meeting", Category = "Engagement",    Sequence = 3 },
        };

        var existing = await _context.ActivityTypes
            .Where(a => a.OrganizationId == organizationId)
            .ToListAsync();

        var byCode = existing
            .Where(a => !string.IsNullOrEmpty(a.Code))
            .ToDictionary(a => a.Code!, a => a);
        var byName = existing
            .Where(a => string.IsNullOrEmpty(a.Code))
            .GroupBy(a => a.Name.ToLower())
            .ToDictionary(g => g.Key, g => g.First());

        var changed = false;
        foreach (var d in defaults)
        {
            // 1) Already seeded with this Code — nothing to do.
            if (byCode.ContainsKey(d.Code)) continue;

            // 2) Legacy row matches by Name but has no Code — backfill.
            if (byName.TryGetValue(d.Name.ToLower(), out var legacy))
            {
                legacy.Code = d.Code;
                legacy.IsSystemDefault = true;
                changed = true;
                continue;
            }

            // 3) Fresh seed — insert.
            _context.ActivityTypes.Add(new ActivityType
            {
                OrganizationId = organizationId,
                Code = d.Code,
                Name = d.Name,
                Category = d.Category,
                SequenceNo = d.Sequence,
                IsSystemDefault = true,
                IsActive = true,
                CreatedBy = createdBy,
                CreatedDate = DateTime.UtcNow,
            });
            changed = true;
        }

        if (changed)
        {
            await _context.SaveChangesAsync();
        }
    }
}
