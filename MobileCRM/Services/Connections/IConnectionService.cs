using MobileCRM.DTOs.Connections;

namespace MobileCRM.Services.Connections;

public interface IConnectionService
{
    Task<List<ConnectionResponse>> ListAsync(int organizationId, CancellationToken ct);

    Task<ConnectionWithSecretResponse> CreateAsync(
        int userId, int organizationId, CreateConnectionRequest request, CancellationToken ct);

    Task<ConnectionResponse> AcceptAsync(
        int userId, int organizationId, AcceptConnectionRequest request, CancellationToken ct);

    /// <summary>
    /// Server-to-server confirm handler. Validates the verification code,
    /// activates the local row, and returns the outbound key the caller
    /// should use when calling us. Called from the accepting side's runtime
    /// (i.e. PDMS calls this on the CRM API).
    /// </summary>
    Task<ConfirmConnectionResponse> ConfirmAsync(
        ConfirmConnectionRequest request, CancellationToken ct);

    Task<ConnectionResponse> RevokeAsync(
        int organizationId, int connectionId, RevokeConnectionRequest request, CancellationToken ct);

    Task<ConnectionWithSecretResponse> RotateKeysAsync(
        int organizationId, int connectionId, RotateKeysRequest request, CancellationToken ct);

    Task<List<ConnectionEventResponse>> GetEventsAsync(int organizationId, int connectionId, int take, CancellationToken ct);

    /// <summary>
    /// Inbound handler for the /ingest endpoint. Verifies the connection is
    /// active, logs the event, and returns ok. Domain consumers can extend
    /// this with feature-specific dispatch later.
    /// </summary>
    Task<bool> IngestAsync(int connectionId, string payloadSummary, CancellationToken ct);

    /// <summary>
    /// Inbound: the remote just rotated the key we use to call them. Store
    /// the new value encrypted, replacing the old ciphertext.
    /// </summary>
    Task UpdateOutboundKeyAsync(int organizationId, int connectionId, string newOutboundKey, CancellationToken ct);

    /// <summary>
    /// Decode a connection token without committing to anything. Used by the
    /// frontend to render a confirmation preview before accepting.
    /// </summary>
    DecodedTokenResponse DecodeToken(string token);
}
