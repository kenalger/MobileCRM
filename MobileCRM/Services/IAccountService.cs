namespace MobileCRM.Services;

public interface IAccountService
{
    /// <summary>Soft-disable the caller's own account.</summary>
    Task DisableAsync(int userId);

    /// <summary>
    /// Issue a 6-digit re-enable code via email. Always succeeds from the
    /// caller's perspective even if the email isn't found, to avoid leaking
    /// account existence.
    /// </summary>
    Task RequestEnableAsync(string email);

    /// <summary>
    /// Validate a previously issued code and re-enable the account.
    /// Throws InvalidOperationException for any failure (expired, used,
    /// mismatch, unknown email) so the controller can map to a 400 response.
    /// </summary>
    Task VerifyEnableAsync(string email, string code);
}
