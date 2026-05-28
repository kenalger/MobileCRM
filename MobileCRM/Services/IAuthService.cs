using MobileCRM.DTOs;

namespace MobileCRM.Services;

public interface IAuthService
{
    Task Register(RegisterRequest request);
    Task<AuthResponse> Login(LoginRequest request);
    Task<AuthResponse> SelectOrganizationAsync(int userId, int organizationId);
    Task<UserDto?> GetUserById(int id);
    Task ChangePassword(int userId, ChangePasswordRequest request);
    Task ForgotPasswordAsync(ForgotPasswordRequest request);
    Task ResetPasswordAsync(ResetPasswordRequest request);
    Task<bool> VerifyEmailAsync(string token);
    Task ResendVerificationEmailAsync(string email);
}
