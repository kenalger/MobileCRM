using System.Net.Http.Json;
using System.Text.Json;
using MobileCRM.DTOs.Connections;
using MobileCRM.DTOs.Inventory;

namespace MobileCRM.Services.Connections;

public class RemoteConnectionClient : IRemoteConnectionClient
{
    private const string HeaderConnectionKey = "X-Connection-Key";

    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<RemoteConnectionClient> _logger;

    public RemoteConnectionClient(IHttpClientFactory httpFactory, ILogger<RemoteConnectionClient> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
    }

    private HttpClient Client() => _httpFactory.CreateClient("Connections");

    // Function name resolution. PDMS exposes Edge Functions at base + "/<name>";
    // future systems may differ — keep the mapping here so callers stay agnostic.
    private static string PathFor(string remoteSystem, string action) =>
        (remoteSystem.ToUpperInvariant(), action) switch
        {
            ("PDMS", "confirm")        => "confirm-connection",
            ("PDMS", "revoke")         => "revoke-connection",
            ("PDMS", "rotate")         => "rotate-keys",
            ("PDMS", "ingest")             => "ingest",
            ("PDMS", "dump-inventory")     => "dump-inventory",
            ("PDMS", "receive-reservation") => "receive-reservation",
            // Movere is a Next.js app — connection endpoints are API routes
            // under /api/connections, not Supabase Edge Function slugs.
            ("MOVERE", "confirm")          => "api/connections/confirm",
            ("MOVERE", "revoke")           => "api/connections/revoke",
            ("MOVERE", "rotate")           => "api/connections/rotate",
            ("MOVERE", "ingest")           => "api/connections/ingest",
            ("MOVERE", "receive-dispatch") => "api/connections/receive-dispatch",
            _ => throw new InvalidOperationException($"Unsupported remote system / action: {remoteSystem}/{action}")
        };

