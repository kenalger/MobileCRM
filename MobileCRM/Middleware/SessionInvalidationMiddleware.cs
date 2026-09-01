using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using MobileCRM.Data;
using MobileCRM.Services;

namespace MobileCRM.Middleware;

/// <summary>
/// Kills live sessions for accounts that have been disabled or suspended.
///
/// Why this exists: <see cref="CurrentUser.LoadFromPaylaloAsync"/> already
/// rejects disabled users mid-session, but <see cref="CurrentUser"/>'s legacy
/// claims path trusts the token wholesale and never checks. With
/// JwtSettings:ExpiryMinutes at 10080 (7 days), a user suspended today keeps
/// full access for a week on a legacy token. This closes that.
///
/// Registered between UseAuthentication() and UseAuthorization() so the
/// principal is populated but authorization hasn't run yet.
/// </summary>
public class SessionInvalidationMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IMemoryCache _cache;

    // Short TTL: bounds the worst case when the explicit eviction in
    // SuperAdminService can't reach a node (i.e. if this API is ever scaled
    // out). Single-instance, eviction makes suspension effectively instant.
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(60);

    // How often a user's LastSeenAtUtc is refreshed. 15 minutes is precise
    // enough to answer "active today / dormant for months" without adding a
    // write to every request.
    private static readonly TimeSpan LastSeenThrottle = TimeSpan.FromMinutes(15);

    // Auth + account-recovery endpoints return their own, more specific
    // errors (e.g. "suspended by an administrator", the re-enable flow).
    // Blanket-401ing them here would break those flows.
    private static readonly string[] ExemptPrefixes =
    {
        "/api/auth",
        "/api/account",
    };

    public SessionInvalidationMiddleware(RequestDelegate next, IMemoryCache cache)
    {
        _next = next;
        _cache = cache;
    }

    public static string CacheKey(int userId) => $"session-state:{userId}";

    public async Task InvokeAsync(HttpContext context, AppDbContext db)
    {
        if (context.User?.Identity?.IsAuthenticated != true || IsExempt(context.Request.Path))
        {
            await _next(context);
            return;
        }

        var currentUser = context.RequestServices.GetRequiredService<ICurrentUser>();
        await currentUser.LoadAsync(context.RequestAborted);

        // UserId 0 means the token didn't resolve to a CRM row. That's the
        // filters' business (they return 401 with their own message), not ours.
        if (currentUser.UserId == 0)
        {
            await _next(context);
            return;
        }

        var state = await GetSessionStateAsync(db, currentUser.UserId, context.RequestAborted);
        if (state == null)
        {
            await _next(context);
            return;
        }

        if (state.IsDisabled)
        {
            await WriteUnauthorized(
                context,
                state.DisabledBySuperAdmin ? "account_suspended" : "account_disabled",
                state.DisabledBySuperAdmin
                    ? "Your account has been suspended by an administrator. Please contact support."
                    : "Your account is disabled.");
            return;
        }

        if (state.SessionsInvalidAfterUtc is DateTime cutoff && IssuedBefore(context, cutoff))
        {
            await WriteUnauthorized(
                context,
                "session_invalidated",
                "Your session has ended. Please sign in again.");
            return;
        }

        // Maintenance lockout for everyone except super admins, who must stay
        // able to reach the panel that turns it back off.
        if (!state.IsSuperAdmin)
        {
            var maintenanceState = context.RequestServices.GetRequiredService<IMaintenanceState>();
            var maintenance = await maintenanceState.GetAsync(context.RequestAborted);
            if (maintenance.IsEnabled)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    error = "ServiceUnavailable",
                    code = "maintenance",
                    message = maintenance.Message
                        ?? "The system is temporarily unavailable for maintenance. Please try again shortly.",
                    scheduledEndUtc = maintenance.ScheduledEndUtc,
                }));
                return;
            }
        }

        await TouchLastSeenAsync(db, currentUser.UserId, context.RequestAborted);

        await _next(context);
    }

    /// <summary>
    /// Records that the user is active, at most once per
    /// <see cref="LastSeenThrottle"/>. This is the only activity signal that
    /// works for Paylalo-issued sessions, which never call AuthService.Login.
    ///
    /// The throttle is a cache marker rather than a read of the stored value,
    /// so the common path costs nothing — no extra query, no write.
    /// </summary>
    private async Task TouchLastSeenAsync(AppDbContext db, int userId, CancellationToken ct)
    {
        var throttleKey = $"last-seen-touched:{userId}";
        if (_cache.TryGetValue(throttleKey, out _)) return;

        // Mark first: two concurrent requests would otherwise both write.
        _cache.Set(throttleKey, true, LastSeenThrottle);

        try
        {
            // ExecuteSqlRaw rather than load-modify-save: no entity tracking,
            // one statement, and it can't collide with another writer's copy
            // of the same User row.
            await db.Database.ExecuteSqlRawAsync(
                "UPDATE \"Users\" SET \"LastSeenAtUtc\" = {0} WHERE \"Id\" = {1}",
                new object[] { DateTime.UtcNow, userId },
                ct);
        }
        catch (Exception)
        {
            // Activity tracking is diagnostic. It must never turn a working
            // request into a 500 — swallow and move on.
        }
    }

    private async Task<SessionState?> GetSessionStateAsync(AppDbContext db, int userId, CancellationToken ct)
    {
        if (_cache.TryGetValue<SessionState>(CacheKey(userId), out var cached))
        {
            return cached;
        }

        var state = await db.Users
            .Where(u => u.Id == userId)
            .Select(u => new SessionState(
                u.IsDisabled, u.DisabledBySuperAdmin, u.SessionsInvalidAfterUtc, u.IsSuperAdmin))
            .FirstOrDefaultAsync(ct);

        if (state != null)
        {
            _cache.Set(CacheKey(userId), state, CacheTtl);
        }

        return state;
    }

    /// <summary>
    /// True when the caller's token was issued before <paramref name="cutoff"/>.
    /// A token with no readable `iat` is treated as pre-cutoff (fail closed) —
    /// the holder just re-authenticates.
    /// </summary>
    private static bool IssuedBefore(HttpContext context, DateTime cutoff)
    {
        var raw = context.User.FindFirst("iat")?.Value;
        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unixSeconds))
        {
            return true;
        }

        var issuedAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;

        // `iat` has one-second resolution, so a token minted in the same second
        // as the cutoff can look stale by up to 999ms. Allow that much slack so
        // a fresh login immediately after a reinstate isn't rejected.
        return issuedAt < cutoff.AddSeconds(-1);
    }

    private static async Task WriteUnauthorized(HttpContext context, string code, string message)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            error = "Unauthorized",
            code,
            message
        }));
    }

    private static bool IsExempt(PathString path)
    {
        foreach (var prefix in ExemptPrefixes)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private sealed record SessionState(
        bool IsDisabled,
        bool DisabledBySuperAdmin,
        DateTime? SessionsInvalidAfterUtc,
        bool IsSuperAdmin);
}
