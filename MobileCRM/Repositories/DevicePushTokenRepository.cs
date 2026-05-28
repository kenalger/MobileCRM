using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Repositories;

public class DevicePushTokenRepository : IDevicePushTokenRepository
{
    private readonly AppDbContext _context;

    public DevicePushTokenRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<DevicePushToken> UpsertAsync(int userId, int organizationId, string token, string platform)
    {
        var existing = await _context.DevicePushTokens.FirstOrDefaultAsync(t => t.Token == token);
        if (existing != null)
        {
            // Same physical device, possibly different user/org (e.g. logout + new login)
            existing.UserId = userId;
            existing.OrganizationId = organizationId;
            existing.Platform = platform;
            await _context.SaveChangesAsync();
            return existing;
        }

        var row = new DevicePushToken
        {
            UserId = userId,
            OrganizationId = organizationId,
            Token = token,
            Platform = platform,
            CreatedAtUtc = DateTime.UtcNow,
        };
        _context.DevicePushTokens.Add(row);
        await _context.SaveChangesAsync();
        return row;
    }

    public Task<List<DevicePushToken>> GetByUserAsync(int userId) =>
        _context.DevicePushTokens
            .Where(t => t.UserId == userId)
            .ToListAsync();

    public async Task<bool> DeleteByTokenAsync(string token)
    {
        var row = await _context.DevicePushTokens.FirstOrDefaultAsync(t => t.Token == token);
        if (row == null) return false;
        _context.DevicePushTokens.Remove(row);
        await _context.SaveChangesAsync();
        return true;
    }

    public async Task DeleteAllForUserAsync(int userId)
    {
        var rows = await _context.DevicePushTokens.Where(t => t.UserId == userId).ToListAsync();
        if (rows.Count == 0) return;
        _context.DevicePushTokens.RemoveRange(rows);
        await _context.SaveChangesAsync();
    }
}
