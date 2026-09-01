using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MobileCRM.Data;
using MobileCRM.Models;

namespace MobileCRM.Services.GoogleChat;

/// <summary>
/// Google Chat bot client. Authenticates with a service-account key (the same
/// on-disk-key pattern as Firebase) and posts deal notifications to a user's DM.
///
/// Auth is implemented with the built-in <see cref="RSA"/> (RS256 JWT → OAuth2
/// access token) so the feature needs no extra NuGet packages and no change to
/// the net6.0 target framework. Access tokens are cached process-wide until
/// shortly before they expire.
///
/// Everything degrades to a logged no-op when the key file is absent or the
/// feature is disabled — callers in the deal flow don't guard or catch.
/// See Skills/googlechatdealnotifications.md.
/// </summary>
public class GoogleChatService : IGoogleChatService
{
    private const string Scope = "https://www.googleapis.com/auth/chat.bot";
    private const string ChatApiBase = "https://chat.googleapis.com/v1";
    private const string DefaultTokenUri = "https://oauth2.googleapis.com/token";

    private static readonly object TokenLock = new();
    private static readonly Dictionary<string, (string Token, DateTime ExpiresAtUtc)> TokenCache = new();

    private readonly IHttpClientFactory _httpFactory;
    private readonly AppDbContext _db;
    private readonly ILogger<GoogleChatService> _log;

    private readonly bool _enabled;
    private readonly string? _keyPath;
    private readonly string _webBaseUrl;

    // OAuth "post as a user" path (GoogleChat:OAuth:*). This is the method that
    // works in a locked-down Workspace: it authenticates as a real user (e.g.
    // admin@myvanpropertiesph.com) via a stored refresh token, so it can post to
    // ANY space that user belongs to — including External spaces — with no
    // service-account key (org policy blocks those) and no incoming webhook
    // (blocked in External spaces). Same mechanism the EA Workspace MCP uses.
    private readonly string? _oauthClientId;
    private readonly string? _oauthClientSecret;
    private readonly string? _oauthRefreshToken;

    public GoogleChatService(IHttpClientFactory httpFactory, AppDbContext db, IConfiguration config, ILogger<GoogleChatService> log)
    {
        _httpFactory = httpFactory;
        _db = db;
        _log = log;

        _enabled = config.GetValue("GoogleChat:Enabled", false);
        _keyPath = config["GoogleChat:ServiceAccountKeyPath"];
        _webBaseUrl = (config["GoogleChat:CrmWebBaseUrl"] ?? string.Empty).TrimEnd('/');

        _oauthClientId = config["GoogleChat:OAuth:ClientId"];
        _oauthClientSecret = config["GoogleChat:OAuth:ClientSecret"];
        _oauthRefreshToken = config["GoogleChat:OAuth:RefreshToken"];
    }

    /// <summary>True when the OAuth refresh-token trio is set (preferred), i.e.
    /// the sender can post as a real user. This bypasses both org blockers.</summary>
    private bool UseOAuth =>
        !string.IsNullOrWhiteSpace(_oauthClientId)
        && !string.IsNullOrWhiteSpace(_oauthClientSecret)
        && !string.IsNullOrWhiteSpace(_oauthRefreshToken);

    public bool IsConfigured =>
        UseOAuth || (_enabled && !string.IsNullOrWhiteSpace(_keyPath) && File.Exists(_keyPath));

    public async Task NotifyDealOwnerAsync(User? owner, Opportunity deal, string eventLabel, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            _log.LogDebug("Google Chat not configured — skipping deal notification for {DealId}.", deal.Id);
            return;
        }
        if (owner is null || string.IsNullOrWhiteSpace(owner.GoogleChatSpace))
        {
            _log.LogDebug("Owner {OwnerId} has no Google Chat space — skipping notification for {DealId}.",
                owner?.Id, deal.Id);
            return;
        }

