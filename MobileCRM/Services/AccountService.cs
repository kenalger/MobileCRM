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

        // This is a *self*-disable, so the re-enable-by-email flow stays open.
        // Set explicitly rather than relying on the column already being false:
        // a user who self-disables after a lifted suspension must not inherit
        // the stale flag and lock themselves out of their own recovery.
        user.DisabledBySuperAdmin = false;
        user.DisabledByUserId = null;
        user.SuspensionReason = null;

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

        // A super-admin suspension is not self-recoverable — otherwise the
        // suspended user simply requests a code and restores themselves,
        // making suspension unenforceable. No code, no email; the caller still
        // gets the same generic response so nothing is leaked.
        if (user.DisabledBySuperAdmin)
        {
            _logger.LogInformation(
                "Re-enable code requested for user {UserId}, but the account is suspended by a super admin. No code issued.",
                user.Id);
            return;
        }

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

        // Belt-and-braces with the RequestEnableAsync guard: even if the caller
        // holds a code issued before the suspension, it cannot lift one.
        if (user.DisabledBySuperAdmin)
        {
            throw new InvalidOperationException(
                "Your account has been suspended by an administrator. Please contact support.");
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
