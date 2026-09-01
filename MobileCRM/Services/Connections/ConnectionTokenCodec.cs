using System.Text;
using System.Text.Json;

namespace MobileCRM.Services.Connections;

/// <summary>
/// Self-contained pairing token. Embeds everything the acceptor needs to pair:
///
///   - <c>sys</c>    source system ("CRM" or "PDMS")
///   - <c>org</c>    source org id (string; CRM ints are stringified)
///   - <c>name</c>   source org display name (optional)
///   - <c>url</c>    HTTPS callback base URL for the source system
///   - <c>code</c>   single-use verification secret (hashed at rest on the issuer)
///   - <c>exp</c>    UTC ISO-8601 expiry timestamp
///   - <c>v</c>      payload version (currently 1)
///
/// Wire format: <c>mhi_&lt;base64url(JSON)&gt;</c>. The token IS the secret —
/// `code` inside it is the bearer credential the acceptor presents to the
/// issuer's `/confirm` endpoint. URL / org / name are routing + display only
/// (no security claim is made about them — they're verified via the round-trip).
/// </summary>
public class ConnectionTokenPayload
{
    public int v { get; set; } = 1;
    public string sys { get; set; } = "";
    public string org { get; set; } = "";
    public string? name { get; set; }
    public string url { get; set; } = "";
    public string code { get; set; } = "";
    /// <summary>Unix seconds.</summary>
    public long exp { get; set; }
}

public static class ConnectionTokenCodec
{
    public const string Prefix = "mhi_";
    public const int CurrentVersion = 1;

    public static string Encode(ConnectionTokenPayload payload)
    {
        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        });
        var bytes = Encoding.UTF8.GetBytes(json);
        return Prefix + Base64UrlEncode(bytes);
    }

    /// <summary>
    /// Parses a token. Throws <see cref="InvalidOperationException"/> with a
    /// user-facing message on any malformed input — the controller maps that
    /// to a 400.
    /// </summary>
    public static ConnectionTokenPayload Decode(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new InvalidOperationException("Connection token is required.");

        var trimmed = token.Trim();
        if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Token must start with 'mhi_'.");

        var encoded = trimmed[Prefix.Length..];
        byte[] bytes;
        try { bytes = Base64UrlDecode(encoded); }
        catch { throw new InvalidOperationException("Token is not valid base64."); }

        ConnectionTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ConnectionTokenPayload>(bytes);
        }
        catch
        {
            throw new InvalidOperationException("Token payload is not valid JSON.");
        }
        if (payload is null) throw new InvalidOperationException("Token payload is empty.");
        if (payload.v != CurrentVersion)
            throw new InvalidOperationException($"Token version {payload.v} is not supported by this CRM (expected {CurrentVersion}). Ask the issuer to upgrade.");
        if (string.IsNullOrWhiteSpace(payload.sys))
            throw new InvalidOperationException("Token is missing source system.");
        if (string.IsNullOrWhiteSpace(payload.code))
            throw new InvalidOperationException("Token is missing verification code.");
        if (string.IsNullOrWhiteSpace(payload.url) ||
            !payload.url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Token URL must be https.");
        if (string.IsNullOrWhiteSpace(payload.org))
            throw new InvalidOperationException("Token is missing source organization id.");

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(payload.exp).UtcDateTime;
        if (expiresAt < DateTime.UtcNow)
            throw new InvalidOperationException("Token has expired. Ask the issuer to generate a new one.");

        return payload;
    }

    // ── base64url ──────────────────────────────────────────────

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    private static byte[] Base64UrlDecode(string s)
    {
        var pad = (4 - (s.Length % 4)) % 4;
        var b64 = s.Replace('-', '+').Replace('_', '/') + new string('=', pad);
        return Convert.FromBase64String(b64);
    }
}
