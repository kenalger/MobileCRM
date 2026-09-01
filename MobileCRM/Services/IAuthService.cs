using MobileCRM.DTOs;

namespace MobileCRM.Services;

public interface IAuthService
{
    Task Register(RegisterRequest request);
    /// <param name="ipAddress">
    /// Caller IP, recorded as LastLoginIp. Optional so existing callers and
    /// tests don't have to supply it.
    /// </param>
    Task<AuthResponse> Login(LoginRequest request, string? ipAddress = null);
    Task<AuthResponse> SelectOrganizationAsync(int userId, int organizationId);
    Task<UserDto?> GetUserById(int id);
    Task ChangePassword(int userId, ChangePasswordRequest request);
    Task ForgotPasswordAsync(ForgotPasswordRequest request);
    Task ResetPasswordAsync(ResetPasswordRequest request);
    Task<bool> VerifyEmailAsync(string token);
    Task ResendVerificationEmailAsync(string email);
}
