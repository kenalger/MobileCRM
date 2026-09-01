using MobileCRM.DTOs.Connections;
using MobileCRM.DTOs.Inventory;

namespace MobileCRM.Services.Connections;

/// <summary>
/// HTTP client wrapper used to call the remote system's connection endpoints.
/// Currently only PDMS is wired in; the implementation routes by the
/// connection's <c>RemoteSystem</c> field.
/// </summary>
public interface IRemoteConnectionClient
{
    /// <summary>
    /// Call the originating side's confirm endpoint. Authenticated by the
    /// verification code embedded in the body (no connection key yet).
    /// </summary>
    Task<RemoteConfirmResult> ConfirmAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        ConfirmConnectionRequest payload,
        CancellationToken ct);

    /// <summary>Notify the remote that the connection is being revoked.</summary>
    Task<RemoteSimpleResult> RevokeAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        string outboundKey,
        CancellationToken ct);

    /// <summary>
    /// Push a new inbound key (from our side) to the remote so it can update
    /// its outbound key for us. Used by the "rotate inbound" flow.
    /// </summary>
    Task<RemoteSimpleResult> RotateAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        string outboundKey,
        string newRemoteOutboundKey,
        CancellationToken ct);

    /// <summary>Fire-and-forget audit payload (or domain payload) to the remote.</summary>
    Task<RemoteSimpleResult> IngestAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        string outboundKey,
        object payload,
        CancellationToken ct);

    /// <summary>
    /// Pull-direction counterpart to <see cref="IngestAsync"/>: ask the remote
    /// to dump its current inventory snapshot inline. Used when the local
    /// side is not publicly reachable (e.g. dev laptops behind NAT) and
    /// therefore can't receive a push.
    /// </summary>
    Task<RemoteInventoryDumpResult> DumpInventoryAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        string outboundKey,
        CancellationToken ct);

    /// <summary>
    /// Push an Approved reservation snapshot to the remote (currently PDMS's
    /// <c>receive-reservation</c> function). PDMS upserts the reservation +
    /// client and returns its local row id.
    /// </summary>
    Task<RemoteReservationPushResult> SendReservationAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        string outboundKey,
        object payload,
        CancellationToken ct);

    /// <summary>
    /// Push a Won deal snapshot to Movere's <c>receive-dispatch</c> route. Movere
    /// upserts a dispatch record (idempotent on the CRM deal id) and returns its
    /// local dispatch id. The manufacturing-only "Convert to Dispatch" flow.
    /// </summary>
    Task<RemoteDispatchPushResult> SendDispatchAsync(
        string remoteSystem,
        string remoteFunctionsUrl,
        string outboundKey,
        object payload,
        CancellationToken ct);
}

public class RemoteDispatchPushResult
{
    public bool Ok { get; set; }
    public int StatusCode { get; set; }
    public string? Error { get; set; }
    /// <summary>Movere's dispatch id (uuid) on success — null otherwise.</summary>
    public Guid? RemoteDispatchId { get; set; }
}

public class RemoteReservationPushResult
{
    public bool Ok { get; set; }
    public int StatusCode { get; set; }
    public string? Error { get; set; }
    /// <summary>PDMS's reservation id (uuid) on success — null otherwise.</summary>
    public Guid? RemoteReservationId { get; set; }
    /// <summary>PDMS's client id (uuid) on success — null otherwise.</summary>
    public Guid? RemoteClientId { get; set; }
}

public class RemoteConfirmResult
{
    public bool Ok { get; set; }
    public int StatusCode { get; set; }
    public string? Error { get; set; }
    public ConfirmConnectionResponse? Response { get; set; }
}

public class RemoteSimpleResult
{
    public bool Ok { get; set; }
    public int StatusCode { get; set; }
    public string? Error { get; set; }
}

public class RemoteInventoryDumpResult
{
    public bool Ok { get; set; }
    public int StatusCode { get; set; }
    public string? Error { get; set; }
    public InventorySnapshotPayload? Snapshot { get; set; }
}