    public async Task<RemoteConfirmResult> ConfirmAsync(
        string remoteSystem, string remoteFunctionsUrl, ConfirmConnectionRequest payload, CancellationToken ct)
    {
        var url = Combine(remoteFunctionsUrl, PathFor(remoteSystem, "confirm"));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload),
            };
            using var resp = await Client().SendAsync(req, ct);
            var status = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                return new RemoteConfirmResult { Ok = false, StatusCode = status, Error = Trim(body) };
            }
            var response = await resp.Content.ReadFromJsonAsync<ConfirmConnectionResponse>(cancellationToken: ct);
            return new RemoteConfirmResult { Ok = true, StatusCode = status, Response = response };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Confirm call to {Remote} {Url} failed", remoteSystem, url);
            return new RemoteConfirmResult { Ok = false, StatusCode = 0, Error = ex.Message };
        }
    }

    public async Task<RemoteSimpleResult> RevokeAsync(
        string remoteSystem, string remoteFunctionsUrl, string outboundKey, CancellationToken ct) =>
        await PostSigned(remoteSystem, remoteFunctionsUrl, "revoke", outboundKey, payload: new { revoke = true }, ct);

    public async Task<RemoteSimpleResult> RotateAsync(
        string remoteSystem, string remoteFunctionsUrl, string outboundKey, string newRemoteOutboundKey, CancellationToken ct) =>
        await PostSigned(remoteSystem, remoteFunctionsUrl, "rotate", outboundKey,
            payload: new { newOutboundKey = newRemoteOutboundKey }, ct);

    public async Task<RemoteSimpleResult> IngestAsync(
        string remoteSystem, string remoteFunctionsUrl, string outboundKey, object payload, CancellationToken ct) =>
        await PostSigned(remoteSystem, remoteFunctionsUrl, "ingest", outboundKey, payload, ct);

    public async Task<RemoteInventoryDumpResult> DumpInventoryAsync(
        string remoteSystem, string remoteFunctionsUrl, string outboundKey, CancellationToken ct)
    {
        var url = Combine(remoteFunctionsUrl, PathFor(remoteSystem, "dump-inventory"));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(new { }),
            };
            req.Headers.Add(HeaderConnectionKey, outboundKey);
            using var resp = await Client().SendAsync(req, ct);
            var status = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                return new RemoteInventoryDumpResult { Ok = false, StatusCode = status, Error = Trim(body) };
            }
            // PDMS wraps the snapshot under { ok: true, snapshot: {...} }.
            var envelope = await resp.Content.ReadFromJsonAsync<DumpEnvelope>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct);
            if (envelope?.Snapshot is null)
            {
                return new RemoteInventoryDumpResult { Ok = false, StatusCode = status, Error = "Missing snapshot in response" };
            }
            return new RemoteInventoryDumpResult { Ok = true, StatusCode = status, Snapshot = envelope.Snapshot };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "DumpInventory call to {Remote} {Url} failed", remoteSystem, url);
            return new RemoteInventoryDumpResult { Ok = false, StatusCode = 0, Error = ex.Message };
        }
    }

    private class DumpEnvelope
    {
        public bool Ok { get; set; }
        public InventorySnapshotPayload? Snapshot { get; set; }
    }

    public async Task<RemoteReservationPushResult> SendReservationAsync(
        string remoteSystem, string remoteFunctionsUrl, string outboundKey, object payload, CancellationToken ct)
    {
        var url = Combine(remoteFunctionsUrl, PathFor(remoteSystem, "receive-reservation"));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload),
            };
            req.Headers.Add(HeaderConnectionKey, outboundKey);
            using var resp = await Client().SendAsync(req, ct);
            var status = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                return new RemoteReservationPushResult { Ok = false, StatusCode = status, Error = Trim(body) };
            }
            var envelope = await resp.Content.ReadFromJsonAsync<ReservationPushEnvelope>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct);
            return new RemoteReservationPushResult
            {
                Ok = envelope?.Ok ?? false,
                StatusCode = status,
                RemoteReservationId = envelope?.ReservationId,
                RemoteClientId = envelope?.ClientId,
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SendReservation call to {Remote} {Url} failed", remoteSystem, url);
            return new RemoteReservationPushResult { Ok = false, StatusCode = 0, Error = ex.Message };
        }
    }

    private class ReservationPushEnvelope
    {
        public bool Ok { get; set; }
        public Guid? ReservationId { get; set; }
        public Guid? ClientId { get; set; }
    }

    public async Task<RemoteDispatchPushResult> SendDispatchAsync(
        string remoteSystem, string remoteFunctionsUrl, string outboundKey, object payload, CancellationToken ct)
    {
        var url = Combine(remoteFunctionsUrl, PathFor(remoteSystem, "receive-dispatch"));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload),
            };
            req.Headers.Add(HeaderConnectionKey, outboundKey);
            using var resp = await Client().SendAsync(req, ct);
            var status = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                return new RemoteDispatchPushResult { Ok = false, StatusCode = status, Error = Trim(body) };
            }
            var envelope = await resp.Content.ReadFromJsonAsync<DispatchPushEnvelope>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct);
            return new RemoteDispatchPushResult
            {
                Ok = envelope?.Ok ?? false,
                StatusCode = status,
                RemoteDispatchId = envelope?.DispatchId,
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "SendDispatch call to {Remote} {Url} failed", remoteSystem, url);
            return new RemoteDispatchPushResult { Ok = false, StatusCode = 0, Error = ex.Message };
        }
    }

    private class DispatchPushEnvelope
    {
        public bool Ok { get; set; }
        public Guid? DispatchId { get; set; }
    }

    private async Task<RemoteSimpleResult> PostSigned(
        string remoteSystem, string remoteFunctionsUrl, string action, string outboundKey, object payload, CancellationToken ct)
    {
        var url = Combine(remoteFunctionsUrl, PathFor(remoteSystem, action));
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(payload),
            };
            req.Headers.Add(HeaderConnectionKey, outboundKey);
            using var resp = await Client().SendAsync(req, ct);
            var status = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                return new RemoteSimpleResult { Ok = false, StatusCode = status, Error = Trim(body) };
            }
            return new RemoteSimpleResult { Ok = true, StatusCode = status };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "{Action} call to {Remote} {Url} failed", action, remoteSystem, url);
            return new RemoteSimpleResult { Ok = false, StatusCode = 0, Error = ex.Message };
        }
    }

    private static string Combine(string baseUrl, string path)
    {
        var trimmed = baseUrl.TrimEnd('/');
        return $"{trimmed}/{path}";
    }

    private static string Trim(string s) => s.Length > 500 ? s[..500] : s;
}
