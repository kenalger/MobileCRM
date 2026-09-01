namespace MobileCRM.Services.Connections;

/// <summary>
/// Cryptography seam for the cross-project connection bridge.
/// Centralises key generation, SHA-256 hashing, constant-time compare, and
/// the encrypted-at-rest wrapper for outbound keys (DataProtection).
/// Kept behind an interface so tests can supply a deterministic implementation.
/// </summary>
public interface IConnectionCrypto
{
    /// <summary>Generates a 256-bit cryptographically-random key, URL-safe base64 encoded.</summary>
    string GenerateApiKey();

    /// <summary>Generates a short user-facing pairing code (e.g. 12 hex chars).</summary>
    string GenerateVerificationCode();

    /// <summary>SHA-256(value) as lowercase hex. Returns empty string for null/empty input.</summary>
    string Sha256Hex(string? value);

    /// <summary>Constant-time hex string compare (defeats timing attacks).</summary>
    bool FixedTimeEquals(string? a, string? b);

    /// <summary>Last 4 chars of a plaintext key — display only.</summary>
    string LastFour(string key);

    /// <summary>Encrypt-at-rest for an outbound key. Round-trippable on the same instance.</summary>
    string Protect(string plaintext);

    /// <summary>Reverse of <see cref="Protect"/>. Throws on tamper or wrong key ring.</summary>
    string Unprotect(string ciphertext);
}
