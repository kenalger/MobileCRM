using MobileCRM.DTOs.Connections;
using MobileCRM.Models;
using MobileCRM.Repositories;

namespace MobileCRM.Services.Connections;

public class ConnectionService : IConnectionService
{
    // Verification codes are short-lived on purpose — the user is expected to
    // paste them within minutes of generation.
    private static readonly TimeSpan VerificationTtl = TimeSpan.FromMinutes(15);

    private readonly IConnectionRepository _repo;
    private readonly IConnectionCrypto _crypto;
    private readonly IRemoteConnectionClient _remote;
    private readonly IOrganizationRepository _orgRepo;
    private readonly ILogger<ConnectionService> _log;

    public ConnectionService(
        IConnectionRepository repo,
        IConnectionCrypto crypto,
        IRemoteConnectionClient remote,
        IOrganizationRepository orgRepo,
        ILogger<ConnectionService> log)
    {
        _repo = repo;
        _crypto = crypto;
        _remote = remote;
        _orgRepo = orgRepo;
        _log = log;
    }

    public async Task<List<ConnectionResponse>> ListAsync(int organizationId, CancellationToken ct)
    {
        var rows = await _repo.ListForOrgAsync(organizationId, ct);
        return rows.Select(Map).ToList();
    }

    public async Task<ConnectionWithSecretResponse> CreateAsync(
        int userId, int organizationId, CreateConnectionRequest request, CancellationToken ct)
    {
        // Our own public callback URL — needed inside the token so the remote
        // knows where to call us back. Surfaces a friendly error if ops forgot
        // to set MOBILECRM_PUBLIC_URL.
        var publicUrl = ResolveLocalConnectionsBaseUrl(strict: true);

        var org = await _orgRepo.GetByIdAsync(organizationId)
            ?? throw new InvalidOperationException("Organization not found.");

        var code = _crypto.GenerateVerificationCode();
        var hash = _crypto.Sha256Hex(code);

        var now = DateTime.UtcNow;
        var expiresAt = now.Add(VerificationTtl);

        var connection = new OrganizationConnection
        {
            OrganizationId = organizationId,
            // Until the remote confirms we don't know which system it is. We
            // leave RemoteSystem blank-ish and let confirm fill it in.
            RemoteSystem = "",
            RemoteFunctionsUrl = "", // remote tells us at confirm time
            Status = ConnectionStatuses.PendingOutbound,
            Direction = ConnectionDirections.Outbound,
            VerificationCodeHash = hash,
            VerificationCodeExpiresAtUtc = expiresAt,
            CreatedByUserId = userId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await _repo.AddAsync(connection, ct);

        var token = ConnectionTokenCodec.Encode(new ConnectionTokenPayload
        {
            v = ConnectionTokenCodec.CurrentVersion,
            sys = "CRM",
            org = organizationId.ToString(),
            name = org.Name,
            url = publicUrl,
            code = code,
            exp = new DateTimeOffset(expiresAt).ToUnixTimeSeconds(),
        });

        await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "create", 200,
            $"Token issued, expires {expiresAt:O}", ct);

        var res = (ConnectionWithSecretResponse)MapWithSecret(connection, new ConnectionWithSecretResponse());
        res.VerificationCode = code;
        res.ConnectionToken = token;
        return res;
    }

