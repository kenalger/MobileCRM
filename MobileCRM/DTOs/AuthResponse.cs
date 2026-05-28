using MobileCRM.DTOs.Organizations;

namespace MobileCRM.DTOs;

public class AuthResponse
{
    public string Token { get; set; } = string.Empty;
    public UserDto User { get; set; } = null!;
    public List<UserOrganizationResponse> Organizations { get; set; } = new();
}
