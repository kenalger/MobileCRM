using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace MobileCRM.Services.Connections;

public class ConnectionCrypto : IConnectionCrypto
{
    private const string DataProtectorPurpose = "MobileCRM.OrganizationConnection.OutboundKey.v1";
    private readonly IDataProtector _protector;

    public ConnectionCrypto(IDataProtectionProvider dataProtectionProvider)
    {
        _protector = dataProtectionProvider.CreateProtector(DataProtectorPurpose);
    }

    public string GenerateApiKey()
    {
        // 32 random bytes → 256-bit entropy. URL-safe base64 so the value can
        // ride headers / JSON without further encoding.
        Span<byte> buffer = stackalloc byte[32];
        RandomNumberGenerator.Fill(buffer);
        return Convert.ToBase64String(buffer)
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    public string GenerateVerificationCode()
    {
        // 6 random bytes → 12 hex chars. Easy to read aloud / paste; high
        // enough entropy (48 bits) for a one-time code with a 15-minute TTL.
        Span<byte> buffer = stackalloc byte[6];
        RandomNumberGenerator.Fill(buffer);
        var sb = new StringBuilder(12);
        foreach (var b in buffer) sb.Append(b.ToString("X2"));
        return sb.ToString();
    }

    public string Sha256Hex(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var bytes = Encoding.UTF8.GetBytes(value);
        var hash = SHA256.HashData(bytes);
        var sb = new StringBuilder(hash.Length * 2);
        foreach (var b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }

    public bool FixedTimeEquals(string? a, string? b)
    {
        if (a is null || b is null) return false;
        if (a.Length != b.Length) return false;
        var aBytes = Encoding.UTF8.GetBytes(a);
        var bBytes = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
    }

    public string LastFour(string key) =>
        string.IsNullOrEmpty(key) || key.Length <= 4 ? key : key[^4..];

    public string Protect(string plaintext) => _protector.Protect(plaintext);

    public string Unprotect(string ciphertext) => _protector.Unprotect(ciphertext);
}