    public async Task<ConnectionResponse> AcceptAsync(
        int userId, int organizationId, AcceptConnectionRequest request, CancellationToken ct)
    {
        // Decode the token first — any error here is a user-fixable problem
        // (typo, expired token, etc.) and we want to surface it before we
        // touch the DB.
        var payload = ConnectionTokenCodec.Decode(request.ConnectionToken);
        if (string.Equals(payload.sys, "CRM", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This token was issued by another CRM instance, not PDMS. Connections between CRM instances are not supported.");

        var remoteSystem = RemoteSystems.Normalize(payload.sys)
            ?? throw new InvalidOperationException($"Token references unsupported system '{payload.sys}'.");

        // The accepting side issues:
        //   - keyForRemote → the remote stores it (encrypted) as ITS outbound key
        //     and uses it to call us. We keep only the hash + last 4.
        //   - We expect the remote's confirm response to give us OUR outbound key.
        var keyForRemote = _crypto.GenerateApiKey();

        var remoteUrl = payload.url.TrimEnd('/');
        var displayName = !string.IsNullOrWhiteSpace(request.RemoteName)
            ? request.RemoteName
            : payload.name;

        var now = DateTime.UtcNow;
        var connection = new OrganizationConnection
        {
            OrganizationId = organizationId,
            RemoteSystem = remoteSystem,
            RemoteName = displayName,
            RemoteFunctionsUrl = remoteUrl,
            Status = ConnectionStatuses.PendingInbound,
            Direction = ConnectionDirections.Inbound,
            InboundKeyHash = _crypto.Sha256Hex(keyForRemote),
            InboundKeyLastFour = _crypto.LastFour(keyForRemote),
            CreatedByUserId = userId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
        await _repo.AddAsync(connection, ct);

        // Talk to the remote (i.e. the originating side) so it can validate
        // our verification code and exchange keys.
        var orgName = (await _orgRepo.GetByIdAsync(organizationId))?.Name ?? "";
        var confirmPayload = new ConfirmConnectionRequest
        {
            VerificationCode = payload.code,
            RemoteSystem = "CRM",
            RemoteOrgId = organizationId.ToString(),
            RemoteName = orgName,
            RemoteFunctionsUrl = ResolveLocalConnectionsBaseUrl(),
            OutboundKey = keyForRemote, // i.e. the key the originating side should store and send back to us
        };

        var confirm = await _remote.ConfirmAsync(remoteSystem, connection.RemoteFunctionsUrl, confirmPayload, ct);

        if (!confirm.Ok || confirm.Response is null || string.IsNullOrEmpty(confirm.Response.OutboundKey))
        {
            connection.Status = ConnectionStatuses.Expired;
            connection.UpdatedAtUtc = DateTime.UtcNow;
            await _repo.SaveAsync(ct);
            await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "accept_failed",
                confirm.StatusCode, confirm.Error ?? "unknown", ct);
            throw new InvalidOperationException(
                $"Remote confirm failed ({confirm.StatusCode}): {confirm.Error ?? "no response"}");
        }

        connection.OutboundKeyCiphertext = _crypto.Protect(confirm.Response.OutboundKey);
        connection.RemoteOrgId = confirm.Response.LocalOrgId;
        connection.RemoteName  = string.IsNullOrWhiteSpace(connection.RemoteName)
            ? confirm.Response.LocalName : connection.RemoteName;
        connection.Status = ConnectionStatuses.Active;
        connection.ActivatedAtUtc = DateTime.UtcNow;
        connection.UpdatedAtUtc = connection.ActivatedAtUtc.Value;
        await _repo.SaveAsync(ct);

        await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "accept", 200,
            $"Paired with {connection.RemoteSystem}:{connection.RemoteOrgId}", ct);
        return Map(connection);
    }

    public async Task<ConfirmConnectionResponse> ConfirmAsync(ConfirmConnectionRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.VerificationCode))
            throw new InvalidOperationException("VerificationCode is required.");
        EnsureHttps(request.RemoteFunctionsUrl);

        var hash = _crypto.Sha256Hex(request.VerificationCode);
        var connection = await _repo.GetByVerificationHashAsync(hash, ct)
            ?? throw new KeyNotFoundException("Verification code not found or already used.");

        if (connection.VerificationCodeExpiresAtUtc.HasValue &&
            connection.VerificationCodeExpiresAtUtc.Value < DateTime.UtcNow)
        {
            connection.Status = ConnectionStatuses.Expired;
            connection.UpdatedAtUtc = DateTime.UtcNow;
            await _repo.SaveAsync(ct);
            await LogEventAsync(connection.Id, ConnectionDirections.Inbound, "confirm_expired", 410, null, ct);
            throw new InvalidOperationException("Verification code has expired.");
        }

