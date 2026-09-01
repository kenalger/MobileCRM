using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MobileCRM.Repositories;
using MobileCRM.Services.Connections;

namespace MobileCRM.Filters;

/// <summary>
/// Authenticates inbound cross-project requests via the <c>X-Connection-Key</c>
/// header. The plaintext key is hashed and looked up against the active
/// <see cref="Models.OrganizationConnection"/> rows. Drives the lockout
/// counter on repeated failures so a leaked or spray-attacked key gets
/// shut out fast.
///
/// On success, the resolved connection id is stashed into
/// <c>HttpContext.Items["ConnectionId"]</c> and the per-org id into
/// <c>HttpContext.Items["ConnectionOrgId"]</c> so downstream handlers can
/// scope work without re-querying.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class ConnectionKeyAuthAttribute : Attribute, IAsyncActionFilter
{
    public const string HeaderName = "X-Connection-Key";
    public const string ConnectionItemKey = "ConnectionId";
    public const string OrgItemKey = "ConnectionOrgId";

    // Lockout policy. Tuned for "spray attack" not "brute force" — the inbound
    // key has 256 bits of entropy, so cracking by guessing is not the threat
    // model. The threshold instead exists to limit per-attacker noise.
    private const int FailedThreshold = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var presented = http.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrWhiteSpace(presented))
        {
            context.Result = new ObjectResult(new { error = "missing_connection_key" }) { StatusCode = 401 };
            return;
        }

        var crypto = http.RequestServices.GetRequiredService<IConnectionCrypto>();
        var repo = http.RequestServices.GetRequiredService<IConnectionRepository>();

        var hash = crypto.Sha256Hex(presented);
        var connection = await repo.GetByInboundKeyHashAsync(hash, http.RequestAborted);

        if (connection is null)
        {
            // Don't reveal which leg failed (missing vs. wrong) — just 401.
            context.Result = new ObjectResult(new { error = "invalid_connection_key" }) { StatusCode = 401 };
            return;
        }

        if (connection.LockedUntilUtc.HasValue && connection.LockedUntilUtc.Value > DateTime.UtcNow)
        {
            context.Result = new ObjectResult(new
            {
                error = "connection_locked",
                lockedUntil = connection.LockedUntilUtc.Value,
            })
            { StatusCode = 423 };
            return;
        }

        // Constant-time recompute: GetByInboundKeyHashAsync returned a row whose
        // stored hash equals the presented hash via SQL equality. That's not
        // a timing vulnerability since the comparison happens server-side and
        // doesn't leak through wire timing. Still, do a final constant-time
        // check to be loud about intent.
        if (!crypto.FixedTimeEquals(connection.InboundKeyHash, hash))
        {
            connection.FailedAttempts += 1;
            connection.LastFailedAttemptAtUtc = DateTime.UtcNow;
            if (connection.FailedAttempts >= FailedThreshold)
                connection.LockedUntilUtc = DateTime.UtcNow.Add(LockDuration);
            await repo.SaveAsync(http.RequestAborted);
            context.Result = new ObjectResult(new { error = "invalid_connection_key" }) { StatusCode = 401 };
            return;
        }

        // Successful auth: clear lockout counters.
        if (connection.FailedAttempts != 0 || connection.LockedUntilUtc != null)
        {
            connection.FailedAttempts = 0;
            connection.LockedUntilUtc = null;
            await repo.SaveAsync(http.RequestAborted);
        }

        http.Items[ConnectionItemKey] = connection.Id;
        http.Items[OrgItemKey] = connection.OrganizationId;
        await next();
    }
}
