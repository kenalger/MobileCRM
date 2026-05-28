namespace MobileCRM.Services;

public interface ISupabaseStorageService
{
    /// <summary>
    /// Uploads a file to the configured Supabase Storage bucket under the
    /// given object path and returns its public URL.
    /// </summary>
    Task<string> UploadAsync(
        string objectPath,
        byte[] content,
        string contentType,
        CancellationToken cancellationToken = default);

    /// <summary>True when Supabase Storage is configured (URL + key + bucket all set).</summary>
    bool IsConfigured { get; }

    /// <summary>Names of the Supabase:* appsettings keys that are still blank.</summary>
    IReadOnlyList<string> MissingConfigFields();
}