        if (string.IsNullOrWhiteSpace(request.OutboundKey))
            throw new InvalidOperationException("OutboundKey is required.");

        // Two keys cross the wire in opposite directions:
        //   - request.OutboundKey (K_A) — generated by the acceptor; the
        //     acceptor expects us to send K_A when WE call THEM. We store it
        //     (encrypted) as our outbound and verify nothing locally with it.
        //   - keyForRemote (K_O) — generated here; the acceptor will store
        //     it and send it when calling US. We verify SHA256(K_O) on every
        //     inbound call, so that hash goes in inbound_key_hash.
        // Storing SHA256(K_A) here used to leave the pull direction
        // (acceptor → originator) unauthenticatable (401 invalid_connection_key).
        var keyForRemote = _crypto.GenerateApiKey();

        // The row was created with RemoteSystem blank — at create time we
        // don't know who'll redeem the token. Now we do.
        var remoteSystem = RemoteSystems.Normalize(request.RemoteSystem)
            ?? throw new InvalidOperationException($"Unsupported remote system '{request.RemoteSystem}'.");

        connection.RemoteSystem = remoteSystem;
        connection.RemoteOrgId = request.RemoteOrgId;
        connection.RemoteName = string.IsNullOrWhiteSpace(connection.RemoteName)
            ? request.RemoteName
            : connection.RemoteName;
        connection.RemoteFunctionsUrl = request.RemoteFunctionsUrl.TrimEnd('/');
        connection.InboundKeyHash = _crypto.Sha256Hex(keyForRemote);
        connection.InboundKeyLastFour = _crypto.LastFour(keyForRemote);
        connection.OutboundKeyCiphertext = _crypto.Protect(request.OutboundKey);
        connection.VerificationCodeHash = null; // burn the code
        connection.VerificationCodeExpiresAtUtc = null;
        connection.Status = ConnectionStatuses.Active;
        connection.ActivatedAtUtc = DateTime.UtcNow;
        connection.UpdatedAtUtc = connection.ActivatedAtUtc.Value;
        await _repo.SaveAsync(ct);

        await LogEventAsync(connection.Id, ConnectionDirections.Inbound, "confirm", 200,
            $"Paired with {request.RemoteSystem}:{request.RemoteOrgId}", ct);