        try
        {
            var token = await GetAccessTokenAsync(ct);
            if (token is null) return;

            var link = string.IsNullOrEmpty(_webBaseUrl)
                ? null
                : $"{_webBaseUrl}/opportunities/{deal.Id}";

            var sb = new StringBuilder();
            sb.Append("📌 *").Append(eventLabel).Append("*\n");
            sb.Append("Deal: *").Append(deal.Name).Append("*\n");
            if (deal.Amount != 0) sb.Append("Amount: ").Append(deal.Amount.ToString("N2")).Append('\n');
            if (link is not null) sb.Append(link);

            var client = _httpFactory.CreateClient("GoogleChat");
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            var url = $"{ChatApiBase}/{owner.GoogleChatSpace.Trim('/')}/messages";
            var payload = new { text = sb.ToString() };
            var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            var resp = await client.PostAsync(url, content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                _log.LogWarning("Google Chat send to {Space} failed ({Status}): {Body}",
                    owner.GoogleChatSpace, (int)resp.StatusCode, Trunc(body, 500));
            }
        }
        catch (Exception ex)
        {
            // Never let a Chat failure break the deal operation that triggered it.
            _log.LogWarning(ex, "Google Chat notification for deal {DealId} threw — ignored.", deal.Id);
        }
    }

    public async Task<bool> SendToSpaceAsync(string? space, string text, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(space) || string.IsNullOrWhiteSpace(text))
            return false;

        try
        {
            var token = await GetAccessTokenAsync(ct);
            if (token is null) return false;

            var client = _httpFactory.CreateClient("GoogleChat");
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            var url = $"{ChatApiBase}/{space.Trim('/')}/messages";
            var content = new StringContent(JsonSerializer.Serialize(new { text }), Encoding.UTF8, "application/json");

            var resp = await client.PostAsync(url, content, ct);
            if (!resp.IsSuccessStatusCode)
            {
                var body = await resp.Content.ReadAsStringAsync(ct);
                _log.LogWarning("Google Chat send to {Space} failed ({Status}): {Body}",
                    space, (int)resp.StatusCode, Trunc(body, 500));
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Google Chat send to {Space} threw — ignored.", space);
            return false;
        }
    }

    public async Task<string?> ResolveDirectMessageSpaceAsync(string email, CancellationToken ct = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(email)) return null;
        try
        {
            var token = await GetAccessTokenAsync(ct);
            if (token is null) return null;

            var client = _httpFactory.CreateClient("GoogleChat");
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);

            // The DM only exists once the user has interacted with the bot at
            // least once. 404 = not found yet (user must message the bot first).
            var url = $"{ChatApiBase}/spaces:findDirectMessage?name=users/{Uri.EscapeDataString(email)}";
            var resp = await client.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            return doc.RootElement.TryGetProperty("name", out var name) ? name.GetString() : null;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Google Chat findDirectMessage for {Email} threw — returning null.", email);
            return null;
        }
    }

    // ── Self-service opt-in ─────────────────────────────────────────────────

    public async Task<GoogleChatStatus> GetStatusAsync(int userId, CancellationToken ct = default)
    {
        var space = await _db.Users
            .Where(u => u.Id == userId)
            .Select(u => u.GoogleChatSpace)
            .FirstOrDefaultAsync(ct);
        return new GoogleChatStatus(IsConfigured, !string.IsNullOrWhiteSpace(space), space);
    }

    public async Task<string?> RegisterAsync(int userId, string? explicitSpace, CancellationToken ct = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;

        // Explicit space wins; otherwise resolve the bot↔user DM by email
        // (requires the user to have messaged the bot at least once).
        var space = !string.IsNullOrWhiteSpace(explicitSpace)
            ? NormalizeSpace(explicitSpace!)
            : await ResolveDirectMessageSpaceAsync(user.Email, ct);

        if (string.IsNullOrWhiteSpace(space)) return null;

        user.GoogleChatSpace = space;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        return space;
    }

    public async Task DisconnectAsync(int userId, CancellationToken ct = default)
    {
        var user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || string.IsNullOrWhiteSpace(user.GoogleChatSpace)) return;
        user.GoogleChatSpace = null;
        user.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
    }

    /// <summary>Coerce a pasted value into a "spaces/{id}" resource name.</summary>
    private static string NormalizeSpace(string value)
    {
        var v = value.Trim();
        // Accept a full chat.google.com link, a bare id, or an already-correct
        // "spaces/{id}". The id segment is the trailing path component.
        if (v.Contains('/'))
        {
            var idx = v.LastIndexOf('/');
            var tail = v[(idx + 1)..];
            return string.IsNullOrWhiteSpace(tail) ? v : $"spaces/{tail}";
        }
        return $"spaces/{v}";
    }

    // ── Service-account OAuth (RS256 JWT → access token), cached ────────────

    private async Task<string?> GetAccessTokenAsync(CancellationToken ct)
    {
        // Prefer the OAuth "post as user" path — the one that works in this org.
        if (UseOAuth) return await GetOAuthAccessTokenAsync(ct);

        ServiceAccountKey? key;
        try
        {
            key = JsonSerializer.Deserialize<ServiceAccountKey>(await File.ReadAllTextAsync(_keyPath!, ct));
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to read Google Chat service-account key at {Path}.", _keyPath);
            return null;
        }
        if (key is null || string.IsNullOrWhiteSpace(key.client_email) || string.IsNullOrWhiteSpace(key.private_key))
        {
            _log.LogError("Google Chat service-account key at {Path} is missing client_email/private_key.", _keyPath);
            return null;
        }

        lock (TokenLock)
        {
            if (TokenCache.TryGetValue(key.client_email, out var cached) && cached.ExpiresAtUtc > DateTime.UtcNow)
                return cached.Token;
        }

        var token = await MintAccessTokenAsync(key, ct);
        return token;
    }

    private async Task<string?> MintAccessTokenAsync(ServiceAccountKey key, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var iat = now.ToUnixTimeSeconds();
        var exp = now.AddMinutes(55).ToUnixTimeSeconds();
        var tokenUri = string.IsNullOrWhiteSpace(key.token_uri) ? DefaultTokenUri : key.token_uri!;

        var header = Base64Url(Encoding.UTF8.GetBytes("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"));
        var claims = Base64Url(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["iss"] = key.client_email!,
            ["scope"] = Scope,
            ["aud"] = tokenUri,
            ["iat"] = iat,
            ["exp"] = exp,
        })));
        var unsigned = $"{header}.{claims}";

        string signature;
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportFromPem(key.private_key!);
            var sig = rsa.SignData(Encoding.ASCII.GetBytes(unsigned), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            signature = Base64Url(sig);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Failed to sign Google Chat service-account JWT.");
            return null;
        }

        var assertion = $"{unsigned}.{signature}";
        var client = _httpFactory.CreateClient("GoogleChat");
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
            ["assertion"] = assertion,
        });

        try
        {
            var resp = await client.PostAsync(tokenUri, form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                _log.LogError("Google token exchange failed ({Status}): {Body}", (int)resp.StatusCode, Trunc(body, 500));
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var accessToken = root.GetProperty("access_token").GetString();
            var expiresIn = root.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            if (string.IsNullOrEmpty(accessToken)) return null;

            lock (TokenLock)
            {
                // Refresh a minute early to avoid edge-of-expiry 401s.
                TokenCache[key.client_email!] = (accessToken, DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)));
            }
            return accessToken;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Google token exchange threw.");
            return null;
        }
    }

    // ── OAuth "post as a user" (refresh token → access token), cached ───────
    // Exchanges the stored refresh token for a short-lived access token. The
    // refresh token must have been minted once with the
    // https://www.googleapis.com/auth/chat.messages scope for the sending user.
    private async Task<string?> GetOAuthAccessTokenAsync(CancellationToken ct)
    {
        var cacheKey = "oauth:" + _oauthClientId;
        lock (TokenLock)
        {
            if (TokenCache.TryGetValue(cacheKey, out var cached) && cached.ExpiresAtUtc > DateTime.UtcNow)
                return cached.Token;
        }

        var client = _httpFactory.CreateClient("GoogleChat");
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = _oauthClientId!,
            ["client_secret"] = _oauthClientSecret!,
            ["refresh_token"] = _oauthRefreshToken!,
            ["grant_type"] = "refresh_token",
        });

        try
        {
            var resp = await client.PostAsync(DefaultTokenUri, form, ct);
            var body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                _log.LogError("Google Chat OAuth refresh failed ({Status}): {Body}", (int)resp.StatusCode, Trunc(body, 500));
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var accessToken = root.GetProperty("access_token").GetString();
            var expiresIn = root.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            if (string.IsNullOrEmpty(accessToken)) return null;

            lock (TokenLock)
            {
                TokenCache[cacheKey] = (accessToken, DateTime.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60)));
            }
            return accessToken;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Google Chat OAuth refresh threw.");
            return null;
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string Trunc(string? s, int max) =>
        string.IsNullOrEmpty(s) ? string.Empty : (s.Length <= max ? s : s[..max]);

    // Minimal shape of a Google service-account JSON key.
    private sealed class ServiceAccountKey
    {
        public string? client_email { get; set; }
        public string? private_key { get; set; }
        public string? token_uri { get; set; }
    }
}
