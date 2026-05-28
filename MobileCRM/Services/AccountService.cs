using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Services;

/// <summary>
/// Account self-service: disable + re-enable via emailed verification code.
/// Login blocking lives in <see cref="AuthService"/>; system-wide filtering
/// of disabled users lives wherever members/sales-reps are listed.
/// </summary>
public class AccountService : IAccountService
{
    private readonly AppDbContext _db;
    private readonly IEmailService _email;
    private readonly ILogger<AccountService> _logger;

    public AccountService(AppDbContext db, IEmailService email, ILogger<AccountService> logger)
    {
        _db = db;
        _email = email;
        _logger = logger;
    }

    public async Task DisableAsync(int userId)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId)
            ?? throw new KeyNotFoundException("User not found.");

        if (user.IsDisabled) return; // idempotent — already disabled

        user.IsDisabled = true;
        user.DisabledDate = DateTime.UtcNow;
        user.UpdatedAt = DateTime.UtcNow;

        // Cut active push tokens so the disabled user stops receiving FCM
        // notifications immediately. Reuses the existing DevicePushTokens
        // table — no schema change.
        var pushTokens = _db.DevicePushTokens.Where(t => t.UserId == userId);
        _db.DevicePushTokens.RemoveRange(pushTokens);

        await _db.SaveChangesAsync();
    }

    public async Task RequestEnableAsync(string email)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized)) return; // generic success — no leak

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalized);
        // Only issue a code for known + currently-disabled accounts. Caller
        // gets a generic success message either way (security rule §6).
        if (user == null || !user.IsDisabled) return;

        // Invalidate any prior outstanding codes — only the latest one wins.
        var prior = _db.AccountEnableRequests
            .Where(r => r.UserId == user.Id && !r.IsUsed);
        await prior.ForEachAsync(r => r.IsUsed = true);

        var code = GenerateNumericCode();
        var entry = new AccountEnableRequest
        {
            UserId = user.Id,
            CodeHash = BCrypt.Net.BCrypt.HashPassword(code),
            ExpirationDate = DateTime.UtcNow.AddMinutes(15),
            IsUsed = false,
            CreatedDate = DateTime.UtcNow,
        };
        _db.AccountEnableRequests.Add(entry);
        await _db.SaveChangesAsync();

        try
        {
            await _email.SendAccountEnableCodeAsync(user.Email, user.FirstName, code);
        }
        catch (Exception ex)
        {
            // Don't surface the email failure to the caller — they already
            // got the generic "if the account exists..." response. Log so
            // ops can spot SMTP/Firebase outages.
            _logger.LogError(ex, "Failed to send account re-enable code to user {UserId}", user.Id);
        }
    }

    public async Task VerifyEnableAsync(string email, string code)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(normalized) || string.IsNullOrWhiteSpace(code))
        {
            throw new InvalidOperationException("Invalid verification code.");
        }

        var user = await _db.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == normalized)
            ?? throw new InvalidOperationException("Invalid verification code.");

        if (!user.IsDisabled)
        {
            // Account already enabled — treat as success so a stale code
            // tap doesn't read as an error to the user.
            return;
        }

        // Latest unused, non-expired row only — earlier codes were marked
        // used at issue time, but check expiration here too.
        var entry = await _db.AccountEnableRequests
            .Where(r => r.UserId == user.Id && !r.IsUsed)
            .OrderByDescending(r => r.CreatedDate)
            .FirstOrDefaultAsync()
            ?? throw new InvalidOperationException("Invalid or expired verification code.");

        if (entry.ExpirationDate < DateTime.UtcNow)
        {
            throw new InvalidOperationException("Invalid or expired verification code.");
        }

        if (!BCrypt.Net.BCrypt.Verify(code.Trim(), entry.CodeHash))
        {
            throw new InvalidOperationException("Invalid or expired verification code.");
        }

        entry.IsUsed = true;
        user.IsDisabled = false;
        user.DisabledDate = null;
        user.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync();
    }

    private static string GenerateNumericCode()
    {
        // 6-digit, zero-padded. RandomNumberGenerator gives us cryptographic
        // randomness without having to roll modulo bias logic.
        var buffer = new byte[4];
        System.Security.Cryptography.RandomNumberGenerator.Fill(buffer);
        var value = BitConverter.ToUInt32(buffer, 0) % 1_000_000U;
        return value.ToString("D6");
    }
}