        var org = await _orgRepo.GetByIdAsync(connection.OrganizationId);
        return new ConfirmConnectionResponse
        {
            LocalOrgId = connection.OrganizationId.ToString(),
            LocalName  = org?.Name ?? "",
            OutboundKey = keyForRemote,
            ActivatedAtUtc = connection.ActivatedAtUtc.Value,
        };
    }

    public async Task<ConnectionResponse> RevokeAsync(
        int organizationId, int connectionId, RevokeConnectionRequest request, CancellationToken ct)
    {
        var connection = await _repo.GetForOrgAsync(organizationId, connectionId, ct)
            ?? throw new KeyNotFoundException("Connection not found.");

        if (connection.Status == ConnectionStatuses.Revoked)
            return Map(connection); // idempotent

        // Best-effort notify remote. We don't fail the local revoke if the
        // remote is unreachable — the local row is the source of truth for
        // whether we'll honour incoming requests.
        if (!string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
        {
            try
            {
                var key = _crypto.Unprotect(connection.OutboundKeyCiphertext);
                var res = await _remote.RevokeAsync(connection.RemoteSystem, connection.RemoteFunctionsUrl, key, ct);
                await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "revoke_remote",
                    res.StatusCode, res.Ok ? "ok" : res.Error, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Remote revoke call failed for connection {ConnectionId}", connection.Id);
            }
        }

        connection.Status = ConnectionStatuses.Revoked;
        connection.RevokedAtUtc = DateTime.UtcNow;
        connection.UpdatedAtUtc = connection.RevokedAtUtc.Value;
        // Burn the secrets — even encrypted at rest, there's no reason to keep
        // them around for a revoked row.
        connection.OutboundKeyCiphertext = null;
        connection.InboundKeyHash = null;
        connection.VerificationCodeHash = null;
        connection.VerificationCodeExpiresAtUtc = null;
        await _repo.SaveAsync(ct);

        await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "revoke", 200, request.Reason, ct);
        return Map(connection);
    }

    public async Task<ConnectionWithSecretResponse> RotateKeysAsync(
        int organizationId, int connectionId, RotateKeysRequest request, CancellationToken ct)
    {
        var connection = await _repo.GetForOrgAsync(organizationId, connectionId, ct)
            ?? throw new KeyNotFoundException("Connection not found.");
        if (connection.Status != ConnectionStatuses.Active)
            throw new InvalidOperationException("Only active connections can be rotated.");

        var side = (request.Side ?? "inbound").ToLowerInvariant();

        if (side == "inbound")
        {
            // Generate a new key the remote should use when calling us. Push
            // it to the remote first; only persist the new hash on local if
            // the push succeeded — otherwise we'd lock the remote out.
            if (string.IsNullOrEmpty(connection.OutboundKeyCiphertext))
                throw new InvalidOperationException("Outbound key missing; cannot push rotation.");
            var outboundPlain = _crypto.Unprotect(connection.OutboundKeyCiphertext);
            var newInbound = _crypto.GenerateApiKey();
            var push = await _remote.RotateAsync(connection.RemoteSystem, connection.RemoteFunctionsUrl,
                outboundPlain, newInbound, ct);
            if (!push.Ok)
            {
                await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "rotate_push_failed",
                    push.StatusCode, push.Error, ct);
                throw new InvalidOperationException($"Remote rotate failed ({push.StatusCode}): {push.Error}");
            }
            connection.InboundKeyHash = _crypto.Sha256Hex(newInbound);
            connection.InboundKeyLastFour = _crypto.LastFour(newInbound);
            connection.UpdatedAtUtc = DateTime.UtcNow;
            await _repo.SaveAsync(ct);

            await LogEventAsync(connection.Id, ConnectionDirections.Outbound, "rotate_inbound", 200, null, ct);

            var res = (ConnectionWithSecretResponse)MapWithSecret(connection, new ConnectionWithSecretResponse());
            res.InboundKey = newInbound; // shown once to admin so they can re-share with remote ops
            return res;
        }
        else
        {
            // Outbound rotation isn't initiated locally — the remote does it.
            // Here we just refresh: ask the remote to issue a new outbound
            // key for us. Implemented as a separate inbound rotate from their
            // side; for now we expose the rotate-keys endpoint only for the
            // inbound side and document outbound rotation as remote-initiated.
            throw new InvalidOperationException(
                "Outbound rotation is initiated by the remote system. Ask the remote admin to rotate their inbound key for this connection.");
        }
    }

    public async Task<List<ConnectionEventResponse>> GetEventsAsync(int organizationId, int connectionId, int take, CancellationToken ct)
    {
        var connection = await _repo.GetForOrgAsync(organizationId, connectionId, ct)
            ?? throw new KeyNotFoundException("Connection not found.");
        var rows = await _repo.ListEventsAsync(connection.Id, take, ct);
        return rows.Select(r => new ConnectionEventResponse
        {
            Id = r.Id,
            Direction = r.Direction,
            EventType = r.EventType,
            StatusCode = r.StatusCode,
            Message = r.Message,
            CreatedAtUtc = r.CreatedAtUtc,
        }).ToList();
    }

    public async Task<bool> IngestAsync(int connectionId, string payloadSummary, CancellationToken ct)
    {
        await LogEventAsync(connectionId, ConnectionDirections.Inbound, "ingest", 200, payloadSummary, ct);
        return true;
    }

    public async Task UpdateOutboundKeyAsync(int organizationId, int connectionId, string newOutboundKey, CancellationToken ct)
    {
        var connection = await _repo.GetForOrgAsync(organizationId, connectionId, ct)
            ?? throw new KeyNotFoundException("Connection not found.");
        if (connection.Status != ConnectionStatuses.Active)
            throw new InvalidOperationException("Only active connections can rotate.");
        connection.OutboundKeyCiphertext = _crypto.Protect(newOutboundKey);
        connection.UpdatedAtUtc = DateTime.UtcNow;
        await _repo.SaveAsync(ct);
        await LogEventAsync(connection.Id, ConnectionDirections.Inbound, "rotate_outbound", 200, null, ct);
    }

    // ───────── helpers ─────────

    private static void EnsureHttps(string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("RemoteFunctionsUrl must use https://");
    }

    /// <summary>
    /// URL the remote should call back into. Pulled from
    /// <c>MOBILECRM_PUBLIC_URL</c>. Falls back to <c>https://localhost</c> for
    /// local dev (so the flow is testable with a tunnel). Pass <c>strict=true</c>
    /// when the value will be embedded in a token that goes out to a remote
    /// system — we throw a clear error instead of leaking the dev placeholder
    /// into a real pairing.
    /// </summary>
    private string ResolveLocalConnectionsBaseUrl(bool strict = false)
    {
        var cfg = Environment.GetEnvironmentVariable("MOBILECRM_PUBLIC_URL");
        if (string.IsNullOrWhiteSpace(cfg))
        {
            if (strict)
            {
                throw new InvalidOperationException(
                    "MOBILECRM_PUBLIC_URL environment variable is not set. " +
                    "Ops needs to set it to this CRM's public hostname (e.g. https://crm.example.com) " +
                    "before connection tokens can be issued.");
            }
            return "https://localhost/api/connections";
        }
        return $"{cfg.TrimEnd('/')}/api/connections";
    }

    /// <summary>
    /// Lightweight decode used by the frontend to render a confirmation
    /// preview before the user commits to accepting a token.
    /// </summary>
    public DecodedTokenResponse DecodeToken(string token)
    {
        var payload = ConnectionTokenCodec.Decode(token);
        return new DecodedTokenResponse
        {
            RemoteSystem = payload.sys,
            RemoteOrgId = payload.org,
            RemoteName = payload.name,
            RemoteFunctionsUrl = payload.url,
            ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(payload.exp).UtcDateTime,
        };
    }

    private async Task LogEventAsync(int connectionId, string direction, string eventType, int? statusCode, string? message, CancellationToken ct)
    {
        try
        {
            await _repo.AddEventAsync(new ConnectionEvent
            {
                OrganizationConnectionId = connectionId,
                Direction = direction,
                EventType = eventType,
                StatusCode = statusCode,
                Message = message is { Length: > 0 } ? (message.Length > 2000 ? message[..2000] : message) : null,
                CreatedAtUtc = DateTime.UtcNow,
            }, ct);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Failed to log connection event {EventType} for {ConnectionId}", eventType, connectionId);
        }
    }

    private static ConnectionResponse Map(OrganizationConnection c) =>
        (ConnectionResponse)MapWithSecret(c, new ConnectionResponse());

    private static ConnectionResponse MapWithSecret(OrganizationConnection c, ConnectionResponse target)
    {
        target.Id = c.Id;
        target.OrganizationId = c.OrganizationId;
        target.RemoteSystem = c.RemoteSystem;
        target.RemoteOrgId = c.RemoteOrgId;
        target.RemoteName = c.RemoteName;
        target.RemoteFunctionsUrl = c.RemoteFunctionsUrl;
        target.Status = c.Status;
        target.Direction = c.Direction;
        target.InboundKeyLastFour = c.InboundKeyLastFour;
        target.VerificationCodeExpiresAtUtc = c.VerificationCodeExpiresAtUtc;
        target.ActivatedAtUtc = c.ActivatedAtUtc;
        target.RevokedAtUtc = c.RevokedAtUtc;
        target.CreatedAtUtc = c.CreatedAtUtc;
        target.UpdatedAtUtc = c.UpdatedAtUtc;
        return target;
    }
}
