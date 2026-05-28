using System.Net.Http.Headers;

namespace MobileCRM.Services;

/// <summary>
/// Thin wrapper around the Supabase Storage REST API.
///
/// Auth model: this service ships with the project's publishable / anon API
/// key (safe to commit — it identifies the project, not a secret). Per-bucket
/// access is enforced by RLS policies on <c>storage.objects</c> that allow
/// INSERT/UPDATE/SELECT for the <c>anon</c> role against the configured bucket.
///
/// Configuration (appsettings.json):
///   "Supabase": {
///     "Url":     "https://&lt;project-ref&gt;.supabase.co",
///     "ApiKey":  "&lt;publishable-or-anon-key&gt;",
///     "Bucket":  "Activities"
///   }
/// </summary>
public class SupabaseStorageService : ISupabaseStorageService
{
    private readonly IHttpClientFactory _httpFactory;
    private readonly string? _baseUrl;
    private readonly string? _apiKey;
    private readonly string? _bucket;

    public SupabaseStorageService(IHttpClientFactory httpFactory, IConfiguration config)
    {
        _httpFactory = httpFactory;
        _baseUrl = config["Supabase:Url"]?.TrimEnd('/');
        // Prefer the new key name; fall back to the legacy "ServiceRoleKey"
        // slot so deployments that still have the old value keep working.
        _apiKey = config["Supabase:ApiKey"];
        if (string.IsNullOrWhiteSpace(_apiKey))
            _apiKey = config["Supabase:ServiceRoleKey"];
        _bucket = config["Supabase:Bucket"];
    }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_baseUrl)
        && !string.IsNullOrWhiteSpace(_apiKey)
        && !string.IsNullOrWhiteSpace(_bucket);

    /// <summary>
    /// Returns the names of the Supabase:* config fields that are missing, so
    /// startup logs and upload errors can point the operator at the exact
    /// blank value to fill in.
    /// </summary>
    public IReadOnlyList<string> MissingConfigFields()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(_baseUrl)) missing.Add("Supabase:Url");
        if (string.IsNullOrWhiteSpace(_apiKey))  missing.Add("Supabase:ApiKey");
        if (string.IsNullOrWhiteSpace(_bucket))  missing.Add("Supabase:Bucket");
        return missing;
    }

    public async Task<string> UploadAsync(
        string objectPath,
        byte[] content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            var missing = string.Join(", ", MissingConfigFields());
            throw new InvalidOperationException(
                $"Supabase Storage is not configured. Missing appsettings.json value(s): {missing}.");
        }

        // Strip any leading slash so the URL composes cleanly.
        var path = objectPath.TrimStart('/');

        using var client = _httpFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(60);

        using var body = new ByteArrayContent(content);
        body.Headers.ContentType = new MediaTypeHeaderValue(
            string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"{_baseUrl}/storage/v1/object/{_bucket}/{path}")
        {
            Content = body,
        };
        // Both headers are required by Supabase Storage:
        // - apikey:        identifies the project + sets the role (anon)
        // - Authorization: is the same key in Bearer form (legacy auth check)
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
        request.Headers.TryAddWithoutValidation("apikey", _apiKey);
        // "upsert" lets retries replace a partially-uploaded blob without
        // raising "already exists".
        request.Headers.TryAddWithoutValidation("x-upsert", "true");

        var response = await client.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException(
                $"Supabase upload failed ({(int)response.StatusCode}): {detail}");
        }

        // Public URL — relies on the bucket being marked public OR on a
        // permissive SELECT policy in storage.objects for the bucket.
        return $"{_baseUrl}/storage/v1/object/public/{_bucket}/{path}";
    }
}
